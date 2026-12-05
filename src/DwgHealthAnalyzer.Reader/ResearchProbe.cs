using System.Text;
using System.Text.Json;
using ACadSharp.IO;
using ACadSharp.Blocks;
using ACadSharp.Entities;

namespace DwgHealthAnalyzer.Reader;

public static class ResearchProbe
{
    public static int Run(string[] args)
    {
        if (args.Length is < 1 or > 2 || (args.Length == 2 && args[1] != "--reference-check"))
        {
            Console.Error.WriteLine("Usage: DwgHealthAnalyzer.Worker <path-to-dwg> [--reference-check]");
            return 2;
        }

        string? format = null;
        int notificationCount = 0;
        var notificationTypes = new Dictionary<string, int>(StringComparer.Ordinal);
        bool referenceCheck = args.Length == 2;
        var notificationSamples = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);

        try
        {
            string path = Path.GetFullPath(args[0]);
            using var source = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (source.Length < 6)
            {
                WriteResult(new { status = "short_header", sizeBytes = source.Length });
                return 1;
            }

            Span<byte> header = stackalloc byte[6];
            source.ReadExactly(header);
            format = Encoding.ASCII.GetString(header);
            if (format is not ("AC1018" or "AC1021" or "AC1024" or "AC1027" or "AC1032"))
            {
                WriteResult(new { status = "outside_probe_formats", format });
                return 1;
            }

            source.Position = 0;
            using var reader = new DwgReader(source, (_, notification) =>
            {
                notificationCount++;
                string type = notification.NotificationType.ToString();
                notificationTypes[type] = notificationTypes.GetValueOrDefault(type) + 1;
                if (referenceCheck)
                {
                    if (!notificationSamples.TryGetValue(type, out var samples))
                    {
                        samples = new HashSet<string>(StringComparer.Ordinal);
                        notificationSamples.Add(type, samples);
                    }

                    if (samples.Count < 8 && notification.Message is { } message)
                        samples.Add(message[..Math.Min(message.Length, 500)]);
                }
            });

            reader.Configuration.KeepUnknownEntities = true;
            var document = reader.Read();
            var blocks = document.BlockRecords.ToArray();
            var layouts = document.Layouts.ToArray();
            var paperBlocks = layouts.Where(layout => layout.IsPaperSpace)
                .Select(layout => layout.AssociatedBlock).ToHashSet();
            var blockHandles = blocks.Select(block => block.Handle).ToHashSet();
            var entities = blocks.SelectMany(block => block.Entities).ToArray();
            var xrefs = blocks.Where(block => (block.BlockEntity.Flags &
                (BlockTypeFlags.XRef | BlockTypeFlags.XRefOverlay)) != 0).ToArray();
            var inserts = entities.OfType<Insert>().ToArray();
            var polylines = entities.OfType<LwPolyline>().ToArray();
            var hatches = entities.OfType<Hatch>().ToArray();

            WriteResult(new
            {
                status = "reader_returned_document",
                format,
                sizeBytes = source.Length,
                documentEntityCount = document.Entities.Count(),
                referenceCheck = referenceCheck ? new
                {
                    notificationSamples,
                    layouts = layouts.Select(layout => new
                    {
                        layout.Name,
                        layout.IsPaperSpace,
                        entities = layout.AssociatedBlock?.Entities.Count(),
                        entityTypes = layout.AssociatedBlock?.Entities.GroupBy(entity => entity.ObjectName)
                            .ToDictionary(group => group.Key, group => group.Count())
                    }).ToArray(),
                    xrefs = xrefs.Select(block => new
                    {
                        path = block.BlockEntity.XRefPath,
                        overlay = block.BlockEntity.Flags.HasFlag(BlockTypeFlags.XRefOverlay)
                    }).ToArray()
                } : null,
                metrics = new
                {
                    modelEntities = document.ModelSpace.Entities.Count(),
                    paperEntities = paperBlocks.Sum(block => block?.Entities.Count() ?? 0),
                    definitionEntities = blocks.Where(block => block != document.ModelSpace &&
                        !paperBlocks.Contains(block)).Sum(block => block.Entities.Count()),
                    entityTypes = entities.GroupBy(entity => entity.ObjectName)
                        .ToDictionary(group => group.Key, group => group.Count()),
                    representedLayers = entities.Select(entity => entity.Layer?.Name)
                        .Where(name => name != null).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
                    blockRecords = blocks.Length,
                    dynamicBlocks = blocks.Count(block => block.IsDynamic),
                    anonymousBlocks = blocks.Count(block => block.IsAnonymous),
                    inserts = inserts.Length,
                    nestedInserts = blocks.Where(block => block != document.ModelSpace && !paperBlocks.Contains(block))
                        .Sum(block => block.Entities.OfType<Insert>().Count()),
                    insertsWithoutObservedTarget = inserts.Count(insert =>
                        insert.Block == null || !blockHandles.Contains(insert.Block.Handle)),
                    xrefs = xrefs.Length,
                    xrefsWithStoredPath = xrefs.Count(block => !string.IsNullOrWhiteSpace(block.BlockEntity.XRefPath)),
                    layers = document.Layers.Count(),
                    regApps = document.AppIds.Count(),
                    lineTypes = document.LineTypes.Count(),
                    textStyles = document.TextStyles.Count(),
                    dimensionStyles = document.DimensionStyles.Count(),
                    scales = document.Scales.Count(),
                    layouts = paperBlocks.Count,
                    paperViewportEntities = paperBlocks.Sum(block => block?.Entities.OfType<Viewport>().Count() ?? 0),
                    lwPolylines = polylines.Length,
                    maxLwPolylineVertices = polylines.Select(polyline => (int?)polyline.Vertices.Count()).Max(),
                    hatches = hatches.Length,
                    hatchPaths = hatches.Sum(hatch => hatch.Paths.Count()),
                    hatchEdgeRecords = hatches.Sum(hatch => hatch.Paths.Sum(boundary => boundary.Edges.Count())),
                    linesWithNonFiniteEndpoints = entities.OfType<Line>().Count(line =>
                        !double.IsFinite(line.StartPoint.X) || !double.IsFinite(line.StartPoint.Y) || !double.IsFinite(line.StartPoint.Z) ||
                        !double.IsFinite(line.EndPoint.X) || !double.IsFinite(line.EndPoint.Y) || !double.IsFinite(line.EndPoint.Z)),
                    proxyEntities = entities.OfType<ProxyEntity>().Count()
                },
                notificationCount,
                notificationTypes
            });
            return 0;
        }
        catch (Exception error)
        {
            WriteResult(new
            {
                status = "probe_failed",
                format,
                errorType = error.GetType().FullName,
                notificationCount,
                notificationTypes
            });
            return 1;
        }

        static void WriteResult(object result)
        {
            Console.WriteLine(JsonSerializer.Serialize(result));
        }
    }
}
