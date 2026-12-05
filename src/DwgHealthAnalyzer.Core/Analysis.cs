using System.Text.Json;
using System.Text.Json.Serialization;

namespace DwgHealthAnalyzer.Core;

public sealed record DrawingFacts(string Name, string Format, long SizeBytes,
    int ModelEntities, int PaperEntities, int DefinitionEntities, int Layouts,
    int XrefRecords, int ReaderWarnings, int ReaderErrors);

public sealed record RuleCoverage(string RuleId, string Status, string Reason);

public sealed record AnalysisResult(int SchemaVersion, string AnalyzerVersion, string ReaderVersion,
    DateTimeOffset StartedUtc, long DurationMs, string AnalysisStatus, DrawingFacts Drawing,
    RuleCoverage[] Coverage, string RulesetVersion, RuleProfile Profile, Finding[] Findings, XrefFact[] Xrefs,
    Recommendation[] Recommendations);

public sealed record WorkerEvent(int ProtocolVersion, Guid RunId, string Type,
    string? Code = null, AnalysisResult? Result = null);

public static class AnalysisProtocol
{
    public const int Version = 1;
    public const int SchemaVersion = 3;
    public const string StartSignal = "start-v1";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        PropertyNameCaseInsensitive = false
    };

    public static readonly IReadOnlyList<string> RuleIds = Array.AsReadOnly(new[]
    {
        "INT-001", "INT-002", "INT-003", "BLOAT-001", "BLOAT-002",
        "GEO-002", "GEO-003", "GEO-004", "BLK-001", "BLK-002",
        "REF-001", "ANN-001", "LAYOUT-001", "COMP-001"
    });
}

public interface IDrawingReader
{
    DrawingSnapshot Read(string path);
}

public sealed class DrawingReadException(string code) : Exception(code)
{
    public string Code { get; } = code;
}
