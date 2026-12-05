namespace DwgHealthAnalyzer.Core;

public sealed record DrawingSnapshot(DrawingFacts Drawing, BlockFact[] Blocks, LayoutFact[] Layouts,
    TableFacts Tables, XrefFact[] Xrefs);

public sealed record BlockFact(ulong Handle, string Name, string Space, bool Anonymous, bool Dynamic,
    bool External, EntityFact[] Entities);

public readonly record struct EntityFact(ulong Handle, string Type, string? Layer, int? Vertices = null,
    HatchFact? Hatch = null, bool IsInsert = false, ulong? Target = null, long Multiplicity = 1,
    bool NonFiniteLine = false, bool Proxy = false, bool Unknown = false);

public sealed record HatchFact(int Loops, long EdgeRecords, string? Pattern, double? Scale);
public sealed record LayoutFact(string Name, ulong? BlockHandle, int? Viewports);
public sealed record TableFacts(int RegApps, int Layers, int LineTypes, int TextStyles, int DimensionStyles,
    int AnnotationScales, int DxfClassRecords = 0);

public sealed record XrefFact(string Handle, string Name, string Kind, string? SavedPath,
    string PathKind, string LocalStatus);
