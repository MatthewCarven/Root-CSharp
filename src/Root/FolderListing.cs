namespace Root;

/// <summary>
/// One row of the right-hand pane. Marker rows ("&lt;empty&gt;", "&lt;permission denied&gt;",
/// "… +N more") have no path and can't be acted on.
/// </summary>
internal sealed record ListingEntry(string Name, string? Path = null, bool IsDir = false)
{
    public bool IsMarker => Path is null;
}

/// <summary>What's inside a folder, for the right-hand pane.</summary>
internal static class FolderListing
{
    private static readonly EnumerationOptions EveryEntry = new()
    {
        AttributesToSkip = 0,
        IgnoreInaccessible = false,
        ReturnSpecialDirectories = false,
    };

    /// <summary>
    /// The first level of <paramref name="folder"/>: subfolders first (with a trailing /)
    /// when <paramref name="includeFolders"/>, then files, each sorted by name. Names
    /// starting with a dot are left out unless <paramref name="showHidden"/>. Past
    /// <paramref name="limit"/> rows a "… +N more" row ends the list. Never throws: a
    /// folder that can't be read comes back as one marker row.
    /// </summary>
    public static List<ListingEntry> List(string folder, bool showHidden, int limit = 40, bool includeFolders = true)
    {
        List<FileSystemInfo> items;
        try
        {
            items = new DirectoryInfo(folder).EnumerateFileSystemInfos("*", EveryEntry).ToList();
        }
        catch (UnauthorizedAccessException)
        {
            return [new ListingEntry("<permission denied>")];
        }
        catch (Exception e) when (e is IOException or ArgumentException or System.Security.SecurityException)
        {
            return [new ListingEntry($"<unreadable: {e.GetType().Name.Replace("Exception", "")}>")];
        }

        if (!showHidden)
            items.RemoveAll(i => i.Name.StartsWith('.'));
        var dirs = items.Where(i => i.Attributes.HasFlag(FileAttributes.Directory)).ToList();
        var files = items.Where(i => !i.Attributes.HasFlag(FileAttributes.Directory)).ToList();
        Comparison<FileSystemInfo> byName = (a, b) => PathUtil.CompareNames(a.Name, b.Name);
        dirs.Sort(byName);
        files.Sort(byName);

        var rows = new List<ListingEntry>();
        if (includeFolders)
            rows.AddRange(dirs.Select(d => new ListingEntry(d.Name + "/", d.FullName, IsDir: true)));
        rows.AddRange(files.Select(f => new ListingEntry(f.Name, f.FullName)));
        if (rows.Count == 0)
            return [new ListingEntry("<empty>")];
        if (rows.Count > limit)
        {
            var more = rows.Count - limit;
            rows = [.. rows.Take(limit), new ListingEntry($"… +{more} more")];
        }
        return rows;
    }
}
