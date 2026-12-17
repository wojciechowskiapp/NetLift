# NetLift

[![Build](https://github.com/wojciechowskiapp/NetLift/actions/workflows/build.yml/badge.svg)](https://github.com/wojciechowskiapp/NetLift/actions/workflows/build.yml)

NetLift is a C# command-line tool for moving ASP.NET MVC 5 and Web API projects from .NET Framework to modern .NET. It inspects a solution, flags dependencies for review and previews changes to project files and C# source. The migration and the optional CQRS refactoring are separate commands.

## Try it on an MVC 5 project

Install the [.NET 11 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/11.0) and run these commands from the repository root. The sample targets .NET Framework 4.8. You can inspect its source without running the application.

```bash
dotnet build NetLift.sln
dotnet run --no-build --project src/NetLift.Cli -- analyze tests/fixtures/mvc5-basic/Mvc5Basic.sln --target net11.0 --verbose --output ./out
```

![NetLift analysis of Mvc5Basic for .NET 11. One project has 19 package dependencies, one error and six warnings.](docs/analysis.png)

Open `out/analysis.json` for the full list of issues. For example, the sample references `Microsoft.AspNet.Mvc`. Find the controllers that use `System.Web.Mvc` and check how their routes and action results will work in ASP.NET Core. Treat the CLI’s estimated automation percentage as a rough guide. Build and test the migrated solution to check compatibility.

### Get a report for a script

```bash
dotnet run --no-build --project src/NetLift.Cli -- analyze tests/fixtures/mvc5-basic/Mvc5Basic.sln --output ./out --json --html > report.json
```

`--json` writes the same report to stdout and `analysis.json`. Use `--no-build` after building the CLI to keep build messages out of stdout. Warnings about missing projects, unreadable project files and circular dependencies go to stderr. Check these even when analysis succeeds. Add `--html` for `analysis.html`. Without `--output`, reports go in `netlift-report` beside the solution.

## Preview a migration

Use a clean branch or a disposable copy of your application. These examples assume a neighbouring checkout with a solution at `../Shop/Shop.sln` and a web project at `../Shop/Web/Web.csproj`.

```bash
dotnet run --no-build --project src/NetLift.Cli -- migrate ../Shop/Shop.sln --target net11.0 --dry-run
```

The CLI itself builds for .NET 11 with the .NET 11 SDK. For source builds with SDKs 8 through 10, the project files select `net8.0`. The migration target is a separate choice.

Both `analyze` and `migrate` default to `net11.0`. Use `--target net10.0` for .NET 10. The CLI also accepts `net6.0` through `net9.0` for compatibility with older migrations. Check [Microsoft’s .NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core) when choosing a target. [.NET Framework 4.8.1 remains supported on supported Windows versions](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-framework).

To apply the edits, repeat the migration without `--dry-run`. This writes files in place. NetLift can convert project files to SDK style, move dependencies from `packages.config` to `PackageReference`, and rewrite parts of MVC, configuration and Entity Framework code.

**Review sign-in before deploying.** The migration excludes legacy OWIN and ASP.NET Identity packages from the new project file and lists them for manual review. You still need to port authentication and middleware and test access to protected routes.

```bash
dotnet run --no-build --project src/NetLift.Cli -- validate ../Shop/Shop.sln
```

`validate` attempts a build and runs the solution’s tests. Use it only on code you trust. Run the application’s existing acceptance tests too. A successful build alone cannot tell you if a shopping basket still survives sign-in.

## Inspect CQRS candidates separately

```bash
dotnet run --no-build --project src/NetLift.Cli -- modernize ../Shop/Web/Web.csproj --pattern cqrs --analyze-only
```

Pass a specific `.csproj` if an older solution lists a web application as a generic C# project. `--analyze-only` stops after identifying potential commands and queries. Running `modernize` without a preview option can modify the project.

In this revision, `modernize --dry-run` goes one step further and plans file generation and controller edits in memory. **On older builds such as [74e707b](https://github.com/wojciechowskiapp/NetLift/tree/74e707b9896f91377c2ada7fd7a4c1f933519069), use `--analyze-only` instead.** A bug allowed `modernize` to write files during a dry run.

On the MVC 5 sample, the fixed preview plans seven new files and one edit. Use `--verbose` to see the warnings.

![NetLift previews CQRS for Mvc5Basic. It plans seven new files and one edit, reports four warnings and writes no project files.](docs/modernize.png)

NetLift uses Roslyn syntax analysis. An action can hide a database write behind an ordinary method call. In the [MvcMusicStore sample pull request](https://github.com/wojciechowskiapp/MvcMusicStore.LegacyMigration/pull/2), the generated [`ShoppingCartAddToCartQuery`](https://github.com/wojciechowskiapp/MvcMusicStore.LegacyMigration/blob/c1b7723bf261bd1b6307e00a85c841287235fdc7/MvcMusicStore/Application/ShoppingCart/Queries/ShoppingCartAddToCartQuery.cs#L40-L47) calls `AddToCart`, which saves changes. Review each proposed query for side effects before applying a refactor.

Other historical sample diffs cover [ContosoUniversity](https://github.com/wojciechowskiapp/ContosoUniversity.LegacyMigration/pull/2) and [eShopModernizing](https://github.com/wojciechowskiapp/eShopModernizing.LegacyMigration/pull/2). These examples used earlier versions of NetLift.

## Scope and tests

NetLift focuses on C# web projects in classic `.sln` files. It does not convert Web Forms pages, WPF screens or Windows Forms UIs. Review code that depends on authentication, session state, request lifetimes or database writes. The CLI runs locally without a language model or an AI API key.

Run the NetLift test suite from the repository root.

```bash
dotnet test NetLift.sln
```

## License

See [LICENSE](LICENSE) for the [AGPL-3.0](LICENSE-AGPL) and [commercial](LICENSE-COMMERCIAL) options.
