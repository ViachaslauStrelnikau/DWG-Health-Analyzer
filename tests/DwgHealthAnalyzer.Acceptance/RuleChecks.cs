using System.IO;
using DwgHealthAnalyzer.Core;
using DwgHealthAnalyzer.Reader;
using DwgHealthAnalyzer.Reporting;
using System.Text.Json;

internal static class RuleChecks
{
    internal static async Task Run(string directory, AnalysisResult report)
    {
        EmptyAndPartial();
        Inventory();
        Graph();
        Xrefs(directory);
        await Export(report);
        Recommendations(report);
    }

    private static void EmptyAndPartial()
    {
        var empty = Snapshot();
        var profile = new RuleProfile("2d", RegApps: 2, PolylineVertices: 3, AnnotationScales: 2);
        var baseline = RuleEngine.Evaluate(empty, profile);
        Require(baseline.Findings.Length == 14 && baseline.Coverage.Length == 14, "all P0 rule IDs");
        Require(Find(baseline, "INT-001").Status == "info" &&
            Value(baseline, "INT-001", "documentRead") == 1, "readable document observation");
        Require(Status(baseline, "INT-002") == "not_checked", "original links unavailable");
        Require(Status(baseline, "GEO-002") == "not_applicable" &&
            Status(baseline, "GEO-003") == "not_applicable" && Status(baseline, "REF-001") == "not_applicable" &&
            Status(baseline, "LAYOUT-001") == "not_applicable", "empty and inapplicable observations");
        Require(Find(baseline, "COMP-001").Status == "not_checked", "no proxy does not prove completeness");

        var edge = empty with
        {
            Tables = empty.Tables with { RegApps = 2, AnnotationScales = 2 },
            Blocks = [Block(1, "model", new EntityFact(15, "LWPOLYLINE", "A", Vertices: 3))]
        };
        var atThreshold = RuleEngine.Evaluate(edge, profile);
        Require(Find(atThreshold, "BLOAT-001").Status == "info" &&
            Find(atThreshold, "ANN-001").Status == "info" && Status(atThreshold, "GEO-002") == "passed",
            "strict thresholds at equality");

        var incomplete = RuleEngine.Evaluate(edge with { Drawing = edge.Drawing with { ReaderErrors = 1 } }, profile);
        Require(Status(incomplete, "GEO-002") == "not_checked" && Find(incomplete, "INT-001").Status == "warning" &&
            incomplete.Findings.All(finding => finding.Status != "critical"),
            "reader errors invalidate negative checks without declaring corruption");
        Require(Status(baseline, "INT-003") == "not_checked" &&
            Status(baseline, "BLOAT-002") == "not_checked", "coordinates and purge completeness");

        try
        {
            RuleEngine.Evaluate(empty, profile with { Examples = 101 });
            throw new Exception("Invalid profile was accepted");
        }
        catch (ArgumentOutOfRangeException) { }
        Console.WriteLine("PASS invalid profile rejected");
    }

