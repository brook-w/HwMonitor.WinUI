using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace HwMonitor;

internal enum LightEffect { Static, Breath, Rainbow, LightOff, ColorCycle, StarrySky, Wave, Comet, Audio, InputReactive, Smart }
internal record LightPlan(LightEffect Mode, byte R, byte G, byte B, int Brightness, int Speed, int Master, float? Temperature);

internal sealed class MaxsunLighting : IDisposable
{
    private readonly SemaphoreSlim gate = new(1);
    private Process? worker;
    private volatile int outputLevel;
    public int OutputLevel => outputLevel;
    public LightPlan? Active { get; private set; }
    public bool Running => worker is { HasExited: false };

    public async Task SendAsync(LightPlan? plan, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(TimeSpan.FromSeconds(12));
            if (!Running)
            {
                Dispose();
                var info = new ProcessStartInfo(Environment.ProcessPath!, "--ene-render")
                {
                    UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardErrorEncoding = Encoding.UTF8, StandardInputEncoding = new UTF8Encoding(false),
                    CreateNoWindow = true, WorkingDirectory = AppContext.BaseDirectory
                };
                var child = Process.Start(info) ?? throw new IOException("无法启动灯效进程。");
                worker = child;
                child.OutputDataReceived += (_, line) =>
                {
                    if (worker == child && line.Data is { } data && data.StartsWith("Pulse:", StringComparison.Ordinal)
                        && int.TryParse(data.AsSpan(6), out int percent))
                        outputLevel = Math.Clamp(percent, 0, 100);
                };
                child.BeginOutputReadLine();
            }
            await worker!.StandardInput.WriteLineAsync(JsonSerializer.Serialize(plan).AsMemory(), deadline.Token);
            var answer = await worker.StandardError.ReadLineAsync(deadline.Token);
            if (answer != "OK") throw new IOException(answer ?? "灯效进程已停止，请重新检测。");
            if (plan != null) Active = plan;
        }
        catch { Dispose(); throw; }
        finally { gate.Release(); }
    }

    public void Dispose()
    {
        if (worker == null) return;
        try { if (!worker.HasExited) worker.StandardInput.Close(); } catch (IOException) { }
        var old = worker;
        worker = null;
        Active = null;
        _ = Task.Run(() =>
        {
            using (old)
            {
                try { if (!old.WaitForExit(2500)) old.Kill(); }
                catch (InvalidOperationException) { }
            }
        });
    }

    // Native calls stay on one MTA thread. EOF from the monitor ends rendering.
    public static int Render()
    {
        using var output = new StreamWriter(Console.OpenStandardError(), new UTF8Encoding(false)) { AutoFlush = true };
        try
        {
            using var feedback = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
            using var board = new EneBoard();
            board.Open();
            var frame = new uint[264];
            var clock = Stopwatch.StartNew();
            LightPlan? plan = null;
            int previous = -1;
            var read = Task.Run(input.ReadLine);
            using var meter = new OutputMeter();
            while (true)
            {
                bool animate = plan != null && plan.Mode is not (LightEffect.Static or LightEffect.LightOff or LightEffect.Smart);
                bool command = read.Wait(animate ? 50 : Timeout.Infinite);
                if (command)
                {
                    if (read.Result == null) break;
                    var next = JsonSerializer.Deserialize<LightPlan>(read.Result);
                    read = Task.Run(input.ReadLine);
                    if (next == null) { output.WriteLine("OK"); continue; }
                    if (next.Mode != plan?.Mode) clock.Restart();
                    plan = next;
                }
                double signal = Effects.Fill(frame, plan!, clock.Elapsed.TotalSeconds, meter);
                int percent = (int)Math.Round(signal * 100);
                bool reactive = plan!.Mode is LightEffect.Audio or LightEffect.InputReactive;
                if (command || !reactive || previous != percent)
                {
                    board.Send(frame);
                    if (reactive) feedback.WriteLine($"\nPulse:{percent}");
                    previous = percent;
                }
                if (command) output.WriteLine("OK");
            }
            return 0;
        }
        catch (Exception ex)
        {
            try { output.WriteLine(ex.Message); } catch (IOException) { }
            return 1;
        }
    }
}
