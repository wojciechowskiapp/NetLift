using FluentAssertions;
using Moq;
using NetLift.Analysis;
using NetLift.Cli.Commands;
using NetLift.Core.Interfaces;
using NetLift.Core.Models;

namespace NetLift.Tests.Unit.Commands;

public sealed class AnalyzeCommandTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("netlift-analyze-");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ExecuteAsync_ParsesSolutionProjectAndPackagesOnce(bool jsonOnly)
    {
        var solutionPath = Path.Combine(_directory.FullName, "Shop.sln");
        var projectPath = Path.Combine(_directory.FullName, "Cart.csproj");
        var packagesPath = Path.Combine(_directory.FullName, "packages.config");
        File.WriteAllText(solutionPath, "");
        File.WriteAllText(projectPath, "");
        File.WriteAllText(packagesPath, "");

        var solutions = new Mock<ISolutionParser>();
        solutions.Setup(p => p.IsValidSolutionFile(solutionPath)).Returns(true);
        solutions.Setup(p => p.ParseAsync(solutionPath, default)).ReturnsAsync(new SolutionInfo
        {
            FilePath = solutionPath,
            Projects = { new SolutionProject { AbsolutePath = projectPath } }
        });
        var projects = new Mock<IProjectParser>();
        projects.Setup(p => p.CanParse(projectPath)).Returns(true);
        projects.Setup(p => p.AnalyzeAsync(projectPath, default))
            .ReturnsAsync(new ProjectInfo { FilePath = projectPath });
        var packages = new Mock<IPackagesConfigParser>();
        packages.Setup(p => p.Parse(packagesPath)).Returns([]);
        var detector = new ProjectTypeDetector();
        var command = new AnalyzeCommand(solutions.Object, projects.Object, packages.Object, detector,
            new DependencyGraphBuilder(), new AnalysisReportBuilder(detector), Mock.Of<IHtmlReportGenerator>());

        var exitCode = await command.ExecuteAsync(null!, new AnalyzeCommand.Settings
        {
            SolutionPath = solutionPath,
            JsonOnly = jsonOnly
        });

        exitCode.Should().Be(0);
        solutions.Verify(p => p.ParseAsync(solutionPath, default), Times.Once);
        projects.Verify(p => p.AnalyzeAsync(projectPath, default), Times.Once);
        packages.Verify(p => p.Parse(packagesPath), Times.Once);
    }

    public void Dispose() => _directory.Delete(recursive: true);
}
