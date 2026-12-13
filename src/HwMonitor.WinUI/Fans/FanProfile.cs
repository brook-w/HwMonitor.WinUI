using System.Text.Json;

namespace HwMonitor;

internal record FanProfile(bool Manual, int FixedDuty, int[] Temperatures, int[] Duties, bool FanStop = false)
{
    public static FanProfile Standard => new(false, 50, [20, 35, 45, 55, 65, 75], [30, 35, 45, 60, 80, 100]);

    public static int FullSpeedAt(int id) => id == FanChannel.Cpu ? 90 : 75;
    public FanProfile ForChannel(int id) =>
        id == FanChannel.Cpu && Temperatures is { Length: 6 } && Temperatures[^1] == 75
            ? this with { Temperatures = [.. Temperatures[..^1], FullSpeedAt(id)] } : this;

    public bool ValidFor(int id) => id is > 0 and not FanChannel.Pump && Valid && Temperatures[^1] == FullSpeedAt(id) && (id == FanChannel.Cpu || (!FanStop && FixedDuty >= 30 && Duties[0] >= 30));

    [System.Text.Json.Serialization.JsonIgnore]
    public bool Valid => FixedDuty is >= 1 and <= 100 &&
        Temperatures is { Length: 6 } && Duties is { Length: 6 } &&
        Temperatures[0] == 20 && (Temperatures[^1] is 75 or 90) && Duties[^1] == 100 &&
        Duties[0] >= 1 && Enumerable.Range(1, 5).All(i =>
            Temperatures[i] > Temperatures[i - 1] && Duties[i] >= Duties[i - 1]);

    public int Target(float temperature)
    {
        if (!float.IsFinite(temperature) || temperature >= Temperatures[^1]) return 100;
        if (Manual) return FixedDuty;
        if (temperature <= Temperatures[0]) return Duties[0];
        int i = Array.FindIndex(Temperatures, t => t >= temperature);
        double fraction = (temperature - Temperatures[i - 1]) / (Temperatures[i] - Temperatures[i - 1]);
        return (int)Math.Round(Duties[i - 1] + fraction * (Duties[i] - Duties[i - 1]));
    }

    private static string FileName(int channel) => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HwMonitor", $"fan-{channel}.json");

    public static FanProfile Load(int channel)
    {
        string path = FileName(channel);
        if (!File.Exists(path)) return Standard.ForChannel(channel);
        var profile = JsonSerializer.Deserialize<FanProfile>(File.ReadAllText(path))?.ForChannel(channel);
        return profile != null && profile.ValidFor(channel) ? profile : throw new InvalidDataException("曲线配置无效");
    }

    public void Save(int channel)
    {
        if (!ValidFor(channel)) throw new InvalidDataException("曲线配置无效");
        string path = FileName(channel);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid() + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(this));
            File.Move(temp, path, true);
        }
        finally { File.Delete(temp); }
    }
}
