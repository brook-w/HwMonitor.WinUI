namespace HwMonitor;

internal static class Effects
{
    private static double Fraction(double x) => x - Math.Floor(x);
    private static double Pulse(double x) => .5 - .5 * Math.Cos(Math.Tau * x);
    private static uint Pack(double r, double g, double b, double scale)
    {
        uint Channel(double x) => (uint)Math.Clamp(Math.Round(x * scale), 0, 255);
        return 0xff000000 | Channel(r) | (Channel(g) << 8) | (Channel(b) << 16);
    }

    private static uint Hue(double phase, double level)
    {
        double h = Fraction(phase) * 6;
        double Primary(double x) => 255 * Math.Clamp(Math.Abs(x % 6 - 3) - 1, 0, 1);
        return Pack(Primary(h), Primary(h + 4), Primary(h + 2), level);
    }

    public static double Fill(uint[] frame, LightPlan p, double seconds, OutputMeter meter)
    {
        double t = seconds * (.08 + .004 * p.Speed);
        double brightness = p.Master * p.Brightness / 10000.0;
        double signal = 1;
        if (p.Mode == LightEffect.InputReactive) signal = meter.InputPulse(p.Speed);
        if (p.Mode == LightEffect.Audio) signal = meter.AudioPulse();
        for (int i = 0; i < frame.Length; i++)
        {
            double x = i / (double)frame.Length;
            double star = Fraction(Math.Sin(i * 37.719 + 11.3) * 43758.5453);
            double intensity = p.Mode switch
            {
                LightEffect.LightOff => 0,
                LightEffect.Breath => Pulse(t),
                LightEffect.StarrySky => Math.Pow(Pulse(t * (.5 + star) + star * 7), 12),
                LightEffect.Wave => Pulse(x * 4 - t),
                LightEffect.Comet => Math.Pow(Math.Max(0, 1 - Fraction(t - x * 3) / .32), 2),
                _ => signal
            };
            frame[i] = p.Mode switch
            {
                LightEffect.ColorCycle => Hue(t * .5, brightness),
                LightEffect.Rainbow => Hue(x * 3 - t, brightness),
                LightEffect.Smart => Hue(Math.Clamp((70 - (p.Temperature ?? 30)) / 40, 0, 1) * .66, brightness),
                _ => Pack(p.R, p.G, p.B, brightness * intensity)
            };
        }
        return signal;
    }
}
