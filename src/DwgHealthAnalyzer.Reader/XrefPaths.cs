namespace DwgHealthAnalyzer.Reader;

internal static class XrefPaths
{
    internal static (string Kind, string Status) Inspect(string source, string? saved)
    {
        if (string.IsNullOrWhiteSpace(saved))
            return ("empty", "no_saved_path");

        string path = saved.Replace('/', '\\');
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.Contains(@":\\", StringComparison.Ordinal))
            return ("remote_or_device", "not_checked");
        bool absolute = Path.IsPathFullyQualified(path);
        string kind = absolute ? "absolute" : "relative";
        if (!absolute && Path.IsPathRooted(path))
            return ("ambiguous", "not_checked");

        try
        {
            string parent = Path.GetDirectoryName(source)!;
            string full = Path.GetFullPath(path, parent);
            if (!absolute)
            {
                string relative = Path.GetRelativePath(parent, full);
                if (relative == ".." || relative.StartsWith(@"..\", StringComparison.Ordinal) || Path.IsPathRooted(relative))
                    return (kind, "outside_source_directory");
            }

            string? root = Path.GetPathRoot(full);
            if (root is not { Length: 3 } || root[1] != ':' ||
                new DriveInfo(root).DriveType is not (DriveType.Fixed or DriveType.Removable or DriveType.Ram))
                return (kind, "non_local");
            if (!Path.GetExtension(full).Equals(".dwg", StringComparison.OrdinalIgnoreCase))
                return (kind, "unsupported_extension");

            string[] parts = full[root.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Any(UnsafeComponent))
                return (kind, "invalid_path");

            string current = root;
            FileAttributes attributes = default;
            foreach (string part in parts)
            {
                current = Path.Combine(current, part);
                attributes = File.GetAttributes(current);
                if ((attributes & FileAttributes.ReparsePoint) != 0)
                    return (kind, "reparse_point");
            }
            return (kind, (attributes & FileAttributes.Directory) == 0 ? "found" : "not_a_file");
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return (kind, "missing_at_candidate");
        }
        catch (Exception error) when (error is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return (kind, "path_unavailable");
        }
    }

    private static bool UnsafeComponent(string part)
    {
        if (part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            part.EndsWith(' ') || part.EndsWith('.'))
            return true;
        string stem = part.Split('.', 2)[0].TrimEnd().ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
             stem.StartsWith("LPT", StringComparison.Ordinal)) && "0123456789¹²³".Contains(stem[3]));
    }
}
