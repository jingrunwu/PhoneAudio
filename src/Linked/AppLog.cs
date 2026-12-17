using System.Text;
using System.Text.Json;

namespace Linked;

public sealed record LogEntry(DateTimeOffset Time, string Level, string Kind, string Message, string Data);

public static class AppPaths
{
    public static string DataDir { get; private set; }
    public static string LogDir => Path.Combine(DataDir, "logs");
    public static string SettingsFile => Path.Combine(DataDir, "settings.json");

    public static void Configure(string dataDir)
    {
        DataDir = !string.IsNullOrWhiteSpace(dataDir)
            ? Path.GetFullPath(dataDir)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Linked");
        Directory.CreateDirectory(LogDir);
    }
}

public sealed class AppLog
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private readonly object _gate = new();
    private readonly Queue<LogEntry> _recent = new();
    private long _sequence;

    public static AppLog Instance { get; private set; }
    public string SessionId { get; } = Guid.NewGuid().ToString("N")[..8];
    public string FilePath { get; }
    public string SessionLogDirectory { get; }

    public AppLog()
    {
        SessionLogDirectory = AppPaths.LogDir;
        FilePath = Path.Combine(SessionLogDirectory, $"linked-{DateTime.Now:yyyyMMdd}.jsonl");
    }

    public static AppLog Init()
    {
        Instance = new AppLog();
        return Instance;
    }

    public void Info(string kind, string message, object data = null) => Write("info", kind, message, data);
    public void Warn(string kind, string message, object data = null) => Write("warn", kind, message, data);
    public void Error(string kind, string message, object data = null) => Write("error", kind, message, data);

    private void Write(string level, string kind, string message, object data)
    {
        var now = DateTimeOffset.Now;
        string dataJson = null;
        object dataForFile = null;
        try
        {
            if (data != null)
            {
                dataJson = JsonSerializer.Serialize(data);
                dataForFile = JsonSerializer.Deserialize<JsonElement>(dataJson);
            }
        }
        catch
        {
            dataJson = "{\"unserializable\":true}";
            dataForFile = dataJson;
        }

        var entry = new LogEntry(now, level, kind, message, dataJson);
        var record = new Dictionary<string, object>
        {
            ["ts"] = now.ToString("O"),
            ["seq"] = Interlocked.Increment(ref _sequence),
            ["session"] = SessionId,
            ["level"] = level,
            ["kind"] = kind,
            ["message"] = message,
            ["data"] = dataForFile
        };
        var line = JsonSerializer.Serialize(record);
        lock (_gate)
        {
            try { File.AppendAllText(FilePath, line + "\n", Utf8NoBom); } catch { /* logging must never break the app */ }
            _recent.Enqueue(entry);
            while (_recent.Count > 400) _recent.Dequeue();
        }
    }

    public List<LogEntry> Recent(int count)
    {
        lock (_gate)
        {
            return _recent.Skip(Math.Max(0, _recent.Count - count)).ToList();
        }
    }
}
