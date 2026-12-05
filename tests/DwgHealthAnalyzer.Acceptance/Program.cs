using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using DwgHealthAnalyzer.App;
using DwgHealthAnalyzer.Core;

if (args is ["--idle"])
{
    await Task.Delay(Timeout.Infinite);
    return 0;
}

if (args is ["--analyze", var id, var scenario])
{
    if (Console.ReadLine() != AnalysisProtocol.StartSignal)
        return 2;

    switch (Path.GetFileNameWithoutExtension(scenario))
    {
        case "oversize":
            Console.Write(new string('x', 8192));
            Console.Out.Flush();
            await Task.Delay(Timeout.Infinite);
            break;
        case "bad-schema":
            Console.WriteLine(JsonSerializer.Serialize(new { protocolVersion = AnalysisProtocol.Version + 1, runId = id, type = "progress" }));
            return 0;
        case "memory":
            const uint commitAndReserve = 0x3000;
            const uint readWrite = 4;
            if (Native.VirtualAlloc(IntPtr.Zero, 256 << 20, commitAndReserve, readWrite) == IntPtr.Zero)
            {
                Console.WriteLine(JsonSerializer.Serialize(new WorkerEvent(AnalysisProtocol.Version, Guid.Parse(id), "error",
                    "allocation_denied"), AnalysisProtocol.Json));
                return 1;
            }
            return 77;
        case "sleep":
            using (var child = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, "--idle")
                   { UseShellExecute = false, CreateNoWindow = true })!)
            {
                File.WriteAllText(scenario, child.Id.ToString());
                await Task.Delay(Timeout.Infinite);
            }
            break;
    }
    return 77;
}

if (args is ["--synthetic", var fixtureDirectory])
{
    SyntheticDrawings.Create(fixtureDirectory);
    return 0;
}

if (args is ["--formats", var formatsWorker, var formatsDirectory])
{
    var supervisor = new WorkerSupervisor(formatsWorker, WorkerLimits.Default with { Timeout = TimeSpan.FromSeconds(30) });
    foreach (string format in new[] { "AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" })
    {
        string host = Path.Combine(formatsDirectory, format, "fixture.dwg");
        string dependency = Path.Combine(formatsDirectory, format, "dependency.dwg");
        string sourceHash = Hash(host), dependencyHash = Hash(dependency);
        var result = await supervisor.AnalyzeAsync(host);
        var geometry = result.Findings.Single(item => item.RuleId == "GEO-004");
        Check(result.Drawing.Format == format && result.Drawing.FormatName == DwgFormats.DisplayName(format) &&
            result.Drawing is { ModelEntities: 2, PaperEntities: 1, Layouts: 1, XrefRecords: 1 } &&
            result.Xrefs.Single() is { LocalStatus: "found", Kind: "overlay" } &&
            geometry.Groups.Any(group => group is { Space: "model", Dimension: "layer", Name: "Слой_Проверка", Count: 1 }),
            $"{format} fixture, Cyrillic layer and XREF");
        using var json = new MemoryStream();
        await DwgHealthAnalyzer.Reporting.JsonReport.WriteAsync(json, result);
        using var encoded = JsonDocument.Parse(json.ToArray());
        var info = encoded.RootElement.GetProperty("drawing");
        Check(info.GetProperty("format").GetString() == format &&
            info.GetProperty("formatName").GetString() == DwgFormats.DisplayName(format) &&
            Hash(host) == sourceHash && Hash(dependency) == dependencyHash,
            $"{format} report and input SHA-256");
    }
    return 0;
}

if (args is ["--reference-formats", var referenceWorker, var referenceDirectory])
{
    var supervisor = new WorkerSupervisor(referenceWorker, WorkerLimits.Default with { Timeout = TimeSpan.FromSeconds(30) });
    foreach (string format in new[] { "AC1015", "AC1018", "AC1021", "AC1024", "AC1027", "AC1032" })
    {
        string path = Path.Combine(referenceDirectory, $"sample_{format}.dwg");
        string before = Hash(path);
        var result = await supervisor.AnalyzeAsync(path);
        var groups = result.Findings.Single(item => item.RuleId == "GEO-004").Groups;
        // Expected top-level counts from the matching AutoCAD-authored ASCII DXF.
        Check(result.Drawing.Format == format &&
            result.Drawing is { ModelEntities: 163, PaperEntities: 6, ReaderErrors: 0 } &&
            groups.Any(group => group is { Space: "model", Dimension: "type", Name: "LINE", Count: 26 }) &&
            groups.Any(group => group is { Space: "model", Dimension: "type", Name: "INSERT", Count: 6 }) &&
            groups.Any(group => group is { Space: "paper", Dimension: "type", Name: "VIEWPORT", Count: 6 }) &&
            Hash(path) == before, $"{format} independent AutoCAD reference and SHA-256");
    }
    return 0;
}

