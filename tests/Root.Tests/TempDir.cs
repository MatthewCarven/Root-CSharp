using Root;

namespace Root.Tests;

/// <summary>
/// A throwaway folder for one test, plus a separate throwaway config folder, both deleted
/// afterwards. Every test that touches root's files gets its config from here: the real
/// %LOCALAPPDATA%\root is never touched.
/// </summary>
internal sealed class TempDir : IDisposable
{
    private static readonly string Base = Path.Join(Path.GetTempPath(), "root-tests");

    public TempDir()
    {
        var id = Guid.NewGuid().ToString("N")[..12];
        Directory.CreateDirectory(Path.Join(Base, id));
        Directory.CreateDirectory(Path.Join(Base, id + "-config"));
        // In the on-disk case, as resolve() gives it, so tests can compare strings.
        Root = PathUtil.Resolve(Path.Join(Base, id));
        Paths = new RootPaths(PathUtil.Resolve(Path.Join(Base, id + "-config")));
    }

    /// <summary>The test's own folder.</summary>
    public string Root { get; }

    /// <summary>The test's config folder: not inside <see cref="Root"/>, so it never
    /// shows up as a subfolder.</summary>
    public RootPaths Paths { get; }

    /// <summary>Makes (if needed) and returns a folder under <see cref="Root"/>.</summary>
    public string Dir(params string[] parts)
    {
        var path = Path.Join([Root, .. parts]);
        Directory.CreateDirectory(path);
        return path;
    }

    public string File(string name, string text = "x")
    {
        var path = Path.Join(Root, name);
        System.IO.File.WriteAllText(path, text);
        return path;
    }

    public void Dispose()
    {
        foreach (var dir in new[] { Root, Paths.ConfigDir })
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}
