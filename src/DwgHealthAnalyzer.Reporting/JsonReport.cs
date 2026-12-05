using System.Text.Json;
using DwgHealthAnalyzer.Core;

namespace DwgHealthAnalyzer.Reporting;

public static class JsonReport
{
    public static Task WriteAsync(Stream destination, AnalysisResult result, CancellationToken cancellationToken = default)
        => JsonSerializer.SerializeAsync(destination, result, AnalysisProtocol.Json, cancellationToken);
}
