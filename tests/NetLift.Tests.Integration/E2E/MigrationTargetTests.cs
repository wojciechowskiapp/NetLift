using System.Diagnostics;
using System.Security.Cryptography;
using System.Xml.Linq;
using FluentAssertions;
using NetLift.Cli.Commands;

namespace NetLift.Tests.Integration.E2E;

[Collection("E2E")]
public sealed class MigrationTargetTests : E2ETestBase
{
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
        output.Should().Contain("No projects were processed");
    }

    [Fact]
    public async Task Migrate_PreviewLeavesTheSolutionUntouched()
    {
        CopyFixtureToWorkingDirectory();
        var before = Snapshot();
        var (exit, output) = await RunAsync("migrate", "Mvc5Basic.sln", "--dry-run");

        exit.Should().Be(0, output);
        output.Should().Contain("net11.0");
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
