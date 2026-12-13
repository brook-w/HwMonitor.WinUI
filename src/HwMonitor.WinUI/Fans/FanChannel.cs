namespace HwMonitor;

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
