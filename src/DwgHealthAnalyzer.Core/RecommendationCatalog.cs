using System.Text.Json;

namespace DwgHealthAnalyzer.Core;

public sealed record RecommendationCommand(string Command, string SourceUrl, bool CanChangeDrawing);

public sealed record Recommendation(string RecommendationId, string RuleId, string Title,
    string Evidence, string Impact, string[] Steps, RecommendationCommand[] Commands,
    string VersionScope, string DataWarning, DateOnly SourceCheckedOn, string[] ReferenceUrls);

public static class RecommendationCatalog
{
    private static readonly Lazy<IReadOnlyList<Recommendation>> Embedded = new(() =>
    {
        using var stream = typeof(RecommendationCatalog).Assembly.GetManifestResourceStream("p0-recommendations.ru.json")
            ?? throw new InvalidDataException("Missing recommendation catalog.");
        return Read(stream);
    });

    public static IReadOnlyList<Recommendation> All => Embedded.Value;

    public static IReadOnlyList<Recommendation> Read(Stream source)
    {
        var entries = JsonSerializer.Deserialize<Recommendation[]>(source, AnalysisProtocol.Json);
        if (!IsValid(entries))
            throw new InvalidDataException("Invalid P0 recommendation catalog.");
        var byRule = entries!.ToDictionary(entry => entry.RuleId, StringComparer.Ordinal);
        return Array.AsReadOnly(AnalysisProtocol.RuleIds.Select(id => byRule[id]).ToArray());
    }

    public static bool IsValid(Recommendation[]? entries)
    {
        if (entries == null || entries.Length != AnalysisProtocol.RuleIds.Count || !entries.All(ValidEntry))
            return false;
        return entries.Select(entry => entry.RuleId).ToHashSet(StringComparer.Ordinal)
            .SetEquals(AnalysisProtocol.RuleIds);
    }

    private static bool ValidEntry(Recommendation? entry) =>
        entry is { Steps.Length: > 0, Commands.Length: > 0 } &&
        !string.IsNullOrWhiteSpace(entry.RuleId) && entry.RecommendationId == "REC-" + entry.RuleId &&
        !string.IsNullOrWhiteSpace(entry.Title) && !string.IsNullOrWhiteSpace(entry.Evidence) &&
        !string.IsNullOrWhiteSpace(entry.Impact) && !string.IsNullOrWhiteSpace(entry.VersionScope) &&
        !string.IsNullOrWhiteSpace(entry.DataWarning) && entry.SourceCheckedOn != default &&
        entry.Steps.All(step => !string.IsNullOrWhiteSpace(step)) &&
        entry.Commands.All(command => ValidCommand(command) &&
            entry.Steps.Any(step => step.Contains(command.Command, StringComparison.Ordinal))) &&
        entry.Commands.Select(command => command.Command).Distinct(StringComparer.Ordinal).Count() == entry.Commands.Length &&
        entry.ReferenceUrls.All(Official2027Url) &&
        (!entry.Commands.Any(command => command.CanChangeDrawing) ||
            entry.DataWarning.Contains("копи", StringComparison.OrdinalIgnoreCase));

    private static bool ValidCommand(RecommendationCommand? entry)
    {
        if (entry?.Command is not { Length: >= 2 and <= 40 } command || command[0] != '_')
            return false;
        int offset = command[1] == '-' ? 2 : 1;
        if (command.Length == offset || command[offset..].Any(character => character is < 'A' or > 'Z'))
            return false;
        return Official2027Url(entry.SourceUrl);
    }

    private static bool Official2027Url(string? sourceUrl) =>
        Uri.TryCreate(sourceUrl, UriKind.Absolute, out var url) &&
            url.Scheme == Uri.UriSchemeHttps && url.Host == "help.autodesk.com" && url.IsDefaultPort &&
            url.UserInfo.Length == 0 &&
            (url.AbsolutePath.StartsWith("/cloudhelp/2027/", StringComparison.Ordinal) ||
             url.AbsolutePath.StartsWith("/view/ACD/2027/", StringComparison.Ordinal));
}
