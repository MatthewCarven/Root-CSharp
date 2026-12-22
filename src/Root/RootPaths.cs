namespace Root;

/// <summary>
/// Where root keeps its files. The same folder and file names as the Python version
/// (%LOCALAPPDATA%\root), so bookmarks, history and settings carry straight over.
/// </summary>
/// <remarks>
/// Only <see cref="FromEnvironment"/> ever points at the real folder, and only Program
/// calls it. Tests build their own RootPaths on a temporary folder: the Python suite once
/// overwrote Matthew's real history.json for three weeks.
/// </remarks>
internal sealed class RootPaths(string configDir)
{
    public string ConfigDir { get; } = configDir;

    public string ConfigFile => Path.Join(ConfigDir, "config.toml");
    public string BookmarksFile => Path.Join(ConfigDir, "bookmarks.toml");
    public string HistoryFile => Path.Join(ConfigDir, "history.json");

    public void EnsureDir() => Directory.CreateDirectory(ConfigDir);

    public static string DefaultConfigDir =>
        Path.Join(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "root");

    /// <summary>The real folder, or $ROOT_CONFIG_DIR when that is set.</summary>
    public static RootPaths FromEnvironment()
    {
        var overrideDir = Environment.GetEnvironmentVariable("ROOT_CONFIG_DIR");
        return new RootPaths(string.IsNullOrEmpty(overrideDir)
            ? DefaultConfigDir
            : PathUtil.Absolute(overrideDir));
    }
}

/// <summary>A problem to report to the user as one line, not a stack trace.</summary>
internal sealed class RootException(string message) : Exception(message);