    private static void Inventory()
    {
        var model = Block(1, "model",
            new(11, "LWPOLYLINE", "A", Vertices: 4),
            new(12, "LWPOLYLINE", "A", Vertices: 1),
            new(13, "LINE", "B", NonFiniteLine: true),
            new(14, "HATCH", "B", Hatch: new(2, 5, "ANSI31", 1.5)),
            new(15, "CUSTOM", "B", Unknown: true),
            new(16, "ACAD_PROXY_ENTITY", "B", Proxy: true),
            Insert(17, 3));
        var paper = Block(2, "paper", new EntityFact(21, "VIEWPORT", "A"));
        var definition = Block(3, "definition", new EntityFact(31, "LINE", null), Insert(32, 4))
            with { Anonymous = true, Dynamic = true };
        var nested = Block(4, "definition", new EntityFact(41, "LINE", "A"));
        var snapshot = Snapshot(model, paper, definition, nested) with
        {
            Layouts = [new("Лист", 2, 1)],
            Xrefs = [new("A", "External", "overlay", "ref.dwg", "relative", "found")],
            Drawing = new("test.dwg", "AC1032", 16, 7, 1, 3, 1, 1, 0, 0),
            Tables = new(3, 2, 1, 1, 1, 3)
        };
        var report = RuleEngine.Evaluate(snapshot, new("3d", RegApps: 2, PolylineVertices: 3,
            AnnotationScales: 2, Examples: 1));
        foreach (string rule in new[] { "BLOAT-001", "ANN-001", "GEO-002", "INT-003" })
            Require(Find(report, rule).Status == "warning", rule + " positive");
        Require(Value(report, "BLOAT-002", "layers") == 2 && Value(report, "BLOAT-002", "blockDefinitions") == 2,
            "definition inventory without purge candidates");
        Require(Value(report, "GEO-002", "p95Vertices.model") == 4 &&
            Find(report, "GEO-002").Objects.Single().Handle == "B", "vertices and bounded examples");
        var hatch = Find(report, "GEO-003").Objects.Single();
        Require(hatch is { Count: 5, SecondaryCount: 2, Label: "ANSI31", Scale: 1.5 }, "hatch boundaries and pattern");
        var entityFinding = Find(report, "GEO-004");
        Require(entityFinding.Groups.Any(group => group is { Space: "paper", Name: "VIEWPORT", Count: 1 }) &&
            entityFinding.GroupCount > entityFinding.Groups.Length, "per-space type counts and group truncation");
        Require(Value(report, "BLK-002", "nestedInserts") == 1 &&
            Find(report, "BLK-002").Objects.Single().Count == 2 &&
            Value(report, "BLK-002", "dynamicDefinitions") == 1, "block usage and heavy definitions");
        Require(Value(report, "REF-001", "testedCandidates") == 1 &&
            Status(report, "REF-001") == "info", "observed local XREF candidate");
        Require(Value(report, "LAYOUT-001", "observedViewports") == 1 &&
            Find(report, "LAYOUT-001").Objects.Single().Owner == "Лист", "paper layout to viewport");
        Require(Value(report, "COMP-001", "typedProxyEntities") == 1 &&
            Value(report, "COMP-001", "unknownGraphicEntities") == 1 &&
            Find(report, "COMP-001").ObjectCount == 2, "proxy and unknown entity separation");
        Require(Value(report, "BLK-001", "modelExpansionEstimate") == 8 &&
            Value(report, "BLK-001", "paperExpansionEstimate") == 1, "expansion kept separate by space");

        var unavailable = RuleEngine.Evaluate(snapshot with
        {
            Layouts = [new("Missing", null, null)],
            Xrefs = [snapshot.Xrefs[0] with { LocalStatus = "reparse_point" }]
        }, RuleProfile.Named("unknown"));
        Require(Status(unavailable, "LAYOUT-001") == "not_checked" && Status(unavailable, "REF-001") == "not_checked",
            "unavailable XREF and viewport facts");
    }

    private static void Graph()
    {
        var chain = Snapshot(Block(1, "model", Insert(11, 2)),
            Block(2, "definition", Insert(21, 3)),
            Block(3, "definition", Insert(31, 4)),
            Block(4, "definition", new EntityFact(41, "LINE", "0")));
        var profile = new RuleProfile("unknown", BlockDepth: 2, GraphDepthLimit: 4);
        var atBoundary = RuleEngine.Evaluate(chain, profile);
        Require(Value(atBoundary, "BLK-001", "definitionDepth") == 2 &&
            Find(atBoundary, "BLK-001").Status == "passed", "graph memoization and depth boundary");
        Require(Find(RuleEngine.Evaluate(chain, profile with { BlockDepth = 1 }), "BLK-001").Status == "warning",
            "graph depth above threshold");
        Gap(chain, profile with { GraphEdges = 2 }, "graph_edge_limit");
        Gap(chain, profile with { GraphNodes = 3 }, "graph_node_limit");
        Gap(chain, profile with { BlockDepth = 1, GraphDepthLimit = 2 }, "graph_depth_limit");
        Gap(Snapshot(Block(1, "definition", Insert(11, 2)), Block(2, "definition", Insert(21, 1))),
            profile, "graph_cycle");
        Gap(Snapshot(Block(1, "definition", Insert(11, 99))), profile, "graph_unresolved_target");
        Gap(Snapshot(Block(1, "definition"), Block(1, "definition")), profile, "graph_duplicate_handle");

        var huge = Snapshot(Block(1, "model", Insert(11, 2, long.MaxValue)),
            Block(2, "definition", Insert(21, 3, long.MaxValue)),
            Block(3, "definition", new EntityFact(31, "LINE", "0")));
        var expansion = Find(RuleEngine.Evaluate(huge, profile), "BLK-001");
        Require(expansion.Metrics.Single(metric => metric.Name == "modelExpansionEstimate").Value == profile.ExpansionLimit &&
            expansion.Limitations.Contains("expansion_saturated"), "saturating overflow and array multiplicity");

        static void Gap(DrawingSnapshot drawing, RuleProfile profile, string code)
        {
            var coverage = RuleEngine.Evaluate(drawing, profile).Coverage.Single(rule => rule.RuleId == "BLK-001");
            Require(coverage.Status == "not_checked" && coverage.Reason == code, code);
        }
    }

