namespace DwgHealthAnalyzer.Core;

public static class RuleEngine
{
    public const string Version = "1.0.0";

    public static RuleReport Evaluate(DrawingSnapshot snapshot, RuleProfile profile)
    {
        profile.Validate();
        var drawing = snapshot.Drawing;
        var tables = snapshot.Tables;
        var findings = new List<Finding>();
        var coverage = new List<RuleCoverage>();
        var blocks = snapshot.Blocks;
        var definitions = blocks.Where(block => block.Space == "definition").ToArray();
        var entities = blocks.SelectMany(block => block.Entities.Select(entity => (Block: block, Entity: entity)));
        var inserts = entities.Where(item => item.Entity.IsInsert);
        var polyline = entities.Where(item => item.Entity.Vertices.HasValue);
        var hatches = entities.Where(item => item.Entity.Hatch != null);

        Add("INT-001", drawing.ReaderErrors > 0 ? "warning" : "info", "stability",
            [Count("documentRead", 1), Count("readerWarnings", drawing.ReaderWarnings), Count("readerErrors", drawing.ReaderErrors)],
            "structural_integrity_unverified", confidence: "suspected");
        // Missing links in ACadSharp cannot distinguish absent source links from parse omissions.
        var blockHandles = blocks.Select(block => block.Handle).ToHashSet();
        var unknownTargets = Examples(inserts.Where(item =>
            item.Entity.Target is not { } target || !blockHandles.Contains(target)));
        Add("INT-002", "not_checked", "stability", [Count("insertsWithoutObservedTarget", unknownTargets.Count)],
            "original_links_unavailable", unknownTargets.Items, unknownTargets.Count);
        var lines = Examples(entities.Where(item => item.Entity.NonFiniteLine));
        Add("INT-003", lines.Count > 0 ? "warning" : "info", "stability",
            [Count("nonFiniteObservedLineEndpoints", lines.Count)], "original_coordinates_unverified",
            lines.Items, lines.Count);

        Threshold("BLOAT-001", "regApps", tables.RegApps, profile.RegApps, "references_incomplete");
        Add("BLOAT-002", "info", "performance",
            [Count("blockDefinitions", definitions.Length), Count("layers", tables.Layers),
             Count("lineTypes", tables.LineTypes), Count("textStyles", tables.TextStyles),
             Count("dimensionStyles", tables.DimensionStyles)], "purge_eligibility_unverified");

        var vertexMetrics = new List<Metric>();
        foreach (var space in polyline.GroupBy(item => item.Block.Space).OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            int[] vertices = space.Select(item => item.Entity.Vertices!.Value).Order().ToArray();
            string suffix = "." + space.Key;
            vertexMetrics.Add(new("polylines" + suffix, vertices.Length, "objects"));
            vertexMetrics.Add(new("maxVertices" + suffix, vertices[^1], "vertices", profile.PolylineVertices));
            vertexMetrics.Add(new("p95Vertices" + suffix,
                vertices[(int)((vertices.LongLength * 95 + 99) / 100) - 1], "vertices"));
        }
        var dense = Examples(polyline.Where(item => item.Entity.Vertices > profile.PolylineVertices),
            entity => entity.Vertices);
        Add("GEO-002", dense.Count > 0 ? "warning" : vertexMetrics.Count == 0 ? "not_applicable" : "passed",
            "performance", vertexMetrics.ToArray(), drawing.ReaderErrors > 0 ? "reader_errors" : null,
            dense.Items, dense.Count);

        var hatchGroups = hatches.GroupBy(item => item.Block.Space).OrderBy(group => group.Key, StringComparer.Ordinal)
            .SelectMany(group => new Metric[]
            {
                Count("hatches." + group.Key, group.LongCount()),
                Count("hatchLoops." + group.Key, group.Sum(item => (long)item.Entity.Hatch!.Loops)),
                Count("hatchEdgeRecords." + group.Key, group.Sum(item => item.Entity.Hatch!.EdgeRecords))
            }).ToArray();
        var hatchExamples = Examples(hatches, entity => entity.Hatch!.EdgeRecords,
            entity => entity.Hatch!.Loops, entity => entity.Hatch!.Pattern, entity => entity.Hatch!.Scale);
        Add("GEO-003", hatchExamples.Count > 0 ? "info" : "not_applicable", "performance", hatchGroups,
            drawing.ReaderErrors > 0 ? "reader_errors" : null, hatchExamples.Items, hatchExamples.Count,
            limitations: ["edge_records_not_rendered_segments"]);

        var inventory = new Dictionary<(string Space, string Dimension, string Name), long>();
        foreach (var item in entities)
        {
            Increase((item.Block.Space, "type", item.Entity.Type));
            if (item.Entity.Layer is { } layer)
                Increase((item.Block.Space, "layer", layer));
        }
        var groups = inventory.GroupBy(item => (item.Key.Space, item.Key.Dimension))
            .OrderBy(group => group.Key.Space, StringComparer.Ordinal).ThenBy(group => group.Key.Dimension, StringComparer.Ordinal)
            .SelectMany(group => group.OrderByDescending(item => item.Value)
                .ThenBy(item => item.Key.Name, StringComparer.Ordinal).Take(profile.Examples)
                .Select(item => new MetricGroup(item.Key.Space, item.Key.Dimension, item.Key.Name, item.Value))).ToArray();
        Add("GEO-004", "info", "performance",
            [Count("modelEntities", drawing.ModelEntities), Count("paperEntities", drawing.PaperEntities),
             Count("definitionEntities", drawing.DefinitionEntities)], ReaderErrors(),
            groups: groups, groupCount: inventory.Count, limitations: ["reader_model_only"]);

        var graph = BlockGraph.Measure(blocks, profile);
        var graphMetrics = new List<Metric>();
        if (graph.Depth is { } depth)
        {
            graphMetrics.Add(new("definitionDepth", depth, "edges", profile.BlockDepth));
            graphMetrics.Add(new("modelExpansionEstimate", graph.ModelEstimate!.Value, "entities", profile.ExpansionLimit));
            graphMetrics.Add(new("paperExpansionEstimate", graph.PaperEstimate!.Value, "entities", profile.ExpansionLimit));
        }
        var graphLimitations = new List<string> { "estimate_excludes_xref_contents_attributes_and_rendering" };
        if (graph.Saturated)
            graphLimitations.Add("expansion_saturated");
        if (graph.Status == "graph_cycle")
            graphLimitations.Add("cycle_observed_in_reader_model");
        string? graphGap = graph.Status == "graph_observed" ? ReaderErrors() : graph.Status;
        var graphBlock = blocks.FirstOrDefault(block => block.Handle == graph.ExampleHandle);
        ObjectExample[] graphExamples = graphBlock == null ? [] :
            [new(Handle(graphBlock.Handle), "BLOCK_RECORD", null, graphBlock.Space, graphBlock.Name, graph.Depth)];
        Add("BLK-001", graph.Status == "graph_cycle" || graph.Depth > profile.BlockDepth || graph.Saturated
                ? "warning" : graphGap == null ? "passed" : "not_checked",
            "both", graphMetrics.ToArray(), graphGap, graphExamples, graphExamples.Length,
            confidence: graph.Status == "graph_cycle" ? "suspected" : "confirmed",
            limitations: graphLimitations.ToArray());

        var largest = definitions.OrderByDescending(block => block.Entities.Length)
            .ThenBy(block => block.Handle).Take(profile.Examples)
            .Select(block => new ObjectExample(Handle(block.Handle), "BLOCK_RECORD", null, block.Space,
                block.Name, block.Entities.Length)).ToArray();
        Add("BLK-002", "info", "performance",
            [Count("modelInserts", inserts.LongCount(item => item.Block.Space == "model")),
             Count("paperInserts", inserts.LongCount(item => item.Block.Space == "paper")),
             Count("nestedInserts", inserts.LongCount(item => item.Block.Space == "definition")),
             Count("anonymousDefinitions", definitions.Count(block => block.Anonymous)),
             Count("dynamicDefinitions", definitions.Count(block => block.Dynamic))],
            ReaderErrors(), largest, definitions.Length);

        bool unverifiedXref = snapshot.Xrefs.Any(xref => xref.LocalStatus is not ("found" or "missing_at_candidate"));
        Add("REF-001", drawing.XrefRecords > 0 ? "info" : "not_applicable", "both",
            [Count("xrefRecords", drawing.XrefRecords),
             Count("testedCandidates", snapshot.Xrefs.Count(xref => xref.LocalStatus is "found" or "missing_at_candidate")),
             Count("missingAtCandidate", snapshot.Xrefs.Count(xref => xref.LocalStatus == "missing_at_candidate"))],
             ReaderErrors() ?? (unverifiedXref || drawing.XrefRecords > snapshot.Xrefs.Length ? "xref_checks_incomplete" : null),
             limitations: ["autocad_resolution_unknown"]);

        Threshold("ANN-001", "annotationScales", tables.AnnotationScales, profile.AnnotationScales, "scale_usage_unverified");
        var layouts = snapshot.Layouts.OrderBy(layout => layout.Name, StringComparer.Ordinal).ToArray();
        Add("LAYOUT-001", layouts.Length > 0 ? "info" : "not_applicable", "performance",
            [Count("paperLayouts", layouts.Length), Count("observedViewports", layouts.Sum(layout => (long)(layout.Viewports ?? 0)))],
            layouts.Any(layout => layout.BlockHandle == null) ? "layout_block_missing" : ReaderErrors(),
            layouts.Take(profile.Examples).Select(layout => new ObjectExample(
                layout.BlockHandle is { } handle ? Handle(handle) : "", "LAYOUT", null, "paper",
                layout.Name, layout.Viewports)).ToArray(), layouts.Length);

        var proxies = Examples(entities.Where(item => item.Entity.Proxy || item.Entity.Unknown));
        Add("COMP-001", proxies.Count > 0 ? "info" : "not_checked", "compatibility",
            [Count("typedProxyEntities", entities.LongCount(item => item.Entity.Proxy)),
             Count("unknownGraphicEntities", entities.LongCount(item => item.Entity.Unknown)),
             Count("dxfClassRecords", tables.DxfClassRecords)],
             "custom_class_inventory_incomplete", proxies.Items, proxies.Count);

        return new(coverage.ToArray(), findings.OrderBy(finding => Severity(finding.Status))
            .ThenBy(finding => finding.RuleId, StringComparer.Ordinal).ToArray());

        void Increase((string Space, string Dimension, string Name) key)
            => inventory[key] = inventory.GetValueOrDefault(key) + 1;

        string? ReaderErrors() => drawing.ReaderErrors > 0 ? "reader_errors" : null;

        void Threshold(string id, string name, int observed, int threshold, string gap)
            => Add(id, observed > threshold ? "warning" : "info", "performance",
                [new(name, observed, "records", threshold)], gap);

        void Add(string id, string status, string impact, Metric[] metrics, string? gap = null,
            ObjectExample[]? objects = null, long objectCount = 0, string confidence = "confirmed",
            MetricGroup[]? groups = null, int groupCount = 0, string[]? limitations = null)
        {
            // Positive observations can survive partial reading; absences and passes cannot.
            if (gap != null && status is "passed" or "not_applicable")
                status = "not_checked";
            coverage.Add(new(id, gap == null ? status : "not_checked", gap ?? "observed_scope"));
            findings.Add(new(id, 1, status, status == "not_checked" ? "unknown" : confidence, impact,
                status is "warning" or "info" ? "REC-" + id : null,
                metrics, objects ?? [], objectCount, groups ?? [], groupCount,
                gap == null ? limitations ?? [] : [gap, .. limitations ?? []]));
        }

        (ObjectExample[] Items, long Count) Examples(IEnumerable<(BlockFact Block, EntityFact Entity)> source,
            Func<EntityFact, long?>? count = null, Func<EntityFact, long?>? secondary = null,
            Func<EntityFact, string?>? label = null, Func<EntityFact, double?>? scale = null)
        {
            // Retain a deterministic bounded sample while counting the whole sequence.
            var sample = new PriorityQueue<ObjectExample, ulong>(Comparer<ulong>.Create((a, b) => b.CompareTo(a)));
            long total = 0;
            foreach (var (block, entity) in source)
            {
                total++;
                if (sample.Count == profile.Examples && sample.TryPeek(out _, out ulong largestHandle) &&
                    entity.Handle >= largestHandle)
                    continue;
                var example = new ObjectExample(Handle(entity.Handle), entity.Type, entity.Layer, block.Space,
                    block.Name, count?.Invoke(entity), secondary?.Invoke(entity), label?.Invoke(entity), scale?.Invoke(entity));
                sample.Enqueue(example, entity.Handle);
                if (sample.Count > profile.Examples)
                    sample.Dequeue();
            }
            return (sample.UnorderedItems.OrderBy(item => item.Priority).Select(item => item.Element).ToArray(), total);
        }
    }

    private static Metric Count(string name, long value) => new(name, value, "count");
    private static string Handle(ulong value) => value.ToString("X");
    private static int Severity(string status) => status switch
    {
        "critical" => 0, "warning" => 1, "info" => 2, "passed" => 3, "not_checked" => 4, _ => 5
    };
}