if (args is ["--corpus", var corpusWorker, var directory])
{
    var supervisor = new WorkerSupervisor(corpusWorker, WorkerLimits.Default with { Timeout = TimeSpan.FromSeconds(30) });
    string[] drawings = Directory.GetFiles(directory, "*.dwg");
    Check(drawings.Length > 0, "nonempty DWG corpus");
    var clock = Stopwatch.StartNew();
    int withReaderErrors = 0;
    var byFormat = new SortedDictionary<string, int>(StringComparer.Ordinal);
    foreach (string path in drawings)
    {
        string before = Hash(path);
        var result = await supervisor.AnalyzeAsync(path);
        byFormat[result.Drawing.Format] = byFormat.GetValueOrDefault(result.Drawing.Format) + 1;
        if (result.Drawing.ReaderErrors > 0)
            withReaderErrors++;
        if (before != Hash(path))
            throw new InvalidOperationException("Corpus source hash changed.");
    }
    Console.WriteLine($"PASS corpus: {drawings.Length} DWG, {withReaderErrors} with reader errors, {clock.Elapsed.TotalSeconds:F1} s");
    Console.WriteLine(string.Join(", ", byFormat.Select(item => $"{item.Key}: {item.Value}")));
    return 0;
}

if (args.Length is < 3 or > 4)
{
    Console.Error.WriteLine("Usage: acceptance <worker-exe> <AC1032-with-local-xref> <referenced-dwg> [stage-0-reference]");
    Console.Error.WriteLine("       acceptance --corpus <worker-exe> <DWG-directory>");
    Console.Error.WriteLine("       acceptance --formats <worker-exe> <synthetic-format-directory>");
    Console.Error.WriteLine("       acceptance --reference-formats <worker-exe> <ACadSharp-AutoCAD-samples-directory>");
    return 2;
}
string workerPath = args[0], drawingPath = args[1], xrefPath = args[2];

