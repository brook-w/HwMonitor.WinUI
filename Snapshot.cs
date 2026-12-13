using LibreHardwareMonitor.Hardware;

namespace HwMonitor;

internal record Reading(string Name, int Index, float? Value);
internal record Fan(int Index, float? Rpm, float? Duty);

internal sealed class Snapshot
{
    public string Cpu = "";
    public string Gpu = "";
    public float? GpuCore, GpuHotSpot, GpuMemory, GpuLoad, GpuPower;
    public string Board = "";
    public string Chip = "";
    public float? Package;
    public float? CpuPower, CorePower, BoardPower, PsuPower, GpuFan;
    public float? CpuLoad, CpuVoltage, GpuVoltage, RamUsed, RamAvailable, RamLoad;
    public List<Reading> Voltages = [], Dimms = [];
    public List<DriveStats> Drives = [];
    public record DriveStats(string Name, float? Temperature, float? Life, float? Load,
        float? Used, float? Written, float? Hours, float? Power);
    public float? Average;
    public float? Maximum;
    public List<Reading> Cores = [];
    public List<Reading> Temperatures = [];
    public List<Fan> Fans = [];

    public static Snapshot Read(Computer computer)
    {
        var result = new Snapshot();
        foreach (var hardware in computer.Hardware)
            result.Visit(hardware);
        return result;
    }

    private void Visit(IHardware hardware)
    {
        if (hardware.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel)
        {
            if (GpuCore != null && hardware.HardwareType == HardwareType.GpuIntel) return;
            try
            {
                hardware.Update();
                var gpu = hardware.Sensors;
                float? ReadGpu(SensorType type, string name) =>
                    Value(gpu.FirstOrDefault(s => s.SensorType == type && s.Name == name));
                var core = ReadGpu(SensorType.Temperature, "GPU Core");
                if (GpuCore != null && core == null) return;
                Gpu = hardware.Name;
                GpuCore = core;
                GpuHotSpot = ReadGpu(SensorType.Temperature, "GPU Hot Spot");
                GpuMemory = ReadGpu(SensorType.Temperature, "GPU Memory Junction");
                GpuLoad = ReadGpu(SensorType.Load, "GPU Core");
                GpuVoltage = ReadGpu(SensorType.Voltage, "GPU Core Voltage");
                GpuPower = ReadGpu(SensorType.Power, "GPU Package");
                GpuFan = Value(gpu.FirstOrDefault(s => s.SensorType == SensorType.Fan));
            }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            return;
        }
        if (hardware.HardwareType is HardwareType.Memory or HardwareType.Storage)
        {
            try { ReadPeripheral(hardware); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            return;
        }
        hardware.Update();
        var sensors = hardware.Sensors;
        float? Watts(params string[] names) => Value(sensors.FirstOrDefault(s =>
            s.SensorType == SensorType.Power && names.Contains(s.Name, StringComparer.OrdinalIgnoreCase)));
        var temps = sensors.Where(s => s.SensorType == SensorType.Temperature)
            .Select(s => new Reading(s.Name, s.Index, Value(s))).OrderBy(s => s.Index).ToList();
        switch (hardware.HardwareType)
        {
            case HardwareType.Cpu:
                Cpu = hardware.Name;
                CpuLoad = Value(sensors.FirstOrDefault(s => s.SensorType == SensorType.Load && s.Name == "CPU Total"));
                CpuVoltage = Value(sensors.FirstOrDefault(s => s.SensorType == SensorType.Voltage && s.Name == "CPU Core"));
                CpuPower = Watts("CPU Package");
                CorePower = Watts("CPU Cores");
                Package = temps.Find(t => t.Name == "CPU Package")?.Value;
                Average = temps.Find(t => t.Name == "Core Average")?.Value;
                Maximum = temps.Find(t => t.Name == "Core Max")?.Value;
                Cores = temps.Where(t => t.Name.Contains("Core #") && !t.Name.Contains("Distance"))
                    .OrderBy(t => t.Name.StartsWith("E-")).ToList();
                break;
            case HardwareType.Psu:
                PsuPower = Watts("Total Output", "Total Output Power", "PSU Total Output Power", "Total Power");
                break;
            case HardwareType.Motherboard:
                Board = hardware.Name;
                BoardPower = Watts("Motherboard", "Motherboard Power", "Board Power");
                break;
            case HardwareType.SuperIO:
                Chip = hardware.Name;
                BoardPower ??= Watts("Motherboard", "Motherboard Power", "Board Power");
                Temperatures = temps;
                Voltages.AddRange(sensors.Where(s => s.SensorType == SensorType.Voltage && Value(s) > 0)
                    .OrderBy(s => s.Index).Select(s => new Reading(s.Name, s.Index, Value(s))));
                foreach (var group in sensors.Where(s => s.SensorType is SensorType.Fan or SensorType.Control)
                             .GroupBy(s => s.Index).OrderBy(g => g.Key))
                    Fans.Add(new Fan(group.Key + 1, Value(group.FirstOrDefault(s => s.SensorType == SensorType.Fan)),
                        Value(group.FirstOrDefault(s => s.SensorType == SensorType.Control))));
                break;
        }
        foreach (var child in hardware.SubHardware)
            Visit(child);
    }

    private void ReadPeripheral(IHardware hardware)
    {
        hardware.Update();
        var sensors = hardware.Sensors;
        float? Get(SensorType type, string name) =>
            Value(sensors.FirstOrDefault(s => s.SensorType == type && s.Name == name));
        if (hardware.HardwareType == HardwareType.Storage)
        {
            Drives.Add(new(hardware.Name, Get(SensorType.Temperature, "Composite Temperature")
                ?? Get(SensorType.Temperature, "Temperature") ?? Get(SensorType.Temperature, "Temperature #1"),
                Get(SensorType.Level, "Life"), Get(SensorType.Load, "Total Activity"),
                Get(SensorType.Load, "Used Space"), Get(SensorType.Data, "Data Written"),
                Get(SensorType.Factor, "Power On Hours"), Get(SensorType.Power, "Drive Power")));
        }
        else if (hardware.Name == "Total Memory")
        {
            RamUsed = Get(SensorType.Data, "Memory Used");
            RamAvailable = Get(SensorType.Data, "Memory Available");
            RamLoad = Get(SensorType.Load, "Memory");
        }
        else
        {
            foreach (var s in sensors.Where(s => s.SensorType == SensorType.Temperature &&
                         s.Name.StartsWith("DIMM #") && Value(s) is > -40 and < 125))
                Dimms.Add(new(s.Name, s.Index, Value(s)));
        }
        foreach (var child in hardware.SubHardware) Visit(child);
    }

    private static float? Value(ISensor? sensor) =>
        sensor?.Value is float value && float.IsFinite(value) ? value : null;
}
