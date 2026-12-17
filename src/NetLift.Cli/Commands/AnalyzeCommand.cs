using System.Text.Json;
using NetLift.Analysis.Interfaces;
using NetLift.Core.Interfaces;
using NetLift.Core.Models;
using NetLift.Transforms;
using Spectre.Console;
using Spectre.Console.Cli;
using System.ComponentModel;

namespace NetLift.Cli.Commands;

/// <summary>
/// Command to analyze a solution for migration readiness.
/// </summary>
public sealed class AnalyzeCommand : AsyncCommand<AnalyzeCommand.Settings>
{
    private readonly ISolutionParser _solutionParser;
    private readonly IProjectParser _projectParser;
    private readonly IPackagesConfigParser _packagesConfigParser;
    private readonly IProjectTypeDetector _projectTypeDetector;
    private readonly IDependencyGraphBuilder _dependencyGraphBuilder;
    private readonly IReportBuilder _reportBuilder;
    private readonly IHtmlReportGenerator _htmlReportGenerator;

    /// <summary>
    /// Initializes a new instance of the <see cref="AnalyzeCommand"/> class.
    /// </summary>
    public AnalyzeCommand(
        ISolutionParser solutionParser,
        IProjectParser projectParser,
        IPackagesConfigParser packagesConfigParser,
        IProjectTypeDetector projectTypeDetector,
        IDependencyGraphBuilder dependencyGraphBuilder,
        IReportBuilder reportBuilder,
        IHtmlReportGenerator htmlReportGenerator)
    {
        _solutionParser = solutionParser ?? throw new ArgumentNullException(nameof(solutionParser));
        _projectParser = projectParser ?? throw new ArgumentNullException(nameof(projectParser));
        _packagesConfigParser = packagesConfigParser ?? throw new ArgumentNullException(nameof(packagesConfigParser));
        _projectTypeDetector = projectTypeDetector ?? throw new ArgumentNullException(nameof(projectTypeDetector));
        _dependencyGraphBuilder = dependencyGraphBuilder ?? throw new ArgumentNullException(nameof(dependencyGraphBuilder));
        _reportBuilder = reportBuilder ?? throw new ArgumentNullException(nameof(reportBuilder));
        _htmlReportGenerator = htmlReportGenerator ?? throw new ArgumentNullException(nameof(htmlReportGenerator));
    }

    /// <summary>
    /// Settings for the analyze command.
    /// </summary>
    public sealed class Settings : CommandSettings
    {
        /// <summary>
        /// Path to the solution file to analyze.
        /// </summary>
        [CommandArgument(0, "<SOLUTION>")]
        [Description("Path to solution file")]
        public string SolutionPath { get; set; } = string.Empty;

        /// <summary>
        /// Output directory for the analysis report.
        /// </summary>
        [CommandOption("-o|--output")]
        [Description("Output directory for report")]
        public string? OutputPath { get; set; }

        /// <summary>
        /// Target framework for migration.
        /// </summary>
        [CommandOption("-t|--target")]
        [Description(MigrationTargets.Description)]
        [DefaultValue(MigrationTargets.Default)]
        public string TargetFramework { get; set; } = MigrationTargets.Default;

        /// <summary>
        /// Enable verbose output.
        /// </summary>
        [CommandOption("-v|--verbose")]
        [Description("Enable verbose output")]
        [DefaultValue(false)]
        public bool Verbose { get; set; }

        /// <summary>
        /// Output JSON only without console summary.
        /// </summary>
        [CommandOption("--json")]
        [Description("Write the analysis report as JSON to stdout and diagnostics to stderr")]
        [DefaultValue(false)]
        public bool JsonOnly { get; set; }

        /// <summary>
        /// Generate HTML report in addition to JSON.
        /// </summary>
        [CommandOption("--html")]
        [Description("Generate HTML report")]
        [DefaultValue(false)]
        public bool GenerateHtml { get; set; }
    }

