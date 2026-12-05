using System.IO;
using ACadSharp;
using ACadSharp.Entities;
using ACadSharp.IO;
using ACadSharp.Tables;
using CSMath;

internal static class SyntheticDrawings
{
    internal static void Create(string directory)
    {
        Directory.CreateDirectory(directory);
        const string dependencyName = "dependency.dwg";
        var dependency = new CadDocument(ACadVersion.AC1032);
        dependency.Entities.Add(new Line(new XYZ(0, 0, 0), new XYZ(10, 0, 0)));
        WriteNew(Path.Combine(directory, dependencyName), dependency);

        var host = new CadDocument(ACadVersion.AC1032);
        host.Entities.Add(new Line(new XYZ(0, 0, 0), new XYZ(0, 10, 0)));
        var overlay = new BlockRecord("CI_REFERENCE", dependencyName, isOverlay: true);
        host.BlockRecords.Add(overlay);
        host.Entities.Add(new Insert(overlay));
        WriteNew(Path.Combine(directory, "fixture.dwg"), host);
    }

    private static void WriteNew(string path, CadDocument drawing)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        DwgWriter.Write(stream, drawing);
    }
}
