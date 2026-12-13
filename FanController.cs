using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using LibreHardwareMonitor.Hardware;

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

internal static class FanChannel
{
    public const int Cpu = 3, Pump = 2;
    public static string Name(int id) => id switch
    {
        Cpu => "CPU",
        Pump => "水泵",
        _ => $"FAN {id}"
    };

    public static int Order(int id) => id switch { Cpu => -2, Pump => -1, _ => id };
}

internal record FanState(int[] Channels, Dictionary<int, int> Targets, string Conflict, string Message);
internal record FanRequest(int Channel, FanProfile? Profile);

// Only the sampling worker accesses hardware. The UI posts immutable copies of edits.
internal sealed class FanController : IDisposable
{
    private sealed class Active(IControl output, FanProfile profile)
    {
        public IControl Output { get; } = output;
        public FanProfile Profile { get; } = profile;
        public int Target = -1;
        public int Mismatches;
        public int LowTicks;
        public readonly CpuFanPolicy Policy = new();
    }

    private readonly Dictionary<int, Active> active = [];
    private readonly ConcurrentQueue<FanRequest> requests = new();
    private Mutex? ownership;
    private readonly Dictionary<int,FanProfile> pendingRestore = new();
    private int startupTicks;
    public void Restore(Dictionary<int,FanProfile> profiles)
    {
        foreach (var (id, profile) in profiles)
            if (profile.ValidFor(id)) pendingRestore[id] = profile;
    }
    private string message = "";
    private volatile bool busy;
    public bool Busy => busy;

    public void Submit(int channel, FanProfile? profile)
    {
        if (channel == FanChannel.Pump) return;
        busy = true;
        requests.Enqueue(new(channel, profile is null ? null : profile with
        {
            Temperatures = [.. profile.Temperatures], Duties = [.. profile.Duties]
        }));
    }

    private static bool VendorRunning()
    {
        var processes = Process.GetProcessesByName("MAXSUN_FanControl");
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }

    private bool Claim()
    {
        if (ownership != null) return true;
        var handle = new Mutex(false, @"Global\HwMonitor.IT8613E.FanControl", out bool created);
        if (created) ownership = handle;
        else handle.Dispose();
        return created;
    }

    private void Release(int channel)
    {
        if (!active.TryGetValue(channel, out var item)) return;
        item.Output.SetDefault();
        active.Remove(channel);
        if (active.Count == 0)
        {
            ownership?.Dispose();
            ownership = null;
        }
    }

    public void Dispose()
    {
        foreach (int channel in active.Keys.ToArray()) Release(channel);
        ownership?.Dispose();
    }

    public FanState Update(Computer computer, Snapshot data)
    {
        var outputs = computer.Hardware.SelectMany(h => h.SubHardware)
            .Where(h => h.HardwareType == HardwareType.SuperIO && h.Name == "ITE IT8613E")
            .SelectMany(h => h.Sensors)
            .Where(s => s.SensorType == SensorType.Control && s.Control != null && s.Index + 1 != FanChannel.Pump)
            .ToDictionary(s => s.Index + 1, s => s.Control!);
        string conflict = VendorRunning() ? "铭瑄 FanControl 正在运行。可编辑并保存曲线，应用前请退出铭瑄程序。" : "";
        if (data.Package is not (> 0 and < 125)) conflict = "CPU 封装温度不可用，已停止接管。";
        if (outputs.Count == 0) conflict = "未检测到 IT8613E 可写通道。";

        if (pendingRestore.Count > 0 && requests.IsEmpty && conflict.Length == 0 && data.Board.Contains("Z890 Pacific", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var (id, profile) in pendingRestore.ToArray())
            {
                if (!outputs.ContainsKey(id) || !data.Fans.Any(f => f.Index == id && f.Rpm > 0)) continue;
                Submit(id, profile);
                pendingRestore.Remove(id);
            }
        }
        if (++startupTicks >= 15) pendingRestore.Clear();
        bool changed = false;
        while (requests.TryDequeue(out var request))
        {
            int channel = request.Channel;
            if (channel == 0) pendingRestore.Clear(); else pendingRestore.Remove(channel);
            if (request.Profile == null)
            {
                foreach (var id in active.Keys.Where(k => channel == 0 || k == channel).ToArray())
                    Release(id);
                changed = true;
                message = channel == 0 ? "已释放全部通道" : $"{FanChannel.Name(channel)} 已释放";
                continue;
            }
            var fan = data.Fans.Find(f => f.Index == channel);
            if (conflict.Length != 0 || !request.Profile.ValidFor(channel) || !outputs.TryGetValue(channel, out var output)
                || (fan?.Rpm is not > 0 && !active.ContainsKey(channel)))
            {
                message = $"{FanChannel.Name(channel)} 未应用，请检查温度、转速反馈和控制权限。";
                continue;
            }
            if (!Claim())
            {
                message = "其他硬件监控实例正在调速。";
                continue;
            }
            changed = true;
            active[channel] = new(output, request.Profile);
            message = $"{FanChannel.Name(channel)} 已应用{(request.Profile.Manual ? "手动调速" : "温控曲线")}";
        }

        foreach (var (id, item) in active.ToArray())
        {
            var fan = data.Fans.Find(f => f.Index == id);
            // IT8613E reports null duty in firmware mode until the first software write.
            bool cpu = id == FanChannel.Cpu;
            if (conflict.Length != 0 || fan?.Rpm == null || (!cpu && fan.Rpm <= 0) ||
                !outputs.TryGetValue(id, out var current) || current != item.Output)
            {
                Release(id);
                changed = true;
                message = $"{FanChannel.Name(id)} 反馈异常或控制冲突，已释放。";
                continue;
            }
            item.Mismatches = item.Target >= 0 && (fan.Duty is null || Math.Abs(fan.Duty.Value - item.Target) > 3)
                ? item.Mismatches + 1 : 0;
            if (item.Mismatches >= 3)
            {
                Release(id);
                changed = true;
                message = $"{FanChannel.Name(id)} 占空比回读异常，已释放。";
                continue;
            }
            int target = item.Profile.Target(data.Package!.Value);
            if (cpu)
            {
                bool wasRestricted = item.Policy.Restricted;
                target = item.Policy.Next(item.Profile, data.Package.Value, fan.Rpm.Value, Environment.TickCount64,
                    data.Fans.Any(f => f.Index == FanChannel.Pump && f.Rpm > 0));
                changed |= wasRestricted != item.Policy.Restricted;
                if (item.Policy.Failed)
                {
                    Release(id);
                    changed = true;
                    message = "CPU 转速反馈异常，已交回主板并取消自动恢复。";
                    continue;
                }
                if (item.Policy.Restricted) message = "低速时未检测到转速，已禁止停转并将最低占空比提高至 30%。";
            }
            // Raise immediately. Wait for three cooler samples before reducing speed.
            item.LowTicks = target < item.Target ? item.LowTicks + 1 : 0;
            if (target == item.Target || (target < item.Target && item.LowTicks < 3 && !item.Policy.Immediate)) continue;
            item.Output.SetSoftware(target);
            item.Target = target;
            item.LowTicks = 0;
        }
        if (changed)
        {
            try { AppliedSettings.UpdateFans(active.Where(kv => !kv.Value.Policy.Restricted).ToDictionary(kv => kv.Key, kv => kv.Value.Profile)); }
            catch (Exception ex) { message = $"自动恢复配置保存异常：{ex.Message}"; }
        }
        busy = active.Count != 0 || !requests.IsEmpty;
        return new(outputs.Keys.Order().ToArray(), active.ToDictionary(p => p.Key, p => p.Value.Target), conflict, message);
    }
}
