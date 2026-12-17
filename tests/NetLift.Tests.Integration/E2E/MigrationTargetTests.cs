using System.Diagnostics;
using System.Security.Cryptography;
using System.Xml.Linq;
using FluentAssertions;
using NetLift.Cli.Commands;

namespace NetLift.Tests.Integration.E2E;

[Collection("E2E")]
public sealed class MigrationTargetTests : E2ETestBase
{
    [Fact]
    public async Task Modernize_BareSdkProjectName_ReportsPossibleQueryWritesWithoutEditing()
    {
        await File.WriteAllTextAsync(Path.Combine(WorkingDirectory, "Store.csproj"),
            "<Project Sdk='Microsoft.NET.Sdk.Web'><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>");
        await File.WriteAllTextAsync(Path.Combine(WorkingDirectory, "CartController.cs"), """
            public class CartController : Controller
            {
                public ActionResult AddToCart(Album album)
                {
                    cart.AddToCart(album);
                    return View();
                }
            }
            """);
        var before = Snapshot();
        var (exit, output) = await RunAsync("modernize", "Store.csproj", "--pattern", "cqrs", "--analyze-only");
        exit.Should().Be(0, output);
        output.Should().Contain("MOD012").And.Contain("CartController.cs:5");
        Snapshot().Should().BeEquivalentTo(before);
    }

    [Theory]
    [InlineData("migrate", "Mvc5Basic.sln", "--dryrun")]
    [InlineData("migrate", "Mvc5Basic.sln", "--dry-run-output", "report.md")]
    [InlineData("modernize", "Mvc5Basic/Mvc5Basic.csproj", "--pattern", "cqrs", "--dryrun")]
    public async Task InvalidPreviewOptions_FailBeforeAnyWrites(params string[] args)
    {
        CopyFixtureToWorkingDirectory();
        var before = Snapshot();
        var (exit, output) = await RunAsync(args);
        exit.Should().NotBe(0);
        output.Should().Contain("dry");
        Snapshot().Should().BeEquivalentTo(before);
    }

    [Theory]
    [InlineData("Missing.csproj", null)]
    [InlineData("Broken.csproj", "<blah>")]
    [InlineData("Modern.csproj", "<Project Sdk='Microsoft.NET.Sdk'><PropertyGroup><TargetFramework>net8.0</TargetFramework></PropertyGroup></Project>")]
    [InlineData("Legacy.vbproj", "<Project xmlns='http://schemas.microsoft.com/developer/msbuild/2003'/>")]
    public async Task InvalidSecondProject_FailsPreviewAndLeavesBothProjectsUntouched(string file, string? content)
    {
        CopyFixtureToWorkingDirectory();
        if (content != null)
            File.WriteAllText(Path.Combine(WorkingDirectory, file), content);

        var sln = Path.Combine(WorkingDirectory, "Mvc5Basic.sln");
        var second = $"Project(\"{{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}}\") = \"Other [test]\", \"{file}\", \"{{EF37937A-7B71-417E-8515-42EB30B96E0E}}\"\nEndProject";
        File.WriteAllText(sln, File.ReadAllText(sln).Replace("EndProject", $"EndProject\n{second}"));
        var before = Snapshot();

        var preview = await RunAsync("migrate", "Mvc5Basic.sln", "--dry-run", "--dry-run-output", "report.md");
        preview.Exit.Should().NotBe(0);
        var report = Path.Combine(WorkingDirectory, "report.md");
        File.ReadAllText(report).Should().Contain(file).And.Contain("Migration would fail");
        File.Delete(report);
        Snapshot().Should().BeEquivalentTo(before);

        var apply = await RunAsync("migrate", "Mvc5Basic.sln", "--no-backup");
        apply.Exit.Should().NotBe(0);
        apply.Output.Should().Contain(file);
        Snapshot().Should().BeEquivalentTo(before);
    }

    [Theory]
    [InlineData("analyze", "net111.0")]
    [InlineData("migrate", "net11")]
    public async Task UnknownTarget_IsRejectedBeforeWriting(string command, string target)
    {
        CopyFixtureToWorkingDirectory();
        var before = Snapshot();
        var (exit, output) = await RunAsync(command, "Mvc5Basic.sln", "--target", target);

        exit.Should().NotBe(0);
        output.Should().Contain("Unsupported target framework").And.Contain("net11.0");
        Snapshot().Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task Migrate_MissingProjectsCannotReportSuccess()
    {
        File.Copy(Path.Combine(FixturePath, "Mvc5Basic.sln"), Path.Combine(WorkingDirectory, "Mvc5Basic.sln"));
        var (exit, output) = await RunAsync("migrate", "Mvc5Basic.sln");

        exit.Should().NotBe(0);
        output.Should().Contain("Mvc5Basic.csproj");
    }

    [Fact]
    public async Task Migrate_PreviewLeavesTheSolutionUntouched()
    {
        const string folder = "Shop [dev]";
        CopyDirectory(FixturePath, Path.Combine(WorkingDirectory, folder));
        var before = Snapshot();
        var (exit, output) = await RunAsync("migrate", Path.Combine(folder, "Mvc5Basic.sln"), "--dry-run");

        exit.Should().Be(0, output);
        output.Should().Contain("net11.0").And.Contain(folder);
        Snapshot().Should().BeEquivalentTo(before);
    }

    [Theory]
    [InlineData("net10.0")]
    [InlineData("net11.0")]
    public async Task Migrate_MvcFixture_ProducesWebProjectForRequestedTarget(string target)
    {
        CopyFixtureToWorkingDirectory();
        var (exit, output) = await RunAsync("migrate", "Mvc5Basic.sln", "--target", target);
        exit.Should().Be(0, output);
        output.Should().Contain("Port authentication and middleware manually");

        var project = XDocument.Load(Path.Combine(WorkingDirectory, "Mvc5Basic", "Mvc5Basic.csproj"));
        project.Root!.Attribute("Sdk")!.Value.Should().Be("Microsoft.NET.Sdk.Web");
        project.Descendants("TargetFramework").Single().Value.Should().Be(target);
        var packages = project.Descendants("PackageReference").ToDictionary(
            p => p.Attribute("Include")!.Value, p => p.Attribute("Version")!.Value);
        packages["Microsoft.EntityFrameworkCore"].Should().StartWith(target[3..] + ".");
        packages.Should().NotContainKey("Microsoft.AspNet.Identity.Owin");

#if NET11_0_OR_GREATER
        if (target == "net11.0")
        {
            // Validate builds the actual migrated copy. It must report the project's target.
            var validation = await RunAsync("validate", "Mvc5Basic.sln", "--skip-tests");
            validation.Exit.Should().Be(0, validation.Output);
            File.ReadAllText(Path.Combine(WorkingDirectory, "validation-report.html"))
                .Should().Contain("Target: net11.0");
        }
#endif
    }

    private Dictionary<string, string> Snapshot() =>
        Directory.GetFiles(WorkingDirectory, "*", SearchOption.AllDirectories)
            .ToDictionary(path => path, path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));

    private async Task<(int Exit, string Output)> RunAsync(params string[] args)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = WorkingDirectory,
            ArgumentList = { typeof(MigrateCommand).Assembly.Location },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var arg in args)
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await stdout + await stderr);
    }
}
