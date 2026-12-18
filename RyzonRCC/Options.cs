namespace RyzonRCC;

                                                                                                                                      
public sealed class Options
{
    public int GamePort { get; private set; } = 53640;
    public int ControlPort { get; private set; }
    public long PlaceId { get; private set; } = 1;
    public string? PlaceFile { get; private set; }
    public string LogDir { get; private set; } = "logs";
                                                                                   
    public string Api { get; private set; } = "http://127.0.0.1:12000";
                                                                 
    public bool Trace { get; private set; }
    public bool JoinDiagnostics { get; private set; }

    public static Options Parse(string[] args)
    {
        var o = new Options();
        foreach (var raw in args)
        {
            var a = raw.TrimStart('-');
            var colon = a.IndexOf(':');
            var key = (colon < 0 ? a : a[..colon]).ToLowerInvariant();
            var value = colon < 0 ? "" : a[(colon + 1)..];
            switch (key)
            {
                case "gameport": o.GamePort = int.Parse(value); break;
                case "controlport": o.ControlPort = int.Parse(value); break;
                case "placeid": o.PlaceId = long.Parse(value); break;
                case "place": o.PlaceFile = value; break;
                case "logdir": o.LogDir = value; break;
                case "api": o.Api = value.TrimEnd('/'); break;
                case "trace": o.Trace = true; break;
                case "join-diagnostics": o.JoinDiagnostics = true; break;
                default: Console.Error.WriteLine($"unknown option {raw}"); break;
            }
        }
        return o;
    }
}
