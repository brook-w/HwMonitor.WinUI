namespace HwMonitor;

internal sealed class CpuFanPolicy
{
    private long? coolSince, boostSince, startSince;
    private bool stopped;
    public bool Restricted { get; private set; }
    public bool Failed { get; private set; }
    public bool Immediate { get; private set; }

    public int Next(FanProfile profile, float temp, float rpm, long now, bool pumpOk = true)
    {
        Immediate = false;
        if (!float.IsFinite(temp) || temp <= 0) return 100;
        bool allowStop = profile.FanStop && pumpOk && !Restricted;
        if (stopped)
        {
            if (allowStop && temp < 60) return 0;
            stopped = false;
            startSince = now;
        }
        if (startSince is long started)
        {
            // Give the hub time to report its first tach pulse before invoking stall recovery.
            if (allowStop && temp < 70 && (now == started || (rpm <= 0 && now - started < 2500)))
                return now == started ? 20 : Math.Max(20, profile.Target(temp));
            startSince = null;
        }
        if (boostSince.HasValue)
        {
            if (now - boostSince.Value < 3000) return 100;
            if (rpm <= 0)
            {
                if (now - boostSince.Value >= 6000) Failed = true;
                return 100;
            }
            boostSince = null;
            Immediate = true;
        }
        if (rpm <= 0)
        {
            Restricted = true;
            coolSince = null;
            boostSince = now;
            return 100;
        }
        if (allowStop && temp < 55)
        {
            coolSince ??= now;
            if (now - coolSince.Value >= 10000)
            {
                coolSince = null;
                stopped = Immediate = true;
                return 0;
            }
        }
        else coolSince = null;
        int requested = profile.Target(temp);
        if (!pumpOk && profile.FanStop) return 100;
        if (Restricted) return Math.Max(30, requested);
        return temp >= 60 ? Math.Max(20, requested) : requested;
    }
}
