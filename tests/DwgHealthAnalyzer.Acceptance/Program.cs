using System.Diagnostics;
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

    switch (Path.GetFileName(scenario))
    {
        case "oversize":
            Console.Write(new string('x', 8192));
            Console.Out.Flush();
            await Task.Delay(Timeout.Infinite);
            break;
        case "bad-schema":
            Console.WriteLine(JsonSerializer.Serialize(new { protocolVersion = 2, runId = id, type = "progress" }));
            return 0;
        case "memory":
            const uint commitAndReserve = 0x3000;
            const uint readWrite = 4;
            if (Native.VirtualAlloc(IntPtr.Zero, 256 << 20, commitAndReserve, readWrite) == IntPtr.Zero)
            {
                Console.WriteLine(JsonSerializer.Serialize(new WorkerEvent(1, Guid.Parse(id), "error",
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

if (args is not [var workerPath, var drawingPath, var xrefPath])
{
    Console.Error.WriteLine("Usage: acceptance <worker-exe> <AC1032-with-local-xref> <referenced-dwg>");
    return 2;
}

var temp = Directory.CreateTempSubdirectory("dwg-stage1-");
try
{
    var drawing = Path.Combine(temp.FullName, "Эталон с пробелами.dwg");
    File.Copy(drawingPath, drawing);
    string originalHash = Hash(drawingPath);
    string xrefHash = Hash(xrefPath);

    var actual = new WorkerSupervisor(workerPath, WorkerLimits.Default);
    var result = await actual.AnalyzeAsync(drawingPath);
    Check(result.Drawing.XrefRecords > 0, "XREF fixture contains a reference");
    Check(result.Drawing.ModelEntities > 0, "AC1032 model facts");
    Check((await actual.AnalyzeAsync(drawing)).Drawing.Name == Path.GetFileName(drawing),
        "Unicode and spaces");

    await Expect("source_missing", () => actual.AnalyzeAsync(Path.Combine(temp.FullName, "missing.dwg")));
    var truncated = Path.Combine(temp.FullName, "truncated.dwg");
    File.WriteAllText(truncated, "AC1032");
    await Expect("reader_failed", () => actual.AnalyzeAsync(truncated));
    File.WriteAllText(truncated, "AC1027");
    await Expect("unsupported_format", () => actual.AnalyzeAsync(truncated));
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

static async Task Expect(string code, Func<Task<AnalysisResult>> analyze)
{
    try { await analyze(); }
    catch (WorkerFailure failure) when (failure.Code == code)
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
