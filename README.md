# NetLift

NetLift uses Roslyn to help move ASP.NET MVC 5 and Web API projects from .NET Framework to modern .NET.

Here’s what the optional CQRS refactoring did in the [.NET 8 migration of ContosoUniversity](https://github.com/wojciechowskiapp/ContosoUniversity.LegacyMigration/pull/2). The controller still picks the view. A new handler loads the courses and their departments.

![CourseController.Index used to call db.Courses.Include directly. It now sends CourseGetListQuery. CourseGetListHandler runs the database query in CourseGetListQuery.cs.](docs/course-controller.svg)

Running today’s `modernize --pattern cqrs` on the original controller in isolation reproduced these lines. **The generated code still needs review before it will compile.**

<details>
<summary>Compare the C# excerpts and check the return type</summary>

**Before** · [CourseController.cs](https://github.com/wojciechowskiapp/ContosoUniversity.LegacyMigration/blob/0e9341cd73f33e949c62339645cf8d78a1459246/ContosoUniversity/Controllers/CourseController.cs#L19-L23)

```csharp
var courses = db.Courses.Include(c => c.Department);
return View(courses.ToList());
```

**After** · [CourseController.cs](https://github.com/wojciechowskiapp/ContosoUniversity.LegacyMigration/blob/974b444a347496ac1dcab043f44ac6d9080d7570/ContosoUniversity/Controllers/CourseController.cs#L33-L37)

```csharp
var result = await _mediator.Send(new CourseGetListQuery());
return result.IsSuccess ? View(result.Value) : NotFound();
```

**New handler** · [CourseGetListQuery.cs](https://github.com/wojciechowskiapp/ContosoUniversity.LegacyMigration/blob/974b444a347496ac1dcab043f44ac6d9080d7570/ContosoUniversity/Application/Course/Queries/CourseGetListQuery.cs#L17-L38)

```csharp
var courses = _context.Courses.Include(c => c.Department);
return Result.Success(courses.ToList());
```

The generated `Handle` method declares `Task<Result>` but returns a `Result<T>` directly. Check that the query and handler agree on the result type, then test that the view receives the list with its departments.

</details>

## Try the MVC 5 sample

Install the [.NET 11 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/11.0). Run these commands from the repository root. They write the CLI and reports under `out/` and leave the sample unchanged.

```sh
dotnet publish src/NetLift.Cli -o out/cli
dotnet out/cli/NetLift.Cli.dll analyze tests/fixtures/mvc5-basic/Mvc5Basic.sln --verbose --output out/report
dotnet out/cli/NetLift.Cli.dll migrate tests/fixtures/mvc5-basic/Mvc5Basic.sln --dry-run
```

![Mvc5Basic analysis for .NET 11. One project has 19 package dependencies, one error and six warnings.](docs/analysis.png)

Start with `Microsoft.AspNet.Mvc` in `out/report/analysis.json`. Find a controller that imports `System.Web.Mvc`. Which route and response should still work after conversion?

## Migrate your application

| Step | What to check |
| --- | --- |
| Choose a target | `analyze` and `migrate` default to `net11.0`. Use `--target net10.0` for .NET 10. Older targets down to `net6.0` are available. Check [support dates](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core). |
| Inspect the input | Use a classic `.sln` with legacy C# projects. Migration stops before edits if a project is missing, unreadable, already SDK-style or written in another language. |
| Review the preview | Replace the sample path above with a disposable copy. Check package removals and source edits. Use `--dry-run-output plan.md` together with `--dry-run` to save a report. |
| Apply and verify | Removing `--dry-run` **edits files in place**. Review the diff and new files. On trusted code, run `dotnet out/cli/NetLift.Cli.dll validate path/to/Shop.sln` to build and run tests. |

**Sign-in needs manual work.** NetLift lists excluded OWIN and ASP.NET Identity packages. Port the middleware and test protected routes before and after signing in.

For scripts, `analyze --json` sends the saved report to stdout and diagnostics to stderr. Check the project count for skipped inputs. The [optional agent guide](docs/ai-assisted-migration.md) includes a [preview skill](skills/netlift-migration/SKILL.md) and a proposal for a read-only MCP adapter.

## Review CQRS separately

```sh
dotnet out/cli/NetLift.Cli.dll modernize tests/fixtures/mvc5-basic/Mvc5Basic/Mvc5Basic.csproj --pattern cqrs --analyze-only
```

A proposed query can still write data. In [MvcMusicStore](https://github.com/wojciechowskiapp/MvcMusicStore.LegacyMigration/pull/2), the generated [shopping cart query](https://github.com/wojciechowskiapp/MvcMusicStore.LegacyMigration/blob/c1b7723bf261bd1b6307e00a85c841287235fdc7/MvcMusicStore/Application/ShoppingCart/Queries/ShoppingCartAddToCartQuery.cs#L40-L47) calls `AddToCart`. **MOD012** flags standalone calls like this in GET or HEAD query candidates. Follow the call to verify its effects.

In this revision, replacing `--analyze-only` with `--dry-run` plans file edits in memory. **On older builds such as [74e707b](https://github.com/wojciechowskiapp/NetLift/tree/74e707b9896f91377c2ada7fd7a4c1f933519069), keep `--analyze-only`.** A bug allowed `modernize --dry-run` to write files.

![CQRS preview on Mvc5Basic. Seven new files and one edit planned, four warnings, no project files written.](docs/modernize.png)

## Development

Run `dotnet test NetLift.sln`. SDK 11 builds the CLI for .NET 11. SDKs 8 through 10 select .NET 8. Building a migrated application requires an SDK that supports its target.

[eShopModernizing example](https://github.com/wojciechowskiapp/eShopModernizing.LegacyMigration/pull/2) · [License options](LICENSE) · [AGPL-3.0](LICENSE-AGPL) · [Commercial](LICENSE-COMMERCIAL)
