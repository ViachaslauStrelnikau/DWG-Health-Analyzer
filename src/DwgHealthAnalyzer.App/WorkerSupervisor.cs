using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using DwgHealthAnalyzer.Core;

namespace DwgHealthAnalyzer.App;

public sealed record WorkerLimits(TimeSpan Timeout, ulong MemoryBytes, int OutputBytes)
{
    public static WorkerLimits Default { get; } = new(TimeSpan.FromSeconds(180), 2UL << 30, 10 << 20);
}

public sealed class WorkerFailure(string code, Exception? inner = null, string? detectedFormat = null) : Exception(code, inner)
{
    public string Code { get; } = code;
    public string? DetectedFormat { get; } = detectedFormat;
}

public sealed class WorkerSupervisor(string executable, WorkerLimits limits)
{
    public async Task<AnalysisResult> AnalyzeAsync(string path, IProgress<string>? progress = null,
        CancellationToken cancellationToken = default, string profile = "unknown")
    {
        using var deadline = new CancellationTokenSource(limits.Timeout);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, cancellationToken);
        var token = stop.Token;
        var runId = Guid.NewGuid();
        var start = new ProcessStartInfo(Path.GetFullPath(executable))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add("--analyze");
        start.ArgumentList.Add(runId.ToString("D"));
        start.ArgumentList.Add(Path.GetFullPath(path));
        if (profile != "unknown")
            start.ArgumentList.Add(profile);

        try
        {
            token.ThrowIfCancellationRequested();
            using var job = WorkerJob.Create(limits.MemoryBytes);
            using var worker = Process.Start(start) ?? throw new WorkerFailure("worker_start");
            bool assigned = false;
            Task? stdout = null;
            Task? stderr = null;
            try
            {
                WorkerJob.Assign(job, worker.SafeHandle);
                assigned = true;
                // Closing the job also unblocks a pending read from an anonymous pipe.
                using var abort = token.Register(job.Dispose);
                var events = ReadEventsAsync(worker.StandardOutput.BaseStream, runId, progress, token);
                stdout = events;
                stderr = DrainErrorAsync(worker.StandardError.BaseStream, token);
                await worker.StandardInput.WriteLineAsync(AnalysisProtocol.StartSignal.AsMemory(), token)
                    .ConfigureAwait(false);
                worker.StandardInput.Close();

                // Surface malformed or oversized output even if the worker has not exited.
                WorkerEvent? terminal = await events.ConfigureAwait(false);
                await stderr.ConfigureAwait(false);
                await worker.WaitForExitAsync(token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (terminal is { Type: "error", Code: { } code } && worker.ExitCode == 1)
                    throw new WorkerFailure(code, detectedFormat: terminal.DetectedFormat);
                if (terminal is { Type: "result", Result: { } result } && worker.ExitCode == 0)
                    return result;
                throw new WorkerFailure(worker.ExitCode == 0 ? "worker_protocol" : "worker_exit");
            }
            finally
            {
                stop.Cancel();
                job.Dispose();
                if (!assigned && !worker.HasExited)
                {
                    try { worker.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) when (worker.HasExited) { }
                }
                await worker.WaitForExitAsync().ConfigureAwait(false);
                await ObserveAsync(stdout).ConfigureAwait(false);
                await ObserveAsync(stderr).ConfigureAwait(false);
            }
        }
        catch (Exception error) when (error is OperationCanceledException or IOException &&
            cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("Analysis cancelled.", error, cancellationToken);
        }
        catch (Exception error) when (error is OperationCanceledException or IOException && deadline.IsCancellationRequested)
        {
            throw new WorkerFailure("timeout");
        }
        catch (Win32Exception error)
        {
            throw new WorkerFailure("worker_isolation", error);
        }
        catch (JsonException error)
        {
            throw new WorkerFailure("worker_protocol", error);
        }
        catch (IOException error)
        {
            throw new WorkerFailure("worker_io", error);
        }
    }

