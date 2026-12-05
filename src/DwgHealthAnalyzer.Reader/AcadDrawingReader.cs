using System.Text;
using ACadSharp.Blocks;
using ACadSharp.IO;
using DwgHealthAnalyzer.Core;

namespace DwgHealthAnalyzer.Reader;

public sealed class AcadDrawingReader : IDrawingReader
{
    public const string Version = "3.8.67";

    public DrawingFacts Read(string path)
    {
        path = GetLocalPath(path);
        // Keep the original handle open with write and delete sharing disabled.
        using var source = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        long size = source.Length;
        Span<byte> header = stackalloc byte[6];
        if (size < header.Length)
            throw new DrawingReadException("short_header");
        source.ReadExactly(header);
        if (!header.SequenceEqual("AC1032"u8))
            throw new DrawingReadException("unsupported_format");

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
        var document = reader.Read();
        var paper = document.Layouts.Where(layout => layout.IsPaperSpace).ToArray();
        var paperBlocks = paper.Select(layout => layout.AssociatedBlock).ToHashSet();
        var definitions = document.BlockRecords.Where(block =>
            block != document.ModelSpace && !paperBlocks.Contains(block)).ToArray();

        return new DrawingFacts(Path.GetFileName(path), Encoding.ASCII.GetString(header), size,
            document.ModelSpace.Entities.Count(),
            paperBlocks.Sum(block => block?.Entities.Count() ?? 0),
            definitions.Sum(block => block.Entities.Count()), paper.Length,
            definitions.Count(block => (block.BlockEntity.Flags &
                (BlockTypeFlags.XRef | BlockTypeFlags.XRefOverlay)) != 0),
            warnings, errors);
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
