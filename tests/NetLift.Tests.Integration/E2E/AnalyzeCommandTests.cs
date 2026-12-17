using System.Diagnostics;
using System.Text.Json;
using FluentAssertions;
using NetLift.Cli.Commands;

namespace NetLift.Tests.Integration.E2E;

public sealed class AnalyzeCommandTests : IDisposable
{
    private const string Solution = "Shop [dev].sln";
    private const string Output = "reports [dev]";
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("netlift-analyze-");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Json_WritesOnlyTheSavedReportToStdout(bool verbose)
    {
        CreateSolution();

        var (exitCode, stdout, stderr) = verbose
            ? await AnalyzeAsync(Solution, "--json", "--html", "--verbose")
            : await AnalyzeAsync(Solution, "--json");

        exitCode.Should().Be(0, stderr);
        using var report = JsonDocument.Parse(stdout);
        report.RootElement.GetProperty("targetFramework").GetString().Should().Be("net11.0");
        report.RootElement.GetProperty("totalProjects").GetInt32().Should().Be(1);
        report.RootElement.GetProperty("projects")[0].GetProperty("dependencyCount").GetInt32().Should().Be(1);
        stdout.TrimEnd().Should().Be(File.ReadAllText(Path.Combine(_directory.FullName, Output, "analysis.json")));
        File.Exists(Path.Combine(_directory.FullName, Output, "analysis.html")).Should().Be(verbose);
        stderr.Should().Contain("Missing [dev].csproj");
        stderr.Should().Contain("Cart [dev] -> Cart [dev]");
    }

    [Fact]
    public async Task Json_MissingOptionValueLeavesStdoutEmpty()
    {
        CreateSolution();
        var (exitCode, stdout, stderr) = await AnalyzeAsync(Solution, "--json", "--target");

        exitCode.Should().NotBe(0);
        stdout.Should().BeEmpty();
        stderr.Should().Contain("target");
    }

    [Fact]
    public async Task Summary_TreatsBracketsInNamesAndPathsAsText()
    {
        CreateSolution();

        var (exitCode, stdout, stderr) = await AnalyzeAsync(Solution, "--verbose", "--html", "--target", "net9.0");

        exitCode.Should().Be(0, stderr);
        stdout.Should().Contain("Shop [dev]").And.Contain("Cart [dev]").And.Contain(Output);
        stdout.Should().Contain($"netlift migrate \"{Solution}\" --dry-run --target net9.0");
    }

    [Theory]
    [InlineData(false, "not found")]
    [InlineData(true, "Invalid")]
    public async Task Json_InvalidSolution_WritesPathAndReasonToStderr(bool exists, string reason)
    {
        if (exists)
        {
            File.WriteAllText(Path.Combine(_directory.FullName, Solution), "invalid");
        }

        var (exitCode, stdout, stderr) = await AnalyzeAsync(Solution, "--json");

        exitCode.Should().Be(1);
        stdout.Should().BeEmpty();
        stderr.Should().Contain(Solution).And.Contain(reason);
        Directory.Exists(Path.Combine(_directory.FullName, Output)).Should().BeFalse();
    }

    private void CreateSolution()
    {
        File.WriteAllText(Path.Combine(_directory.FullName, Solution), """
            Microsoft Visual Studio Solution File, Format Version 12.00
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Cart [dev]", "Cart [dev].csproj", "{A8B4D6F2-3C9E-4A1B-8D5F-2E7C4B9A1F3D}"
            EndProject
            Project("{FAE04EC0-301F-11D3-BF4B-00C04F79EFBC}") = "Missing [dev]", "Missing [dev].csproj", "{B7E9A5C3-4D8F-4A2B-9E6C-1F3B5A8D2E7C}"
            EndProject
            """);
        File.WriteAllText(Path.Combine(_directory.FullName, "Cart [dev].csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup><TargetFramework>net48</TargetFramework></PropertyGroup>
              <ItemGroup><ProjectReference Include="Cart [dev].csproj" /></ItemGroup>
            </Project>
            """);
        File.WriteAllText(Path.Combine(_directory.FullName, "packages.config"), """
            <packages><package id="Newtonsoft.Json" version="13.0.3" /></packages>
            """);
    }

    private async Task<(int ExitCode, string Stdout, string Stderr)> AnalyzeAsync(params string[] args)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = _directory.FullName,
            ArgumentList = { typeof(AnalyzeCommand).Assembly.Location, "analyze" },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var arg in args)
        {
            start.ArgumentList.Add(arg);
        }
        start.ArgumentList.Add("--output");
        start.ArgumentList.Add(Output);

        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await stdout, await stderr);
    }

    public void Dispose() => _directory.Delete(recursive: true);
}
