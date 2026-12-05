using ACadSharp.Blocks;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using DwgHealthAnalyzer.Core;

namespace DwgHealthAnalyzer.Reader;

public sealed class AcadDrawingReader : IDrawingReader
{
    public const string Version = "3.8.67";

    public DrawingSnapshot Read(string path)
    {
        path = GetLocalPath(path);
        // Keep the original handle open with write and delete sharing disabled.
        using var source = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        long size = source.Length;
        Span<byte> header = stackalloc byte[6];
        if (size < header.Length)
            throw new DrawingReadException("short_header");
        source.ReadExactly(header);
        string format = DwgFormats.ReadCode(header) ?? throw new DrawingReadException("unknown_format");
        if (DwgFormats.IsLegacy(format))
            throw new DrawingReadException("legacy_format", format);
        if (!DwgFormats.IsSupported(format))
            throw new DrawingReadException("unsupported_format", format);

        source.Position = 0;
        int warnings = 0;
        int errors = 0;
        using var reader = new DwgReader(source, (_, notification) =>
        {
            switch (notification.NotificationType.ToString())
            {
                case "Warning": warnings++; break;
                case "Error": errors++; break;
            }
        });
        reader.Configuration.KeepUnknownEntities = true;
        ACadSharp.CadDocument document;
        try { document = reader.Read(); }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            throw new DrawingReadException("reader_failed", format, error);
        }
        var paper = document.Layouts.Where(layout => layout.IsPaperSpace).ToArray();
        var paperBlocks = paper.Select(layout => layout.AssociatedBlock).ToHashSet();
        var records = document.BlockRecords.Append(document.ModelSpace)
            .Concat(paperBlocks.OfType<BlockRecord>()).Distinct().ToArray();
        var definitions = records.Where(block => block != document.ModelSpace && !paperBlocks.Contains(block)).ToArray();
        var references = definitions.Where(IsExternal).OrderBy(block => block.Handle).ToArray();
        var drawing = new DrawingFacts(Path.GetFileName(path), format, size,
            document.ModelSpace.Entities.Count(),
            paperBlocks.Sum(block => block?.Entities.Count() ?? 0),
            definitions.Sum(block => block.Entities.Count()), paper.Length,
            references.Length,
            warnings, errors);
        var blocks = records.Select(block => new BlockFact(block.Handle, block.Name,
            block == document.ModelSpace ? "model" : paperBlocks.Contains(block) ? "paper" : "definition",
            block.IsAnonymous, block.IsDynamic, IsExternal(block), block.Entities.Select(Normalize).ToArray())).ToArray();
        var layouts = paper.Select(layout => new LayoutFact(layout.Name, layout.AssociatedBlock?.Handle,
            layout.AssociatedBlock?.Entities.OfType<Viewport>().Count())).ToArray();
        var tables = new TableFacts(document.AppIds.Count(), document.Layers.Count(), document.LineTypes.Count(),
            document.TextStyles.Count(), document.DimensionStyles.Count(), document.Scales.Count(), document.Classes.Count);
        var xrefs = references.Take(100).Select(block =>
        {
            string kind = block.BlockEntity.Flags.HasFlag(BlockTypeFlags.XRefOverlay) ? "overlay" : "attach";
            string? saved = block.BlockEntity.XRefPath;
            var (pathKind, status) = XrefPaths.Inspect(path, saved);
            return new XrefFact(block.Handle.ToString("X"), block.Name, kind,
                saved?.Length > 1024 ? null : saved, pathKind, status);
        }).ToArray();
        return new DrawingSnapshot(drawing, blocks, layouts, tables, xrefs);
    }

    private static bool IsExternal(BlockRecord block) => (block.BlockEntity.Flags &
        (BlockTypeFlags.XRef | BlockTypeFlags.XRefOverlay)) != 0;

    private static EntityFact Normalize(Entity entity)
    {
        var insert = entity as Insert;
        var hatch = entity as Hatch;
        return new EntityFact(entity.Handle, entity.ObjectName, entity.Layer?.Name,
            (entity as IPolyline)?.Vertices.Count(),
            hatch == null ? null : new HatchFact(hatch.Paths.Count(),
                hatch.Paths.Sum(boundary => (long)boundary.Edges.Count()), hatch.Pattern?.Name,
                double.IsFinite(hatch.PatternScale) ? hatch.PatternScale : null),
            insert != null, insert?.Block?.Handle,
            insert == null ? 1 : (long)insert.RowCount * insert.ColumnCount,
            entity is Line line && (!double.IsFinite(line.StartPoint.X) || !double.IsFinite(line.StartPoint.Y) ||
                !double.IsFinite(line.StartPoint.Z) || !double.IsFinite(line.EndPoint.X) ||
                !double.IsFinite(line.EndPoint.Y) || !double.IsFinite(line.EndPoint.Z)),
            entity is ProxyEntity, entity is UnknownEntity);
    }

    private static string GetLocalPath(string path)
    {
        path = Path.GetFullPath(path);
        string? root = Path.GetPathRoot(path);
        if (root is not { Length: 3 } || root[1] != ':' ||
            new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))
            throw new DrawingReadException("non_local_source");

        string current = root;
        foreach (string part in path[root.Length..].Split(Path.DirectorySeparatorChar,
                     StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new DrawingReadException("reparse_source");
        }
        return path;
    }
}
