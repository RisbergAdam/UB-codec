namespace UBCodec.Core.Utils;

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;

public class FlameRecorder
{
    private readonly List<(int Frame, double At, string Type)> _events = new();
    private readonly Dictionary<string, int> _ids = new();
    private readonly List<string> _names = new();
    private readonly long _t0 = Stopwatch.GetTimestamp();

    private double NowMs => (Stopwatch.GetTimestamp() - _t0) * 1000.0 / Stopwatch.Frequency;

    public Cookie Scope([CallerMemberName] string name = "")
    {
        if (!Enabled) return default;
        if (!_ids.TryGetValue(name, out int id))
        {
            id = _names.Count;
            _names.Add(name);
            _ids[name] = id;
        }
        _events.Add((id, NowMs, "O"));
        return new Cookie(this, id);
    }

    public T Scope<T>(string name, Func<T> action)
    {
        using var scope = Scope(name);
        return action();
    }
    
    public bool Enabled { get; set; } = false;

    private void Close(int id) => _events.Add((id, NowMs, "C"));

    public readonly struct Cookie(FlameRecorder r, int id) : IDisposable
    {
        private readonly FlameRecorder? _r = r;
        public void Dispose() => _r?.Close(id);
    }

    public void Save(string path)
    {
        var dto = new SpeedscopeFile
        {
            Shared = new Shared { Frames = _names.Select(n => new FrameDto { Name = n }).ToList() },
            Profiles =
            [
                new Profile
                {
                    Type = "evented",
                    Name = "encode",
                    Unit = "milliseconds",
                    StartValue = 0,
                    EndValue = _events.Count == 0 ? 0 : _events[^1].At,
                    Events = _events.Select(e => new Ev { Type = e.Type, Frame = e.Frame, At = e.At }).ToList()
                }
            ]
        };
        File.WriteAllText(path, JsonSerializer.Serialize(dto));
    }

    private sealed class SpeedscopeFile
    {
        [JsonPropertyName("$schema")]
        public string Schema => "https://www.speedscope.app/file-format-schema.json";
        
        [JsonPropertyName("shared")]
        public Shared Shared { get; set; } = new();
        
        [JsonPropertyName("profiles")]
        public List<Profile> Profiles { get; set; } = [];
    }

    private sealed class Shared
    {
        [JsonPropertyName("frames")]
        public List<FrameDto> Frames { get; set; } = [];
    }

    private sealed class FrameDto
    {
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";
    }
    
    private sealed class Profile
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = "";
        
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";
        
        [JsonPropertyName("unit")]
        public string Unit { get; set; } = "";
        
        [JsonPropertyName("startValue")]
        public double StartValue { get; set; }
        
        [JsonPropertyName("endValue")]
        public double EndValue { get; set; }
        
        [JsonPropertyName("events")]
        public List<Ev> Events { get; set; } = [];
    }
    
    private sealed class Ev
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = "";
        
        [JsonPropertyName("frame")]
        public int Frame { get; set; }
        
        [JsonPropertyName("at")]
        public double At { get; set; }
    }
}