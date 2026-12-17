# NetLift

NetLift uses Roslyn to help move ASP.NET MVC 5 and Web API projects from .NET Framework to modern .NET.

In ContosoUniversity, [one 46-line action](https://github.com/wojciechowskiapp/ContosoUniversity.LegacyMigration/blob/0e9341cd73f33e949c62339645cf8d78a1459246/ContosoUniversity/Controllers/StudentsController.cs#L21-L66) remembered the last search, filtered students, chose a sort order and loaded three rows per page. Here’s the same job split between a short controller and a query handler.

<picture>
  <source media="(max-width: 700px)" srcset="docs/students-mobile.svg?v=2">
  <img src="docs/students.svg?v=2" alt="Before, StudentsController.Index filtered, sorted and paged the class list. After review, the action awaits sender.Send(query, ct) and returns a view. StudentsGetListHandler awaits CountAsync and ToListAsync with the same cancellation token.">
</picture>

**NetLift generated** an [async controller action](https://github.com/wojciechowskiapp/ContosoUniversity.LegacyMigration/blob/974b444a347496ac1dcab043f44ac6d9080d7570/ContosoUniversity/Controllers/StudentsController.cs#L33-L39) and a [query handler](https://github.com/wojciechowskiapp/ContosoUniversity.LegacyMigration/blob/974b444a347496ac1dcab043f44ac6d9080d7570/ContosoUniversity/Application/Students/Queries/StudentsGetListQuery.cs#L61-L114) in the original .NET 8 migration. The controller awaited the mediator, but the handler still used synchronous `ToPagedList` and its result types didn’t match.

**After review**, the .NET 11 example above returns a typed `StudentPage` and passes the cancellation token through MediatR to both EF Core calls. Student IDs break sorting ties so the two students named Cole in the tests appear in a predictable order across pages.

<details>
<summary>Read the full async controller, query and handler</summary>

[StudentsController.cs](samples/Students/StudentsController.cs)

```csharp
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Students;

public sealed class StudentsController(ISender sender) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(
        [FromQuery] StudentsGetListQuery query,
        CancellationToken ct)
    {
        var page = await sender.Send(query, ct);
        return View(page);
    }
}
```

[StudentsGetListQuery.cs](samples/Students/StudentsGetListQuery.cs)

```csharp
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace Students;

public sealed record StudentsGetListQuery(
    string? SortOrder = null,
    string? CurrentFilter = null,
    string? SearchString = null,
    int? Page = null) : IRequest<StudentPage>;

public sealed record StudentPage(
    IReadOnlyList<Student> Rows, int Total, int Page, string? Filter, string? SortOrder);

public sealed class StudentsGetListHandler(SchoolContext db)
    : IRequestHandler<StudentsGetListQuery, StudentPage>
{
    private const int PageSize = 3;

    public async Task<StudentPage> Handle(
        StudentsGetListQuery query, CancellationToken ct)
    {
        var filter = query.SearchString ?? query.CurrentFilter;
        var page = query.SearchString is null ? Math.Max(1, query.Page ?? 1) : 1;
        var students = db.Students.AsNoTracking();

        if (!string.IsNullOrEmpty(filter))
        {
            students = students.Where(s =>
                s.LastName.Contains(filter) || s.FirstMidName.Contains(filter));
        }

        var sorted = query.SortOrder switch
        {
            "name_desc" => students.OrderByDescending(s => s.LastName),
            "Date" => students.OrderBy(s => s.EnrollmentDate),
            "date_desc" => students.OrderByDescending(s => s.EnrollmentDate),
            _ => students.OrderBy(s => s.LastName)
        };

        var total = await students.CountAsync(ct);
        var offset = (int)Math.Min((page - 1L) * PageSize, total);
        var rows = await sorted.ThenBy(s => s.Id)
            .Skip(offset).Take(PageSize)
            .ToListAsync(ct);

        return new StudentPage(rows, total, page, filter, query.SortOrder);
    }
}
```

The [seven tests](samples/Students/StudentsTests.cs) run the controller, MediatR and EF Core against [in-memory SQLite](samples/Students/SchoolContext.cs). They check search, sorting, paging and a request cancelled before execution. They inspect the view model without rendering Razor. [SQLite runs its I/O synchronously](https://learn.microsoft.com/en-us/dotnet/standard/data/sqlite/async), so use your production database provider to measure async I/O under load.

Run the standalone example with the .NET 11 SDK. Its dependencies stay separate from the CLI.

```sh
dotnet test samples/Students/Students.csproj
```

</details>

<details>
<summary>Compare the generated draft with the reviewed code</summary>

Running `modernize --pattern cqrs` on the original controller in isolation reproduces these lines from the [ContosoUniversity migration](https://github.com/wojciechowskiapp/ContosoUniversity.LegacyMigration/pull/2).

```csharp
int pageSize = 3;
int pageNumber = (request.Page ?? 1);
return Result.Success(students.ToPagedList(pageNumber, pageSize));
```

The handler declares `Task<Result>` and returns a `Result<T>` directly. The draft also tries to reassign properties on a positional record. The reviewed example keeps the search and page in local variables and awaits both database calls before returning `StudentPage`.

For a smaller example, see the [course lookup before and after generation](docs/course-controller.svg).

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