var temp = Directory.CreateTempSubdirectory("dwg-stage1-");
try
{
    var drawing = Path.Combine(temp.FullName, "Эталон с пробелами.dwg");
    File.Copy(drawingPath, drawing);
    string originalHash = Hash(drawingPath);
    string xrefHash = Hash(xrefPath);

    var actual = new WorkerSupervisor(workerPath, WorkerLimits.Default);
    var result = await actual.AnalyzeAsync(drawingPath);
    await RuleChecks.Run(temp.FullName, result);
    await InterfaceChecks.Run(temp.FullName, result, workerPath, drawingPath, xrefPath);
    Check(result.Drawing.XrefRecords > 0, "XREF fixture contains a reference");
    Check(result.Drawing.ModelEntities > 0, "AC1032 model facts");
    Check((await actual.AnalyzeAsync(drawing)).Drawing.Name == Path.GetFileName(drawing),
        "Unicode and spaces");
    Check((await actual.AnalyzeAsync(drawingPath, profile: "2d")).Profile.Id == "2d", "profile through worker");
    if (args.Length == 4)
    {
        var reference = await actual.AnalyzeAsync(args[3]);
        var layout = reference.Findings.Single(finding => finding.RuleId == "LAYOUT-001");
        var entities = reference.Findings.Single(finding => finding.RuleId == "GEO-004");
        Check(reference.Drawing is { ModelEntities: 1835, PaperEntities: 1 } &&
            layout.Metrics.Single(metric => metric.Name == "observedViewports").Value == 1 &&
            entities.Groups.Any(group => group is { Space: "paper", Name: "VIEWPORT", Count: 1 }),
            "AutoCAD 2027 stage 0 reference counts");
        Check(result.Xrefs.Any(xref => xref is { Kind: "overlay", PathKind: "relative", LocalStatus: "found" }),
            "AutoCAD 2027 overlay comparison");
    }

    await Expect("source_missing", () => actual.AnalyzeAsync(Path.Combine(temp.FullName, "missing.dwg")));
    var truncated = Path.Combine(temp.FullName, "truncated.dwg");
    File.WriteAllText(truncated, "AC1032");
    await Expect("reader_failed", () => actual.AnalyzeAsync(truncated), "AC1032");
    File.WriteAllText(truncated, "AC1027");
    await Expect("reader_failed", () => actual.AnalyzeAsync(truncated), "AC1027");
    File.WriteAllText(truncated, "AC1014");
    await Expect("legacy_format", () => actual.AnalyzeAsync(truncated), "AC1014");
    File.WriteAllText(truncated, "AC1036");
    await Expect("unsupported_format", () => actual.AnalyzeAsync(truncated), "AC1036");
    File.WriteAllText(truncated, "NO_DWG");
    await Expect("unknown_format", () => actual.AnalyzeAsync(truncated));
    await Expect("non_local_source", () => actual.AnalyzeAsync(@"\\example.invalid\share\input.dwg"));
    using (File.Open(drawing, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
        await Expect("source_busy", () => actual.AnalyzeAsync(drawing));

    Check(Hash(drawing) == originalHash && Hash(drawingPath) == originalHash && Hash(xrefPath) == xrefHash,
        "DWG and XREF SHA-256");

    string fake = Environment.ProcessPath!;
    var fixture = new WorkerSupervisor(fake, WorkerLimits.Default with { OutputBytes = 1024 });
    await Expect("worker_exit", () => fixture.AnalyzeAsync(Path.Combine(temp.FullName, "crash")));
    await Expect("worker_protocol", () => fixture.AnalyzeAsync(Path.Combine(temp.FullName, "bad-schema")));
    await Expect("output_limit", () => fixture.AnalyzeAsync(Path.Combine(temp.FullName, "oversize")));
    var memory = new WorkerSupervisor(fake, WorkerLimits.Default with { MemoryBytes = 128UL << 20 });
    await Expect("allocation_denied", () => memory.AnalyzeAsync(Path.Combine(temp.FullName, "memory")));

    string pidFile = Path.Combine(temp.FullName, "sleep");
    var timed = new WorkerSupervisor(fake, WorkerLimits.Default with { Timeout = TimeSpan.FromSeconds(3) });
    await Expect("timeout", () => timed.AnalyzeAsync(pidFile));
    await CheckChildStopped(pidFile);

    File.Delete(pidFile);
    using var cancel = new CancellationTokenSource();
    Task<AnalysisResult> running = fixture.AnalyzeAsync(pidFile, cancellationToken: cancel.Token);
    try
    {
        await WaitForChild(pidFile).WaitAsync(TimeSpan.FromSeconds(5));
    }
    finally { cancel.Cancel(); }

    try
    {
        await running;
        throw new Exception("Expected cancellation");
    }
    catch (OperationCanceledException) when (cancel.IsCancellationRequested)
    {
        Console.WriteLine("PASS cancellation");
    }
    await CheckChildStopped(pidFile);
    return 0;
}
finally
{
    temp.Delete(recursive: true);
}

static async Task WaitForChild(string path)
{
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    while (!File.Exists(path) || new FileInfo(path).Length == 0)
        await Task.Delay(20, deadline.Token);
}

static async Task CheckChildStopped(string path)
{
    int pid = int.Parse(File.ReadAllText(path));
    try
    {
        using var child = Process.GetProcessById(pid);
        await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }
    catch (ArgumentException) { }
    Console.WriteLine("PASS worker process tree stopped");
}

static async Task Expect(string code, Func<Task<AnalysisResult>> analyze, string? format = null)
{
    try { await analyze(); }
    catch (WorkerFailure failure) when (failure.Code == code && failure.DetectedFormat == format)
    {
        Console.WriteLine("PASS " + code);
        return;
    }
    throw new Exception("Expected " + code);
}

static void Check(bool condition, string name)
{
    if (!condition)
        throw new Exception("Failed " + name);
    Console.WriteLine("PASS " + name);
}

static string Hash(string path)
{
    using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
    return Convert.ToHexString(SHA256.HashData(file));
}

internal static class Native
{
    [DllImport("kernel32.dll")]
    internal static extern IntPtr VirtualAlloc(IntPtr address, nuint bytes, uint type, uint protect);
}
