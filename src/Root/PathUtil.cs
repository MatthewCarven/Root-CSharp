using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Root;

/// <summary>
/// Path helpers that behave like Python's pathlib on Windows, so the files root
/// shares with the Python version (bookmarks, history) keep matching keys.
/// </summary>
internal static partial class PathUtil
{
    /// <summary>Windows paths compare without regard to case.</summary>
    public static readonly StringComparer Comparer = StringComparer.OrdinalIgnoreCase;

    public static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary>"~", "~\x" and "~/x" start at the user's profile, like Path.expanduser().</summary>
    public static string ExpandUser(string path)
    {
        if (path == "~")
            return Home;
        if (path.Length >= 2 && path[0] == '~' && (path[1] == '/' || path[1] == '\\'))
            return Path.Join(Home, path[2..]);
        return path;
    }

    /// <summary>
    /// The absolute form of <paramref name="path"/>, taken relative to
    /// <paramref name="baseDir"/> (default: the process's current folder). Follows no links.
    /// </summary>
    public static string Absolute(string path, string? baseDir = null)
    {
        var expanded = ExpandUser(path);
        var full = baseDir is null ? Path.GetFullPath(expanded) : Path.GetFullPath(expanded, baseDir);
        return TrimEnd(full);
    }

    /// <summary>
    /// Like pathlib's resolve(): absolute, links and junctions followed, and each name in the
    /// case it has on disk. A part that doesn't exist is kept as given.
    /// </summary>
    public static string Resolve(string path, string? baseDir = null)
    {
        var abs = Absolute(path, baseDir);
        var tail = new List<string>();
        var probe = abs;
        while (true)
        {
            var final = FinalPath(probe);
            if (final is not null)
            {
                tail.Reverse();
                return tail.Count == 0 ? final : TrimEnd(Path.Join([final, .. tail]));
            }
            var parent = Parent(probe);
            if (Comparer.Equals(parent, probe))
                return abs;
            tail.Add(Name(probe));
            probe = parent;
        }
    }

    /// <summary>The folder above <paramref name="path"/>, or the path itself at a root.</summary>
    public static string Parent(string path) =>
        Path.GetDirectoryName(TrimEnd(path)) is { Length: > 0 } parent ? parent : path;

    /// <summary>The last name in the path; empty at a root, like pathlib's .name.</summary>
    public static string Name(string path) => Path.GetFileName(TrimEnd(path));

    public static bool Same(string a, string b) => Comparer.Equals(TrimEnd(a), TrimEnd(b));

    /// <summary>Drops trailing separators, except the one a drive root needs ("C:\").</summary>
    public static string TrimEnd(string path)
    {
        var root = Path.GetPathRoot(path);
        var trimmed = path.TrimEnd('\\', '/');
        if (string.IsNullOrEmpty(root))
            return trimmed.Length == 0 ? path : trimmed;
        return trimmed.Length < root.Length ? root : trimmed;
    }

    /// <summary>Lower-case ordinal order, the same as Python's key=name.lower().</summary>
    public static int CompareNames(string a, string b) =>
        string.CompareOrdinal(a.ToLowerInvariant(), b.ToLowerInvariant());

    /// <summary>
    /// Writes the whole file or nothing: a crash mid-write leaves the old file in place.
    /// </summary>
    public static void WriteAllTextAtomic(string path, string text)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text, Utf8NoBom);
        File.Move(tmp, path, overwrite: true);
    }

    // ----- GetFinalPathNameByHandle, which is what Python's resolve() uses -----

    private const uint FileShareAll = 0x1 | 0x2 | 0x4; // read, write, delete
    private const uint OpenExisting = 3;
    private const uint FileFlagBackupSemantics = 0x02000000; // needed to open a folder

    private static unsafe string? FinalPath(string path)
    {
        using var handle = CreateFile(path, 0, FileShareAll, 0, OpenExisting, FileFlagBackupSemantics, 0);
        if (handle.IsInvalid)
            return null;
        var buffer = new char[300];
        while (true)
        {
            uint n;
            fixed (char* p = buffer)
                n = GetFinalPathNameByHandle(handle, p, (uint)buffer.Length, 0);
            if (n == 0)
                return null;
            if (n < buffer.Length)
                return TrimEnd(StripVerbatimPrefix(new string(buffer, 0, (int)n)));
            buffer = new char[n + 1];
        }
    }

    private static string StripVerbatimPrefix(string path)
    {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            return @"\\" + path[8..];
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal))
            return path[4..];
        return path;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true,
        StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode,
        nint securityAttributes, uint creationDisposition, uint flagsAndAttributes, nint templateFile);

    [LibraryImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", SetLastError = true)]
    private static unsafe partial uint GetFinalPathNameByHandle(SafeFileHandle file, char* filePath,
        uint filePathLength, uint flags);
}
