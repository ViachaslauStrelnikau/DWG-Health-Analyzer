namespace DwgHealthAnalyzer.Core;

public static class DwgFormats
{
    private static readonly Dictionary<string, string> Supported = new(StringComparer.Ordinal)
    {
        ["AC1015"] = "DWG AutoCAD 2000/2000i/2002",
        ["AC1018"] = "DWG AutoCAD 2004",
        ["AC1021"] = "DWG AutoCAD 2007",
        ["AC1024"] = "DWG AutoCAD 2010",
        ["AC1027"] = "DWG AutoCAD 2013",
        ["AC1032"] = "DWG AutoCAD 2018"
    };

    private static readonly Dictionary<string, string> Legacy = new(StringComparer.Ordinal)
    {
        ["MC0.0"] = "DWG Release 1.1",
        ["AC1.2"] = "DWG Release 1.2",
        ["AC1.4"] = "DWG Release 1.4",
        ["AC1.50"] = "DWG Release 2.0",
        ["AC2.10"] = "DWG Release 2.10",
        ["AC1002"] = "DWG Release 2.5",
        ["AC1003"] = "DWG Release 2.6",
        ["AC1004"] = "DWG Release 9",
        ["AC1006"] = "DWG Release 10",
        ["AC1009"] = "DWG R11/R12",
        ["AC1012"] = "DWG R13",
        ["AC1014"] = "DWG R14"
    };

    public static bool IsSupported(string? code) => code != null && Supported.ContainsKey(code);
    public static bool IsLegacy(string? code) => code != null && Legacy.ContainsKey(code);

    public static bool IsVersionCode(string? code) =>
        code is { Length: 6 } && code.StartsWith("AC", StringComparison.Ordinal) &&
        code.AsSpan(2).IndexOfAnyExceptInRange('0', '9') < 0;

    public static string DisplayName(string code) =>
        Supported.GetValueOrDefault(code) ?? Legacy.GetValueOrDefault(code) ?? "Неизвестный формат DWG";

    public static string? ReadCode(ReadOnlySpan<byte> header)
    {
        if (header.Length < 6)
            return null;
        string code = System.Text.Encoding.ASCII.GetString(header[..6]).TrimEnd('\0');
        return IsVersionCode(code) || IsLegacy(code) ? code : null;
    }
}
