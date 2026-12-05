using System.Diagnostics;
using System.Text;
using System.Text.Json;
using DwgHealthAnalyzer.Core;
using DwgHealthAnalyzer.Reader;

if (args.Length == 0 || args[0] != "--analyze")
    return ResearchProbe.Run(args);
if (args.Length != 3 || !Guid.TryParseExact(args[1], "D", out Guid runId) ||
    Console.ReadLine() != AnalysisProtocol.StartSignal)
    return 2;

Console.OutputEncoding = new UTF8Encoding(false);
var started = DateTimeOffset.UtcNow;
var elapsed = Stopwatch.StartNew();
Send("progress", "reading");
try
{
    DrawingFacts facts = new AcadDrawingReader().Read(args[2]);
    var coverage = AnalysisProtocol.RuleIds.Select(id =>
        new RuleCoverage(id, "not_checked", "rule_not_implemented")).ToArray();
    Send("result", result: new AnalysisResult(AnalysisProtocol.SchemaVersion, "0.1.0",
        AcadDrawingReader.Version, started, elapsed.ElapsedMilliseconds, "partial", facts, coverage));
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
        IOException io when (io.HResult & 0xFFFF) == 32 => "source_busy",
        OutOfMemoryException => "memory_exhausted",
        _ => "reader_failed"
    };
    Console.Error.WriteLine(error.GetType().Name);
    Send("error", code);
    return 1;
}

void Send(string type, string? code = null, AnalysisResult? result = null)
{
    var message = new WorkerEvent(AnalysisProtocol.Version, runId, type, code, result);
    Console.WriteLine(JsonSerializer.Serialize(message, AnalysisProtocol.Json));
}