    private async Task<WorkerEvent?> ReadEventsAsync(Stream stream, Guid runId, IProgress<string>? progress,
        CancellationToken token)
    {
        using var line = new MemoryStream();
        var buffer = new byte[8192];
        long received = 0;
        WorkerEvent? terminal = null;
        while (true)
        {
            int read = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
            if (read == 0)
                break;
            received += read;
            if (received > limits.OutputBytes)
                throw new WorkerFailure("output_limit");

            int offset = 0;
            while (offset < read)
            {
                int newline = Array.IndexOf(buffer, (byte)'\n', offset, read - offset);
                int end = newline < 0 ? read : newline;
                line.Write(buffer, offset, end - offset);
                offset = end + 1;
                if (newline < 0)
                    continue;

                var message = JsonSerializer.Deserialize<WorkerEvent>(
                    line.GetBuffer().AsSpan(0, (int)line.Length), AnalysisProtocol.Json);
                line.SetLength(0);
                if (message is null || terminal != null ||
                    message.ProtocolVersion != AnalysisProtocol.Version || message.RunId != runId)
                    throw new WorkerFailure("worker_protocol");

                switch (message)
                {
                    case { Type: "progress", Code: "reading", Result: null, DetectedFormat: null }:
                        progress?.Report("reading");
                        break;
                    case { Type: "error", Code: not null and not "", Result: null } when ValidErrorFormat(message):
                        terminal = message;
                        break;
                    case { Type: "result", Code: null, DetectedFormat: null, Result: { } result } when IsValid(result):
                        terminal = message;
                        break;
                    default:
                        throw new WorkerFailure("worker_protocol");
                }
            }
        }
        if (line.Length != 0)
            throw new WorkerFailure("worker_protocol");
        return terminal;
    }

    private static bool IsValid(AnalysisResult result) =>
        result.SchemaVersion == AnalysisProtocol.SchemaVersion &&
        result.AnalysisStatus == "partial" && result.DurationMs >= 0 &&
        result.StartedUtc.Offset == TimeSpan.Zero && result.StartedUtc != default &&
        !string.IsNullOrWhiteSpace(result.AnalyzerVersion) && !string.IsNullOrWhiteSpace(result.ReaderVersion) &&
        result.Drawing is { SizeBytes: >= 6, ModelEntities: >= 0, PaperEntities: >= 0,
            DefinitionEntities: >= 0, Layouts: >= 0, XrefRecords: >= 0, ReaderWarnings: >= 0, ReaderErrors: >= 0 } facts &&
        DwgFormats.IsSupported(facts.Format) && facts.FormatName == DwgFormats.DisplayName(facts.Format) &&
        !string.IsNullOrWhiteSpace(facts.Name) &&
        result.RulesetVersion == RuleEngine.Version &&
        RecommendationCatalog.IsValid(result.Recommendations) &&
        result.Profile.Id is "unknown" or "2d" or "3d" &&
        result.Profile == RuleProfile.Named(result.Profile.Id) &&
        result.Xrefs.Length <= Math.Min(100, facts.XrefRecords) &&
        result.Xrefs.All(xref => xref is { Kind: "attach" or "overlay" }) &&
        result.Coverage.Length == AnalysisProtocol.RuleIds.Count &&
        result.Coverage.Zip(AnalysisProtocol.RuleIds).All(pair => pair.First is
            { Reason.Length: > 0 } entry && ValidStatus(entry.Status) && entry.RuleId == pair.Second) &&
        result.Findings.Length == AnalysisProtocol.RuleIds.Count &&
        result.Findings.All(finding => finding is { RuleVersion: 1 } && ValidStatus(finding.Status) &&
            finding.RecommendationId == "REC-" + finding.RuleId &&
            finding.Confidence is "confirmed" or "suspected" or "unknown" &&
            finding.Objects.Length <= Math.Min(result.Profile.Examples, finding.ObjectCount) &&
            finding.Groups.Length <= Math.Min(result.Profile.Examples * 6, finding.GroupCount)) &&
        result.Findings.Select(finding => finding.RuleId).ToHashSet(StringComparer.Ordinal)
            .SetEquals(AnalysisProtocol.RuleIds);

    private static bool ValidErrorFormat(WorkerEvent message) => message.Code switch
    {
        "legacy_format" => DwgFormats.IsLegacy(message.DetectedFormat),
        "unsupported_format" => DwgFormats.IsVersionCode(message.DetectedFormat) &&
            !DwgFormats.IsSupported(message.DetectedFormat) && !DwgFormats.IsLegacy(message.DetectedFormat),
        "reader_failed" => message.DetectedFormat == null || DwgFormats.IsSupported(message.DetectedFormat),
        _ => message.DetectedFormat == null
    };

    private static bool ValidStatus(string status) =>
        status is "warning" or "info" or "passed" or "not_checked" or "not_applicable" or "critical";

    private static async Task DrainErrorAsync(Stream stream, CancellationToken token)
    {
        // Drain the pipe without keeping an unbounded log or exposing paths from diagnostics.
        var buffer = new byte[4096];
        while (await stream.ReadAsync(buffer, token).ConfigureAwait(false) != 0) { }
    }

    private static async Task ObserveAsync(Task? task)
    {
        if (task is null)
            return;
        try { await task.ConfigureAwait(false); }
        catch (Exception) when (task.IsFaulted || task.IsCanceled) { }
    }
}
