using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HwMonitor;

internal sealed record AppliedSettings(Dictionary<int, FanProfile> Fans, LightPlan? Lighting)
{
    private static readonly object Gate = new();
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HwMonitor", "applied.json");
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, Converters = { new JsonStringEnumConverter() }
    };
    private static AppliedSettings current = new([], null);

    public static AppliedSettings Load()
    {
        lock (Gate)
        {
            if (!File.Exists(FilePath)) return current;
            var data = JsonSerializer.Deserialize<AppliedSettings>(File.ReadAllText(FilePath), Options);
            if (data?.Fans == null) throw new InvalidDataException("配置文件缺少风扇列表。");
            foreach (var (id, profile) in data.Fans.ToArray())
                if (profile != null) data.Fans[id] = profile.ForChannel(id);
            var valid = data.Fans.Where(kv => kv.Value != null && kv.Value.ValidFor(kv.Key))
                .ToDictionary(kv => kv.Key, kv => kv.Value);
            var light = data.Lighting;
            if (light != null && (!Enum.IsDefined(light.Mode) || light.Master is < 0 or > 100 ||
                light.Brightness is < 1 or > 100 || light.Speed is < 1 or > 100)) light = null;
            return current = new(valid, light);
        }
    }

    public static void UpdateFans(Dictionary<int, FanProfile> profiles)
    {
        lock (Gate) Save(current with { Fans = profiles });
    }

    public static void UpdateLighting(LightPlan plan)
    {
        lock (Gate) Save(current with { Lighting = plan with { Temperature = null } });
    }

    private static void Save(AppliedSettings next)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        var temp = FilePath + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(next, Options));
            File.Move(temp, FilePath, true);
            current = next;
        }
        finally { File.Delete(temp); }
    }
}
