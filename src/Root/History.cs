using System.Text;
using System.Text.Json;

namespace Root;

internal sealed class HistoryEntry(string path, double freq, double lastSeen)
{
    public string Path { get; } = path;
    public double Freq { get; set; } = freq;
    /// <summary>Unix time in seconds.</summary>
    public double LastSeen { get; set; } = lastSeen;
}

/// <summary>
/// Frecency history of visited folders, in history.json: the z / autojump idea, where the
/// rank is log(1 + visits) times a weight for how recent the last visit was.
/// </summary>
/// <remarks>
/// The file's "launches" section holds files opened from the picker's right-hand pane,
/// in the same form the Python version writes them.
/// </remarks>
internal sealed class History
{
    public const int DefaultMaxEntries = 500;

    private readonly string? _file;
    private bool _unreadable;

    /// <param name="file">Where <see cref="Save"/> writes; null for a history in memory.</param>
    public History(string? file = null) => _file = file;

    /// <summary>Visited folders, keyed by resolved path (any case).</summary>
    public OrderedDictionary<string, HistoryEntry> Entries { get; private set; } = new(PathUtil.Comparer);

    public OrderedDictionary<string, HistoryEntry> Launches { get; private set; } = new(PathUtil.Comparer);

    /// <summary>Soft cap so the file stays small; the least frecent entries go first.</summary>
    public int MaxEntries { get; init; } = DefaultMaxEntries;

    public static double UnixNow() => (DateTime.UtcNow - DateTime.UnixEpoch).TotalSeconds;

    // ----- persistence -----

    /// <summary>
    /// Reads history.json. A missing file is an empty history; so is one that can't be
    /// read, but then the next save first copies it to history.json.bak.
    /// </summary>
    public static History Load(string file)
    {
        var history = new History(file);
        if (!File.Exists(file))
            return history;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file, Encoding.UTF8),
                new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                throw new JsonException("history.json isn't a JSON object");
            history.Entries = ParseEntries(doc.RootElement, "entries");
            history.Launches = ParseEntries(doc.RootElement, "launches");
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            history._unreadable = true;
        }
        return history;
    }

    private static OrderedDictionary<string, HistoryEntry> ParseEntries(JsonElement root, string section)
    {
        var store = new OrderedDictionary<string, HistoryEntry>(PathUtil.Comparer);
        if (!root.TryGetProperty(section, out var items) || items.ValueKind != JsonValueKind.Array)
            return store;
        var now = UnixNow();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("path", out var p))
                continue;
            var path = p.ValueKind == JsonValueKind.String ? p.GetString()! : p.GetRawText();
            var entry = new HistoryEntry(path, Number(item, "freq", 1.0), Number(item, "last_seen", now));
            if (store.TryGetValue(path, out var twin))
            {
                // The same folder under two spellings of its case: one entry, both visits.
                twin.Freq += entry.Freq;
                twin.LastSeen = Math.Max(twin.LastSeen, entry.LastSeen);
            }
            else
            {
                store[path] = entry;
            }
        }
        return store;
    }

    private static double Number(JsonElement item, string name, double fallback)
    {
        if (!item.TryGetProperty(name, out var v))
            return fallback;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var d))
            return d;
        if (v.ValueKind == JsonValueKind.String && double.TryParse(v.GetString(),
                System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d))
            return d;
        return fallback;
    }

    public void Save()
    {
        if (_file is null)
            throw new InvalidOperationException("This history has no file to save to.");
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        if (_unreadable && File.Exists(_file))
        {
            File.Copy(_file, _file + ".bak", overwrite: true);
            _unreadable = false;
        }
        Entries = Prune(Entries);
        Launches = Prune(Launches);

        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            WriteEntries(json, "entries", Entries);
            WriteEntries(json, "launches", Launches);
            json.WriteEndObject();
        }
        PathUtil.WriteAllTextAtomic(_file, Encoding.UTF8.GetString(buffer.ToArray()));
    }

    private static void WriteEntries(Utf8JsonWriter json, string name, OrderedDictionary<string, HistoryEntry> store)
    {
        json.WriteStartArray(name);
        foreach (var e in store.Values)
        {
            json.WriteStartObject();
            json.WriteString("path", e.Path);
            json.WriteNumber("freq", e.Freq);
            json.WriteNumber("last_seen", e.LastSeen);
            json.WriteEndObject();
        }
        json.WriteEndArray();
    }

    private OrderedDictionary<string, HistoryEntry> Prune(OrderedDictionary<string, HistoryEntry> store)
    {
        if (store.Count <= MaxEntries)
            return store;
        var now = UnixNow();
        var kept = new OrderedDictionary<string, HistoryEntry>(PathUtil.Comparer);
        foreach (var e in store.Values.OrderByDescending(e => Frecency(e, now)).Take(MaxEntries))
            kept[e.Path] = e;
        return kept;
    }

    // ----- updates -----

    /// <summary>Records a visit to a folder: one more visit, last seen now.</summary>
    public void Visit(string path, double? now = null) => Bump(Entries, path, now);

    /// <summary>
    /// Records a file opened from the picker's right-hand pane, in the "launches" section,
    /// as the Python version does. Launches never rank as folders to go to.
    /// </summary>
    public void RecordLaunch(string path, double? now = null) => Bump(Launches, path, now);

    private static void Bump(OrderedDictionary<string, HistoryEntry> store, string path, double? now)
    {
        var key = PathUtil.Resolve(path);
        var ts = now ?? UnixNow();
        if (store.TryGetValue(key, out var e))
        {
            e.Freq += 1.0;
            e.LastSeen = ts;
        }
        else
        {
            store[key] = new HistoryEntry(key, 1.0, ts);
        }
    }

    public bool Forget(string path) => Entries.Remove(PathUtil.Resolve(path));

    // ----- queries -----

    /// <summary>log(1 + visits), times 4 within the hour, 2 within the day, 0.5 within the
    /// week and 0.25 after that.</summary>
    public static double Frecency(HistoryEntry e, double now)
    {
        var age = Math.Max(0.0, now - e.LastSeen);
        var decay = age switch
        {
            < 3600 => 4.0,
            < 86400 => 2.0,
            < 7 * 86400 => 0.5,
            _ => 0.25,
        };
        return Math.Log(1 + e.Freq) * decay;
    }

    /// <summary>Folders that still exist, most frecent first.</summary>
    public List<(string Path, double Score)> Ranked(int? limit = null)
    {
        var now = UnixNow();
        var ranked = Entries.Values
            .Where(e => Directory.Exists(e.Path))
            .Select(e => (e.Path, Score: Frecency(e, now)))
            .OrderByDescending(x => x.Score);
        return (limit is int n ? ranked.Take(n) : ranked).ToList();
    }
}
