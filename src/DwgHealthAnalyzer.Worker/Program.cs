using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using DwgHealthAnalyzer.Core;
using DwgHealthAnalyzer.Reader;

if (args.Length == 0 || args[0] != "--analyze")
    return ResearchProbe.Run(args);
if (args.Length is < 3 or > 4 || !Guid.TryParseExact(args[1], "D", out Guid runId) ||
    Console.ReadLine() != AnalysisProtocol.StartSignal)
    return 2;

Console.OutputEncoding = new UTF8Encoding(false);
var started = DateTimeOffset.UtcNow;
var elapsed = Stopwatch.StartNew();
Send("progress", "reading");
try
{
    string profileId = args.Length == 4 ? args[3] : "unknown";
    if (!RuleProfile.IsSupported(profileId))
    {
        Send("error", "invalid_profile");
        return 1;
    }
    var profile = RuleProfile.Named(profileId);
    var recommendations = RecommendationCatalog.All.ToArray();
    var snapshot = new AcadDrawingReader().Read(args[2]);
    var report = RuleEngine.Evaluate(snapshot, profile);
    string version = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
    Send("result", result: new AnalysisResult(AnalysisProtocol.SchemaVersion, version,
        AcadDrawingReader.Version, started, elapsed.ElapsedMilliseconds, "partial", snapshot.Drawing,
        report.Coverage, RuleEngine.Version, profile, report.Findings, snapshot.Xrefs, recommendations));
    return 0;
}
catch (Exception error)
{
    string code = error switch
    {
        DrawingReadException read => read.Code,
        FileNotFoundException or DirectoryNotFoundException => "source_missing",
        UnauthorizedAccessException => "source_access",
        EndOfStreamException => "reader_failed",
        InvalidDataException or JsonException or ArgumentOutOfRangeException => "analysis_failed",
        IOException io when (io.HResult & 0xFFFF) == 32 => "source_busy",
        OutOfMemoryException => "memory_exhausted",
        _ => "reader_failed"
    };
    Console.Error.WriteLine(error.GetType().Name);
    Send("error", code, detectedFormat: (error as DrawingReadException)?.DetectedFormat);
    return 1;
}

void Send(string type, string? code = null, AnalysisResult? result = null, string? detectedFormat = null)
{
    var message = new WorkerEvent(AnalysisProtocol.Version, runId, type, code, result, detectedFormat);
    Console.WriteLine(JsonSerializer.Serialize(message, AnalysisProtocol.Json));
}