    /// <summary>
    /// Executes the analyze command.
    /// </summary>
    /// <param name="context">The command context.</param>
    /// <param name="settings">The command settings.</param>
    /// <returns>Exit code (0 for success).</returns>
    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings)
    {
        settings.TargetFramework = settings.TargetFramework.Trim().ToLowerInvariant();
        if (!MigrationTargets.IsSupported(settings.TargetFramework))
        {
            Console.Error.WriteLine(MigrationTargets.UnsupportedMessage(settings.TargetFramework));
            return 1;
        }

        try
        {
            if (!File.Exists(settings.SolutionPath))
            {
                Console.Error.WriteLine($"Error: Solution file not found: {settings.SolutionPath}");
                return 1;
            }

            if (!_solutionParser.IsValidSolutionFile(settings.SolutionPath))
            {
                Console.Error.WriteLine($"Error: Invalid solution file: {settings.SolutionPath}. Expected a Visual Studio .sln file.");
                return 1;
            }

            var report = settings.JsonOnly
                ? await AnalyzeAsync(settings)
                : await AnsiConsole.Progress().StartAsync(ctx => AnalyzeAsync(settings, ctx));

            var outputDir = settings.OutputPath ?? Path.Combine(Path.GetDirectoryName(settings.SolutionPath) ?? ".", "netlift-report");
            Directory.CreateDirectory(outputDir);
            var jsonPath = Path.Combine(outputDir, "analysis.json");
            var json = JsonSerializer.Serialize(report, new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });
            await File.WriteAllTextAsync(jsonPath, json);

            if (settings.GenerateHtml)
            {
                var htmlPath = Path.Combine(outputDir, "analysis.html");
                await File.WriteAllTextAsync(htmlPath, _htmlReportGenerator.Generate(report));
                if (!settings.JsonOnly)
                {
                    AnsiConsole.MarkupLineInterpolated($"[green]HTML report saved to:[/] {htmlPath}");
                }
            }

            if (settings.JsonOnly)
            {
                Console.WriteLine(json);
                return 0;
            }

            DisplaySummary(report, settings.Verbose);
            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLineInterpolated($"[green]JSON report saved to:[/] {jsonPath}");
            AnsiConsole.MarkupLineInterpolated($"[blue]Next step:[/] netlift migrate \"{settings.SolutionPath}\" --dry-run --target {settings.TargetFramework}");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Error: Analysis failed: {(settings.Verbose ? ex.ToString() : ex.Message)}");
            return 1;
        }
    }

    private async Task<AnalysisReport> AnalyzeAsync(Settings settings, ProgressContext? progress = null)
    {
        var parseTask = progress?.AddTask("[cyan]Parsing solution[/]");
        var solution = await _solutionParser.ParseAsync(settings.SolutionPath);
        parseTask?.Increment(100);

        var projects = solution.Projects.Where(p => p.DetectedType != ProjectType.SolutionFolder).ToList();
        if (settings.Verbose)
        {
            Console.Error.WriteLine($"Projects found: {projects.Count}");
        }

        var projectInfos = new List<ProjectInfo>();
        var analyzeTask = projects.Count > 0
            ? progress?.AddTask("[cyan]Analyzing projects[/]", maxValue: projects.Count)
            : null;
        foreach (var project in projects)
        {
            if (!File.Exists(project.AbsolutePath))
            {
                Console.Error.WriteLine($"Warning: Skipping missing project file: {project.AbsolutePath}");
            }
            else if (!_projectParser.CanParse(project.AbsolutePath))
            {
                Console.Error.WriteLine($"Warning: Skipping project that could not be parsed: {project.AbsolutePath}");
            }
            else
            {
                var info = await _projectParser.AnalyzeAsync(project.AbsolutePath);
                var packagePath = Path.Combine(Path.GetDirectoryName(project.AbsolutePath) ?? ".", "packages.config");
                if (File.Exists(packagePath))
                {
                    info.PackageReferences.AddRange(_packagesConfigParser.Parse(packagePath));
                }
                projectInfos.Add(info);
            }
            analyzeTask?.Increment(1);
        }

        var graphTask = progress?.AddTask("[cyan]Building dependency graph[/]");
        var graph = _dependencyGraphBuilder.Build(solution, projectInfos);
        graphTask?.Increment(100);
        foreach (var cycle in graph.CircularPaths)
        {
            Console.Error.WriteLine($"Warning: Circular dependency: {cycle}");
        }

        var reportTask = progress?.AddTask("[cyan]Generating report[/]");
        var report = _reportBuilder.BuildReport(solution, projectInfos, settings.TargetFramework);
        reportTask?.Increment(100);
        return report;
    }

    private static void DisplaySummary(AnalysisReport report, bool verbose)
    {
        AnsiConsole.WriteLine();

        // Create summary table
        var table = new Table()
            .Border(TableBorder.Rounded)
            .BorderColor(Color.Purple);

        table.AddColumn(new TableColumn("[bold]NetLift Analysis Report[/]").Centered());

        table.AddRow($"[cyan]Solution:[/] {Markup.Escape(report.SolutionName)}");
        table.AddRow($"[cyan]Projects:[/] {report.TotalProjects}");
        table.AddRow($"[cyan]Target:[/] {Markup.Escape(report.TargetFramework)}");
        table.AddRow($"[cyan]Complexity:[/] {report.OverallComplexity?.Level.ToString() ?? "Unknown"} (Score: {report.OverallComplexity?.Score ?? 0}/100)");

        AnsiConsole.Write(table);

        // Display project breakdown
        if (verbose && report.Projects.Any())
        {
            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine("[bold]Project Breakdown:[/]");

            var projectTable = new Table()
                .Border(TableBorder.Simple)
                .BorderColor(Color.Grey);

            projectTable.AddColumn("Project");
            projectTable.AddColumn("Type");
            projectTable.AddColumn("Complexity");
            projectTable.AddColumn("Dependencies");

            foreach (var project in report.Projects)
            {
                var complexityColor = (project.Complexity?.Level ?? ComplexityLevel.Low) switch
                {
                    ComplexityLevel.Low => "green",
                    ComplexityLevel.Medium => "yellow",
                    ComplexityLevel.High => "orange1",
                    ComplexityLevel.VeryHigh => "red",
                    _ => "white"
                };

                projectTable.AddRow(
                    Markup.Escape(project.ProjectName),
                    project.PrimaryType.ToString(),
                    $"[{complexityColor}]{project.Complexity?.Level.ToString() ?? "Unknown"}[/]",
                    project.DependencyCount.ToString()
                );
            }

            AnsiConsole.Write(projectTable);
        }

        // Display issues
        if (report.Issues.Any())
        {
            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine($"[bold]Issues Found:[/] {report.Issues.Count}");

            var errors = report.Issues.Count(i => i.Severity == IssueSeverity.Error);
            var warnings = report.Issues.Count(i => i.Severity == IssueSeverity.Warning);

            if (errors > 0)
            {
                AnsiConsole.MarkupLine($"  [red]Errors:[/] {errors}");
            }

            if (warnings > 0)
            {
                AnsiConsole.MarkupLine($"  [yellow]Warnings:[/] {warnings}");
            }

            if (verbose)
            {
                AnsiConsole.WriteLine();
                foreach (var issue in report.Issues.Take(5))
                {
                    var severityColor = issue.Severity == IssueSeverity.Error ? "red" : "yellow";
                    AnsiConsole.MarkupLine($"  [{severityColor}]{issue.Severity}:[/] {Markup.Escape(issue.Description)}");
                }

                if (report.Issues.Count > 5)
                {
                    AnsiConsole.MarkupLine($"  [dim]... and {report.Issues.Count - 5} more (see JSON report)[/]");
                }
            }
        }

        // Display migration phases
        if (report.RecommendedPhases.Any())
        {
            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine("[bold]Recommended Migration Phases:[/]");

            foreach (var phase in report.RecommendedPhases)
            {
                AnsiConsole.MarkupLineInterpolated($"  [cyan]Phase {phase.Order}:[/] {phase.Name}");
                AnsiConsole.WriteLine($"    {phase.Description}");
                AnsiConsole.MarkupLine($"    [dim]Projects:[/] {phase.AffectedProjects.Count}");
                if (verbose)
                {
                    foreach (var project in phase.AffectedProjects.Take(3))
                    {
                        AnsiConsole.WriteLine($"      - {project}");
                    }
                    if (phase.AffectedProjects.Count > 3)
                    {
                        AnsiConsole.MarkupLine($"      [dim]... and {phase.AffectedProjects.Count - 3} more[/]");
                    }
                }
            }
        }

        // Display auto-migration percentage
        AnsiConsole.WriteLine();
        var percentage = report.EstimatedAutoMigrationPercentage;
        var barColor = percentage switch
        {
            >= 80 => Color.Green,
            >= 60 => Color.Yellow,
            >= 40 => Color.Orange1,
            _ => Color.Red
        };

        AnsiConsole.Write(new BarChart()
            .Width(60)
            .Label("[bold]Estimated Auto-Migration[/]")
            .CenterLabel()
            .AddItem("Auto-migratable", percentage, barColor)
            .AddItem("Manual required", 100 - percentage, Color.Grey));
    }
}
