namespace DwgHealthAnalyzer.Core;

internal sealed record GraphResult(string Status, int? Depth = null, long? ModelEstimate = null,
    long? PaperEstimate = null, bool Saturated = false, ulong? ExampleHandle = null);

internal static class BlockGraph
{
    private sealed record Node(long OwnEntities, Dictionary<ulong, long> Edges);
    private sealed record Frame(ulong Handle, IEnumerator<KeyValuePair<ulong, long>> Children);
    private readonly record struct Summary(int Depth, long Size);

    public static GraphResult Measure(BlockFact[] blocks, RuleProfile profile)
    {
        if (blocks.Length > profile.GraphNodes)
            return new("graph_node_limit");

        var nodes = new Dictionary<ulong, Node>(blocks.Length);
        int edgeCount = 0;
        bool incomplete = false;
        long ceiling = profile.ExpansionLimit + 1;
        foreach (var block in blocks)
        {
            var edges = new Dictionary<ulong, long>();
            long own = 0;
            if (!block.External)
                foreach (var entity in block.Entities)
                {
                    if (!entity.IsInsert)
                    {
                        own++;
                        continue;
                    }
                    if (entity.Target is not { } target || entity.Multiplicity <= 0)
                    {
                        incomplete = true;
                        continue;
                    }
                    if (!edges.TryGetValue(target, out long multiplicity) && ++edgeCount > profile.GraphEdges)
                        return new("graph_edge_limit");
                    edges[target] = Add(multiplicity, entity.Multiplicity, ceiling);
                }

            if (!nodes.TryAdd(block.Handle, new(own, edges)))
                return new("graph_duplicate_handle");
        }

        var done = new Dictionary<ulong, Summary>();
        var visiting = new HashSet<ulong>();
        var stack = new Stack<Frame>();
        foreach (ulong root in nodes.Keys)
        {
            if (done.ContainsKey(root))
                continue;
            Push(root);
            while (stack.TryPeek(out var frame))
            {
                if (frame.Children.MoveNext())
                {
                    ulong child = frame.Children.Current.Key;
                    if (!nodes.ContainsKey(child))
                    {
                        incomplete = true;
                        continue;
                    }
                    if (visiting.Contains(child))
                        return new("graph_cycle", ExampleHandle: child);
                    if (!done.ContainsKey(child))
                    {
                        if (stack.Count > profile.GraphDepthLimit)
                            return new("graph_depth_limit");
                        Push(child);
                    }
                    continue;
                }

                stack.Pop();
                frame.Children.Dispose();
                visiting.Remove(frame.Handle);
                var node = nodes[frame.Handle];
                int depth = 0;
                long size = Math.Min(ceiling, node.OwnEntities);
                foreach (var edge in node.Edges)
                {
                    if (!done.TryGetValue(edge.Key, out var child))
                        continue;
                    depth = Math.Max(depth, child.Depth + 1);
                    size = Add(size, Multiply(child.Size, edge.Value, ceiling), ceiling);
                }
                if (depth > profile.GraphDepthLimit)
                    return new("graph_depth_limit");
                done.Add(frame.Handle, new(depth, size));
            }
        }

        long model = 0;
        long paper = 0;
        foreach (var block in blocks)
        {
            if (block.Space == "model")
                model = Add(model, done[block.Handle].Size, ceiling);
            else if (block.Space == "paper")
                paper = Add(paper, done[block.Handle].Size, ceiling);
        }

        // Depth counts edges between definitions, excluding the occurrence in model/paper space.
        var deepest = blocks.Where(block => block.Space == "definition")
            .MaxBy(block => (done[block.Handle].Depth, ulong.MaxValue - block.Handle));
        int maxDepth = deepest == null ? 0 : done[deepest.Handle].Depth;
        return new(incomplete ? "graph_unresolved_target" : "graph_observed", maxDepth,
            Math.Min(model, profile.ExpansionLimit), Math.Min(paper, profile.ExpansionLimit),
            model == ceiling || paper == ceiling, deepest?.Handle);

        void Push(ulong handle)
        {
            visiting.Add(handle);
            stack.Push(new Frame(handle, nodes[handle].Edges.GetEnumerator()));
        }
    }

    private static long Add(long a, long b, long cap) => b >= cap - a ? cap : a + b;
    private static long Multiply(long a, long b, long cap) => a != 0 && b > cap / a ? cap : a * b;
}
