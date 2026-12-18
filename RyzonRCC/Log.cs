using System.Text;
using System.Text.Json;

namespace RyzonRCC;

                                                                                        
public static class Log
{
    static readonly object Gate = new();
    static StreamWriter? _file;
    static StreamWriter? _joins;
    static string? _runId;

    public static void OpenJoinDiagnostics(string dir, int port, long placeId)
    {
        lock (Gate)
        {
            Directory.CreateDirectory(dir);
            _joins?.Dispose();
            _runId = Guid.NewGuid().ToString("N");
            _joins = new StreamWriter(Path.Combine(dir, $"joins-{port}-{_runId}.jsonl"), false,
                new UTF8Encoding(false)) { AutoFlush = true };
        }
        Join("server_started", "server", details: $"place={placeId};port={port};serverBuild=0.742.0.7421053");
    }

    
    
    public static void Join(string stage, string connection, byte? peerId = null, string? details = null)
    {
        lock (Gate)
        {
            if (_joins is null) return;
            try
            {
                _joins.WriteLine(JsonSerializer.Serialize(new {
                    timestampUtc = DateTimeOffset.UtcNow, runId = _runId,
                    stage, connection, peerId, details
                }));
            }
            catch (IOException) { _joins.Dispose(); _joins = null; }
        }
    }

    public static void CloseJoinDiagnostics()
    {
        lock (Gate) { _joins?.Dispose(); _joins = null; }
    }

    public static void Open(string dir, int port)
    {
        Directory.CreateDirectory(dir);
        _file = new StreamWriter(Path.Combine(dir, $"rcc-{port}.log"), append: false, Encoding.UTF8) { AutoFlush = true };
    }

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message) => Write("ERR ", message);

    static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:HH:mm:ss.fff} {level} {message}";
        lock (Gate)
        {
            Console.WriteLine(line);
            _file?.WriteLine(line);
        }
    }

                                                                              
    public static string Hex(ReadOnlySpan<byte> data, int max = 96)
    {
        var n = Math.Min(data.Length, max);
        var sb = new StringBuilder(n * 3 + 16);
        for (var i = 0; i < n; i++) { if (i > 0) sb.Append(' '); sb.Append(data[i].ToString("x2")); }
        if (data.Length > n) sb.Append($" ... ({data.Length} bytes)");
        return sb.ToString();
    }
}