    private static void Xrefs(string directory)
    {
        string source = Path.Combine(directory, "source.dwg");
        string target = Path.Combine(directory, "target.dwg");
        File.WriteAllBytes(target, []);
        Require(XrefPaths.Inspect(source, "target.dwg") == ("relative", "found"), "relative XREF metadata");
        Require(XrefPaths.Inspect(source, target) == ("absolute", "found"), "absolute XREF metadata");
        Require(XrefPaths.Inspect(source, "missing.dwg").Status == "missing_at_candidate", "missing XREF candidate");
        Require(XrefPaths.Inspect(source, @"..\outside.dwg").Status == "outside_source_directory", "relative XREF boundary");
        Require(XrefPaths.Inspect(source, @"\\example.invalid\share\drawing.dwg").Status == "not_checked" &&
            XrefPaths.Inspect(source, "https://example.invalid/a.dwg").Status == "not_checked", "remote XREFs skipped");
        Require(XrefPaths.Inspect(source, "NUL.dwg").Status == "invalid_path", "DOS devices skipped");
        Require(XrefPaths.Inspect(source, "target.dwg:hidden").Status != "found", "alternate streams skipped");
    }

    private static async Task Export(AnalysisResult result)
    {
        result = result with { Xrefs = [new("A", "External", "attach", @"C:\local\drawing.dwg", "absolute", "found")] };
        using var output = new MemoryStream();
        await JsonReport.WriteAsync(output, result);
        var parsed = JsonSerializer.Deserialize<AnalysisResult>(output.ToArray(), AnalysisProtocol.Json);
        Require(parsed is { SchemaVersion: AnalysisProtocol.SchemaVersion } && parsed.Xrefs.Single().SavedPath == null &&
            parsed.Findings.Length == 14 && parsed.Recommendations.Length == 14,
            "versioned JSON export redacts absolute path");
    }

    private static void Recommendations(AnalysisResult report)
    {
        var catalog = report.Recommendations;
        var byId = catalog.ToDictionary(entry => entry.RecommendationId, StringComparer.Ordinal);
        Require(RecommendationCatalog.IsValid(catalog) && report.Findings.All(finding =>
            byId.TryGetValue(finding.RecommendationId, out var item) && item.RuleId == finding.RuleId),
            "worker resolves every P0 finding to the Russian recommendation catalog");
        Require(catalog.All(entry => entry.SourceCheckedOn == new DateOnly(2026, 12, 5) &&
            entry.VersionScope.Contains("AutoCAD 2027", StringComparison.Ordinal) &&
            entry.Title.Any(character => character is >= 'А' and <= 'я')),
            "localized entries include the verified release and source date");
        var audit = byId["REC-INT-001"];
        Require(audit.Steps.Any(step => step.Contains("_No", StringComparison.Ordinal)) &&
            audit.Commands.Any(command => command is { Command: "_RECOVER", CanChangeDrawing: true }),
            "AUDIT no-fix workflow and conditional RECOVER");

        Reject([catalog[1], .. catalog.Skip(1)], "duplicate rule");
        Reject([.. catalog.Skip(1)], "missing rule");
        Reject([audit with { DataWarning = "Сохраните файл." }, .. catalog.Skip(1)], "missing copy warning");
        Reject([audit with { Commands = [audit.Commands[0] with { Command = "_AUDIT\n_ERASE" }] },
            .. catalog.Skip(1)], "multiline command");
        Reject([audit with { Commands = [audit.Commands[0] with
            { SourceUrl = "https://help.autodesk.com.example.invalid/cloudhelp/2027/manual" }] },
            .. catalog.Skip(1)], "unapproved source");

        static void Reject(Recommendation[] catalog, string scenario)
        {
            using var invalid = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(catalog, AnalysisProtocol.Json));
            try
            {
                RecommendationCatalog.Read(invalid);
            }
            catch (InvalidDataException)
            {
                Console.WriteLine("PASS recommendation catalog rejects " + scenario);
                return;
            }
            throw new InvalidOperationException("Accepted " + scenario);
        }
    }

    private static DrawingSnapshot Snapshot(params BlockFact[] blocks) =>
        new(new("test.dwg", "AC1032", 6, 0, 0, 0, 0, 0, 0, 0), blocks, [],
            new(0, 0, 0, 0, 0, 0), []);

    private static BlockFact Block(ulong id, string space, params EntityFact[] entities) =>
        new(id, "block" + id, space, false, false, false, entities);

    private static EntityFact Insert(ulong id, ulong target, long multiple = 1) =>
        new(id, "INSERT", "0", IsInsert: true, Target: target, Multiplicity: multiple);

    private static Finding Find(RuleReport report, string id) => report.Findings.Single(item => item.RuleId == id);
    private static long Value(RuleReport report, string id, string key) =>
        Find(report, id).Metrics.Single(metric => metric.Name == key).Value;
    private static string Status(RuleReport report, string id) => report.Coverage.Single(rule => rule.RuleId == id).Status;

    private static void Require(bool condition, string name)
    {
        if (!condition)
            throw new InvalidOperationException("Failed " + name);
        Console.WriteLine("PASS " + name);
    }
}
