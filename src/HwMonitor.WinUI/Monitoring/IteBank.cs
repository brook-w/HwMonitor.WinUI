using LibreHardwareMonitor.Hardware;
using System.Reflection;

namespace HwMonitor;

// Adapter for LibreHardwareMonitorLib 0.9.6. IT8613E can resume on bank 2.
// Use the library's bank selector under its ISA mutex, never PWM writes to probe a bank.
internal sealed class IteBank
{
    private delegate byte ReadRegister(byte register, out bool valid);
    private readonly ReadRegister read;
    private readonly Action<byte> select;
    private readonly Func<int,bool> enter;
    private readonly Action exit;
    private const BindingFlags Instance = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

    public IteBank(IHardware io)
    {
        if (io.Name != "ITE IT8613E" || io.HardwareType != HardwareType.SuperIO ||
            io.Parent?.Name.Contains("Z890 Pacific", StringComparison.OrdinalIgnoreCase) != true)
            throw new InvalidOperationException("Unsupported board");
        var chip = io.GetType().GetField("_superIO", Instance)!.GetValue(io)!;
        var type = chip.GetType();
        if (type.Name != "IT87XX") throw new NotSupportedException(type.FullName);
        var mutex = type.Assembly.GetTypes().Single(t => t.Name == "Mutexes");
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
        enter = mutex.GetMethod("WaitIsaBus",flags)!.CreateDelegate<Func<int,bool>>();
        exit = mutex.GetMethod("ReleaseIsaBus",flags)!.CreateDelegate<Action>();
        read = type.GetMethod("ReadByte",Instance)!.CreateDelegate<ReadRegister>(chip);
        select = type.GetMethod("SelectBank",Instance)!.CreateDelegate<Action<byte>>(chip);
    }

    public bool Ensure(out bool restored)
    {
        restored = false;
        if (!enter(100)) return false;
        try
        {
            byte value = read(6, out var valid);
            if (!valid) return false;
            if ((value & 0x60) != 0)
            {
                // Only recover the exact state observed after S3 on the Pacific.
                if (value != 0x40 || read(0x58, out valid) != 0x7F || !valid) return false;
                select(0);
                restored = true;
                if (read(6,out valid) != 0 || !valid) return false;
            }
            return read(0x58,out valid) == 0x90 && valid;
        }
        finally { exit(); }
    }
}
