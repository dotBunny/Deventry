namespace Deventry.Core.Agents;

/// <summary>Read only direct child SKILL.md headers. This is discovery, not evidence a session has loaded them.</summary>
public static class SkillFiles
{
    private const int MaxEntries = 256;

    /// <param name="followLinks">
    /// For the user's own folders, whose links the agents follow too. A repository's could lead anywhere, a server on the
    /// network included, so they're skipped, and the notice says so.
    /// </param>
    public static SkillCatalog Read(string root, string source, bool project, CancellationToken cancellationToken, bool followLinks = false)
    {
        var entries = new List<SkillEntry>();
        string? notice = null;
        if (!Directory.Exists(root))
        {
            return new(entries);
        }
        try
        {
            if (!followLinks && !Unlinked(root))
            {
                return new(entries, Notice: $"Skipped a linked or inaccessible skills folder: {root}.");
            }
            foreach (var directory in Directory.EnumerateDirectories(root).Take(MaxEntries + 1).Index())
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (directory.Index == MaxEntries)
                {
                    notice = $"Only the first {MaxEntries} folders in {root} were checked.";
                    break;
                }
                var path = Path.Combine(directory.Item, "SKILL.md");
                try
                {
                    if (!followLinks && IsLink(directory.Item))
                    {
                        notice ??= $"Skipped linked skill folders in {root}.";
                        continue;
                    }
                    if (!File.Exists(path) || !followLinks && IsLink(path))
                    {
                        continue;
                    }
                    entries.Add(ReadHeader(path, source, project));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    notice = $"Some skills couldn't be read: {ex.Message}";
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            notice = $"Couldn't read {root}: {ex.Message}";
        }
        return new(entries, Notice: notice);
    }

    // By its target, not its attributes: Windows marks a cloud drive's folders (OneDrive's) as reparse points as well.
    public static bool IsLink(string path) => new FileInfo(path).LinkTarget is not null;

    // Check ancestors too, before opening a manifest or enumerating a repository's skills through a link.
    public static bool Unlinked(string path)
    {
        if (!Path.IsPathFullyQualified(path))
        {
            return false;
        }
        try
        {
            var full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return false;
            }
            var current = Path.GetPathRoot(full)!;
            foreach (var part in full[current.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, part);
                if (OperatingSystem.IsMacOS() && current is "/var" or "/tmp")
                {
                    // macOS spells its own temporary folders through these system aliases.
                    current = Path.Combine("/private", part);
                }
                if (IsLink(current))
                {
                    return false;
                }
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private static SkillEntry ReadHeader(string path, string source, bool project)
    {
        using var reader = new StreamReader(path);
        var buffer = new char[8192];
        using var header = new StringReader(new string(buffer, 0, reader.ReadBlock(buffer)));
        var name = Path.GetFileName(Path.GetDirectoryName(path))!;
        var description = "";
        if (header.ReadLine()?.Trim() == "---")
        {
            List<string>? block = null;
            while (header.ReadLine() is { } line && line.Trim() != "---")
            {
                if (block is not null)
                {
                    if (string.IsNullOrWhiteSpace(line) || char.IsWhiteSpace(line[0]))
                    {
                        block.Add(line.Trim());
                        continue;
                    }
                    description = string.Join(' ', block).Trim();
                    block = null;
                }
                if (line.StartsWith("name:", StringComparison.Ordinal) && Value(line) is { Length: > 0 } title)
                {
                    name = title;
                }
                else if (line.StartsWith("description:", StringComparison.Ordinal))
                {
                    description = Value(line);
                    if (description is ">" or ">-" or ">+" or "|" or "|-" or "|+")
                    {
                        block = [];
                    }
                }
            }
            if (block is not null)
            {
                description = string.Join(' ', block).Trim();
            }
        }
        return new(name, description, source, path, Project: project);

        static string Value(string line) => line[(line.IndexOf(':') + 1)..].Trim().Trim('"', '\'');
    }
}
