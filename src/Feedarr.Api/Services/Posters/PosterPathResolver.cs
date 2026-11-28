namespace Feedarr.Api.Services.Posters;

internal sealed class PosterPathResolver
{
    private readonly string _rootPath;
    private readonly string _rootPathWithSeparator;

    public PosterPathResolver(string rootPath)
    {
        _rootPath = string.IsNullOrWhiteSpace(rootPath)
            ? string.Empty
            : Path.GetFullPath(rootPath);
        _rootPathWithSeparator = _rootPath.EndsWith(Path.DirectorySeparatorChar)
            ? _rootPath
            : _rootPath + Path.DirectorySeparatorChar;
    }

    // Check components within the configured poster root. System aliases above
    // that root (e.g. macOS /var) are outside the collector's namespace.
    internal static bool IsUnlinkedPath(string path, string? root = null)
    {
        var boundary = Path.GetFullPath(root ?? path);
        for (var current = Path.GetFullPath(path); current is not null; current = Path.GetDirectoryName(current))
        {
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) return false;
            if (string.Equals(current, boundary, StringComparison.Ordinal)) return true;
        }
        return false;
    }

    public bool TryResolvePosterFile(string input, out string fullPath)
    {
        fullPath = string.Empty;

        if (string.IsNullOrWhiteSpace(_rootPath))
            return false;

        var candidate = input?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(candidate))
            return false;

        if (Path.IsPathRooted(candidate))
            return false;

        if (candidate.Contains('/') || candidate.Contains('\\') || candidate.Contains(':'))
            return false;

        if (!string.Equals(Path.GetFileName(candidate), candidate, StringComparison.Ordinal))
            return false;

        if (candidate.Contains("..", StringComparison.Ordinal))
            return false;

        if (candidate.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            return false;

        var resolvedPath = Path.GetFullPath(Path.Combine(_rootPath, candidate));
        if (!resolvedPath.StartsWith(_rootPathWithSeparator, StringComparison.OrdinalIgnoreCase))
            return false;

        fullPath = resolvedPath;
        return true;
    }
}
