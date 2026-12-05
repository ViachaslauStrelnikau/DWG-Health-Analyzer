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
        CreatePair(directory, ACadVersion.AC1032);
        foreach (ACadVersion version in new[] { ACadVersion.AC1015, ACadVersion.AC1018, ACadVersion.AC1021,
                     ACadVersion.AC1024, ACadVersion.AC1027, ACadVersion.AC1032 })
        {
            var pair = Path.Combine(directory, "formats", version.ToString());
            Directory.CreateDirectory(pair);
            CreatePair(pair, version);
        }
    }

    private static void CreatePair(string directory, ACadVersion version)
    {
        const string dependencyName = "dependency.dwg";
        var dependency = new CadDocument(version);
        dependency.Entities.Add(new Line(new XYZ(0, 0, 0), new XYZ(10, 0, 0)));
        WriteNew(Path.Combine(directory, dependencyName), dependency);

        var host = new CadDocument(version);
        host.Header.CodePage = "ANSI_1251";
        var layer = new Layer("Слой_Проверка");
        host.Layers.Add(layer);
        host.Entities.Add(new Line(new XYZ(0, 0, 0), new XYZ(0, 10, 0)) { Layer = layer });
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
