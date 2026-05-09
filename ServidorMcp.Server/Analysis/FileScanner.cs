using System.Collections.Concurrent;

namespace ServidorMcp.Server.Analysis;

internal static class FileScanner
{
    private static readonly HashSet<string> IgnoredDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "obj", ".git", ".vs", "node_modules", ".idea"
    };

    internal const int DefaultMaxFilesPerRoot = 5000;
    internal const long DefaultMaxFileBytes = 1_000_000; // 1MB

    public static IReadOnlyList<string> EnumerateInterestingFiles(
        string rootPath,
        IReadOnlySet<string> allowedExtensions,
        int maxFiles = DefaultMaxFilesPerRoot)
    {
        var results = new List<string>(capacity: Math.Min(512, maxFiles));

        if (!Directory.Exists(rootPath))
            return results;

        var pending = new Stack<string>();
        pending.Push(rootPath);

        while (pending.Count > 0 && results.Count < maxFiles)
        {
            var dir = pending.Pop();

            IEnumerable<string> subdirs;
            try
            {
                subdirs = Directory.EnumerateDirectories(dir);
            }
            catch
            {
                continue;
            }

            foreach (var subdir in subdirs)
            {
                var name = Path.GetFileName(subdir);
                if (name is not null && IgnoredDirNames.Contains(name))
                    continue;

                pending.Push(subdir);
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(dir);
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
            {
                if (results.Count >= maxFiles)
                    break;

                var ext = Path.GetExtension(file);
                if (!allowedExtensions.Contains(ext))
                    continue;

                results.Add(file);
            }
        }

        return results;
    }

    public static bool TryReadAllText(string filePath, long maxBytes, out string text)
    {
        text = string.Empty;
        try
        {
            var fileInfo = new FileInfo(filePath);
            if (!fileInfo.Exists)
                return false;

            if (fileInfo.Length > maxBytes)
                return false;

            text = File.ReadAllText(filePath);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
