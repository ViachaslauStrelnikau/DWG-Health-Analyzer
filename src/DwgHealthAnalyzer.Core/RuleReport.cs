using System.Text.Json;

namespace DwgHealthAnalyzer.Core;

public sealed record RuleProfile(string Id, int RegApps = 1000, int PolylineVertices = 10000,
    int BlockDepth = 10, int AnnotationScales = 100, int GraphNodes = 50000, int GraphEdges = 250000,
    int GraphDepthLimit = 1024, long ExpansionLimit = 1_000_000_000, int Examples = 100)
{
    private static readonly Lazy<RuleProfile> Default = new(LoadDefault);

    public static bool IsSupported(string id) => id is "unknown" or "2d" or "3d";

    public static RuleProfile Named(string id) => IsSupported(id)
        ? Default.Value with { Id = id }
        : throw new ArgumentException("Unknown drawing profile.", nameof(id));

    public void Validate()
    {
        if (!IsSupported(Id) || RegApps < 1 || PolylineVertices < 1 || BlockDepth < 1 || AnnotationScales < 1 ||
            GraphNodes < 1 || GraphEdges < 1 || GraphDepthLimit <= BlockDepth ||
            ExpansionLimit is < 1 or long.MaxValue || Examples is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(RuleProfile));
    }

    private static RuleProfile LoadDefault()
    {
        using var resource = typeof(RuleProfile).Assembly.GetManifestResourceStream("p0-profile.json")
            ?? throw new InvalidDataException("Missing rule configuration.");
        using var json = JsonDocument.Parse(resource);
        string[] fields = ["id", "regApps", "polylineVertices", "blockDepth", "annotationScales",
            "graphNodes", "graphEdges", "graphDepthLimit", "expansionLimit", "examples"];
        if (json.RootElement.ValueKind != JsonValueKind.Object ||
            !json.RootElement.EnumerateObject().Select(property => property.Name)
                .Order(StringComparer.Ordinal).SequenceEqual(fields.Order(StringComparer.Ordinal)))
            throw new InvalidDataException("Incomplete or unexpected rule configuration.");
        var profile = json.RootElement.Deserialize<RuleProfile>(AnalysisProtocol.Json)
            ?? throw new InvalidDataException("Missing rule profile.");
        profile.Validate();
        return profile;
    }
}

public sealed record Metric(string Name, long Value, string Unit, long? Threshold = null);

public sealed record ObjectExample(string Handle, string Type, string? Layer, string Space,
    string Owner, long? Count = null, long? SecondaryCount = null, string? Label = null, double? Scale = null);

public sealed record MetricGroup(string Space, string Dimension, string Name, long Count);

public sealed record Finding(string RuleId, int RuleVersion, string Status, string Confidence, string Impact,
    string? RecommendationId, Metric[] Metrics, ObjectExample[] Objects, long ObjectCount,
    MetricGroup[] Groups, int GroupCount, string[] Limitations);

public sealed record RuleReport(RuleCoverage[] Coverage, Finding[] Findings);
