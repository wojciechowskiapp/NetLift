namespace NetLift.Transforms;

/// <summary>Migration destinations are independent of the runtime hosting the CLI.</summary>
public static class MigrationTargets
{
    public const string Default = "net11.0";
    public const string Description = "Target framework (net6.0 through net11.0)";

    // Keep package recommendations and the generated .csproj on the same EF Core release.
    internal static IReadOnlyDictionary<string, string> EfCoreVersions { get; } = new Dictionary<string, string>
    {
        ["net6.0"] = "6.0.36",
        ["net7.0"] = "7.0.20",
        ["net8.0"] = "8.0.34",
        ["net9.0"] = "9.0.23",
        ["net10.0"] = "10.0.16",
        ["net11.0"] = "11.0.1"
    };

    public static bool IsSupported(string framework) => EfCoreVersions.ContainsKey(framework);

    public static string UnsupportedMessage(string framework) =>
        $"Unsupported target framework '{framework}'. Choose one of: {string.Join(", ", EfCoreVersions.Keys)}.";
}
