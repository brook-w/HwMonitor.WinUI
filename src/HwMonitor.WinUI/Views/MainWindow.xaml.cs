using LibreHardwareMonitor.Hardware;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Numerics;
using Microsoft.Graphics.Canvas.Geometry;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Windows.Graphics;
using Windows.UI;
using Application = Microsoft.UI.Xaml.Application;

namespace HwMonitor;

public sealed partial class MainWindow : Window
{
    private readonly Computer computer = new() { IsMotherboardEnabled = true, IsGpuEnabled = true, IsPsuEnabled = true, IsMemoryEnabled = true, IsStorageEnabled = true, IsCpuEnabled = true };
    private readonly CancellationTokenSource stop = new();
    private readonly (long Time, float Value)[] history = new (long, float)[61];
    private int next, count;
    private Snapshot? latest, displayed;
    private readonly TrayIcon tray;
    private readonly Color blue = Color.FromArgb(255, 36, 137, 229);
    private readonly CanvasStrokeStyle roundStroke = new() { StartCap = CanvasCapStyle.Round, EndCap = CanvasCapStyle.Round };
    private readonly SolidColorBrush hot = new(Color.FromArgb(65, 230, 60, 35));
    private readonly SolidColorBrush warm = new(Color.FromArgb(58, 245, 157, 23));
    private readonly SolidColorBrush[] cool = Enumerable.Range(15, 40)
        .Select(a => new SolidColorBrush(Color.FromArgb((byte)a, 24, 137, 230))).ToArray();
    private readonly SolidColorBrush track = new(Color.FromArgb(38, 117, 141, 165));
    private readonly List<TextBlock> coreValues = [];

    private readonly List<(TextBlock Rpm, TextBlock Duty, ProgressBar Bar)> fanValues = [];
    private long now;
    private volatile bool paused;
    private readonly FanController controller = new();
    private string layout = "";
    private readonly object fanGate = new();
    private IteBank? iteBank;
    private volatile bool suspended;
    private int powerGeneration;
    private int resumedGeneration;
    private bool bankWarning;
    private Microsoft.UI.Dispatching.DispatcherQueue? monitorQueue;

    private void OnPowerChanged(bool sleeping)
    {
        if (stop.IsCancellationRequested) return;
        lock (fanGate)
        {
            if (sleeping == suspended) return;
            suspended = sleeping;
            Interlocked.Increment(ref powerGeneration);
            if (sleeping)
            {
                PowerLog.Write("Suspend");
                if (iteBank == null || iteBank.Ensure(out _)) controller.Suspend();
                return;
            }
            PowerLog.Write("Resume");
            var plan = lighting.Active;
            if (plan != null && !lightBusy && !updatingTemperature)
            {
                lighting.Dispose();
                startupLight = plan;
            }
        }
    }

    private bool BankReady()
    {
        if (iteBank == null) return true;
        if (!iteBank.Ensure(out bool restored))
        {
            if (!bankWarning)
            {
                bankWarning = true;
                PowerLog.Write("IT8613E bank unavailable, blocking writes");
                monitorQueue!.TryEnqueue(() =>
                {
                    Status.Text = "正在重试主板连接";
                    Warning.Message = "主板寄存器组无法确认，读数可能已过期，已暂停写入。";
                    Warning.IsOpen = true;
                    ApplyFan.IsEnabled = false;
                });
            }
            return false;
        }
        if (restored || bankWarning)
        {
            PowerLog.Write($"IT8613E ready, bank reset={restored}");
            if (bankWarning) monitorQueue!.TryEnqueue(() =>
            {
                Warning.IsOpen = false;
                Warning.Message = "部分传感器不可用，请检查硬件驱动和访问权限。";
            });
            bankWarning = false;
        }
        return true;
    }

    internal void ShowMonitor() => tray.Restore();

    public MainWindow()
    {
        InitializeComponent();
        InitializeAppearance();
        Warning.Message = "部分传感器不可用，请检查硬件驱动和访问权限。";
        var iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "HwMonitor.ico");
        AppWindow.SetIcon(iconPath);
        tray = new TrayIcon(this, iconPath);
        tray.PowerChanged += OnPowerChanged;
        tray.Restored += () =>
        {
            if (latest != null) RefreshPage(latest);
        };
        Closed += (_, _) =>
        {
            lighting.Dispose();
            tray.Dispose();
            Gauge.RemoveFromVisualTree();
            Plot.RemoveFromVisualTree();
            Curve.RemoveFromVisualTree();
            roundStroke.Dispose();
        };
        Root.Loaded += Start;
    }

    private async void Start(object sender, RoutedEventArgs args)
    {
        Root.Loaded -= Start;
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        double scale = Root.XamlRoot.RasterizationScale;
        int w = Math.Min((int)(1240 * scale), area.Width);
        int h = Math.Min((int)(1110 * scale), area.Height);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
        try
        {
            var saved = AppliedSettings.Load();
            controller.Restore(saved.Fans);
            foreach (var (id, profile) in saved.Fans)
                drafts[id] = profile with { Temperatures = [.. profile.Temperatures], Duties = [.. profile.Duties] };
            startupLight = saved.Lighting;
        }
        catch (Exception ex) { ReportSettingsError($"未恢复配置：{ex.Message}"); }
        var task = SampleAsync();
        bool exiting = false;
        AppWindow.Closing += (_, e) =>
        {
            if (exiting) return;
            e.Cancel = true;
            if (!tray.Hide())
            {
                Sections.SelectedIndex = 2;
                ReportSettingsError("托盘图标无法加载，请检查 Windows 资源管理器。");
            }
        };
        tray.ExitRequested += async () =>
        {
            if (stop.IsCancellationRequested) return;
            stop.Cancel();
            await task;
            exiting = true;
            DispatcherQueue.TryEnqueue(Close);
        };
        InitializePages();
        await task;
    }

    private async Task SampleAsync()
    {
        try
        {
            var dispatcher = monitorQueue = DispatcherQueue;
            await Task.Run(async () =>
            {
                computer.Open();
                var io = computer.Hardware.Where(h => h.HardwareType == HardwareType.Motherboard &&
                    h.Name.Contains("Z890 Pacific", StringComparison.OrdinalIgnoreCase))
                    .SelectMany(h => h.SubHardware).FirstOrDefault(h => h.Name == "ITE IT8613E");
                if (io != null) iteBank = new IteBank(io);
                PowerLog.Write($"Sensors opened, Pacific bank check={iteBank != null}");
                long lastSample = Environment.TickCount64;
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1));
                do
                {
                    int generation = Volatile.Read(ref powerGeneration);
                    if (suspended) continue;
                    bool resumed = generation != resumedGeneration || Environment.TickCount64 - lastSample > 15000;
                    lastSample = Environment.TickCount64;
                    if (paused && !resumed) continue;
                    lock (fanGate)
                    {
                        if (suspended || generation != powerGeneration || !BankReady()) continue;
                        if (resumed)
                        {
                            controller.Suspend();
                            resumedGeneration = generation;
                            PowerLog.Write("Checking fresh readings before fan restore");
                        }
                    }
                    var snapshot = Snapshot.Read(computer);
                    snapshot.Fans.Sort((a, b) => FanChannel.Order(a.Index).CompareTo(FanChannel.Order(b.Index)));
                    FanState state;
                    lock (fanGate)
                    {
                        if (suspended || generation != powerGeneration || !BankReady()) continue;
                        state = controller.Update(computer, snapshot);
                        if (resumed) PowerLog.Write($"Resume CPU={snapshot.Package}, fans={snapshot.Fans.Count}, active={state.Targets.Count}");
                    }
                    dispatcher.TryEnqueue(() =>
                    {
                        if (stop.IsCancellationRequested || paused || generation != powerGeneration) return;
                        fanState = state;
                        Record(snapshot);
                        RefreshLighting(snapshot.Package);
                    });
                } while (await timer.WaitForNextTickAsync(stop.Token));
            });
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception ex)
        {
            PowerLog.Write($"Sampling failed: {ex}");
            Status.Text = "采集已停止";
            Pause.IsEnabled = false;
            FanPage.IsEnabled = ApplyFan.IsEnabled = false;
            Warning.Message = ex.Message;
            Warning.IsOpen = true;
        }
        finally
        {
            try
            {
                lock (fanGate)
                    if (iteBank == null || iteBank.Ensure(out _)) controller.Dispose();
            }
            finally { computer.Close(); }
        }
    }

    private void TogglePause(object sender, RoutedEventArgs args)
    {
        paused = !paused;
        PauseIcon.Glyph = paused ? "\uE768" : "\uE769";
        PauseText.Text = paused ? "继续刷新" : "暂停刷新";
        Status.Text = paused ? "已暂停" : "正在刷新";
        Dot.Opacity = paused ? .35 : 1;
    }

    private static TextBlock Text(string text, double size) => new()
    {
        Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center
    };

    private static void Add(Grid parent, FrameworkElement child, int column, int row = 0)
    {
        Grid.SetColumn(child, column);
        Grid.SetRow(child, row);
        parent.Children.Add(child);
    }

    private void CreateRows(Snapshot data)
    {
        Cores.Children.Clear();
        Cores.RowDefinitions.Clear();
        coreValues.Clear();
        for (int i = 0; i < data.Cores.Count; i++)
        {
            if (i % 8 == 0) Cores.RowDefinitions.Add(new RowDefinition());
            var label = data.Cores[i].Name.Replace("-Core #", "").Replace("Core #", "C");
            var title = Text(label, 12);
            title.Opacity = .7;
            var value = Text("", 17);
            value.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            coreValues.Add(value);
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Spacing = 2 };
            title.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(title);
            stack.Children.Add(value);
            Add(Cores, new Border { CornerRadius = new(7), Padding = new(0, 8, 0, 8), Child = stack }, i % 8, i / 8);
        }

        Fans.Children.Clear();
        fanValues.Clear();
        foreach (var fan in data.Fans)
        {
            var row = new Grid { Height = 32, ColumnSpacing = 16 };
            foreach (double weight in new[] { 1, 1, 1.3 })
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(weight, GridUnitType.Star) });
            var rpm = Text("", 16);
            rpm.HorizontalAlignment = HorizontalAlignment.Right;
            var duty = Text("", 13);
            duty.HorizontalAlignment = HorizontalAlignment.Right;
            var bar = new ProgressBar { Maximum = 100, VerticalAlignment = VerticalAlignment.Center };
            var meter = new Grid { ColumnSpacing = 4 };
            meter.ColumnDefinitions.Add(new ColumnDefinition());
            meter.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(42) });
            Add(meter, bar, 0);
            Add(meter, duty, 1);
            Add(row, Text(FanChannel.Name(fan.Index), 14), 0);
            Add(row, rpm, 1);
            Add(row, meter, 2);
            Fans.Children.Add(row);
            fanValues.Add((rpm, duty, bar));
        }

    }

    private static string Temp(double? value) => value.HasValue ? $"{value:0.#} °C" : "—";

    private static void SetText(TextBlock label, string value)
    {
        if (label.Text != value) label.Text = value;
    }

    private void Record(Snapshot snapshot)
    {
        latest = snapshot;
        now = Environment.TickCount64;
        if (snapshot.Package is float value)
        {
            history[next] = (now, value);
            next = (next + 1) % history.Length;
            count = Math.Min(count + 1, history.Length);
        }
        while (count > 0 && now - SampleAt(0).Time > 60000) count--;
        if (!tray.Hidden) RefreshPage(snapshot);
    }

    private (long Time, float Value) SampleAt(int index) =>
        history[(next - count + index + history.Length) % history.Length];

    private void ShowData(Snapshot data)
    {
        string key = string.Join(",", data.Cores.Concat(data.Temperatures).Select(t => t.Name))
            + "/" + string.Join(",", data.Fans.Select(f => f.Index));
        if (key != layout)
        {
            layout = key;
            CreateRows(data);
            displayed = null;
        }
        SetText(Device, $"{data.Cpu}     /     {data.Board}");
        ShowHardware(snapshot: data);
        if (!paused && Pause.IsEnabled) Status.Text = $"实时  {DateTime.Now:HH:mm:ss}";
        bool missing = data.Package is null || data.Chip.Length == 0;
        if (missing != Warning.IsOpen && Pause.IsEnabled) Warning.IsOpen = missing;
        if (displayed == null || displayed.Average != data.Average || displayed.Maximum != data.Maximum)
            CoreSummary.Text = $"平均  {Temp(data.Average)}      最高  {Temp(data.Maximum)}";
        for (int i = 0; i < data.Cores.Count; i++)
        {
            float? v = data.Cores[i].Value;
            if (displayed != null && displayed.Cores[i].Value == v) continue;
            coreValues[i].Text = v.HasValue ? $"{v:0}°" : "—";
            var tile = (Border)Cores.Children[i];
            tile.Background = v switch
            {
                null => track,
                >= 85 => hot,
                >= 65 => warm,
                _ => cool[(int)Math.Clamp(v.Value - 10, 15, 54) - 15]
            };
        }
        for (int i = 0; i < data.Fans.Count; i++)
        {
            var fan = data.Fans[i];
            var controls = fanValues[i];
            if (displayed == null || displayed.Fans[i].Rpm != fan.Rpm)
            {
                SetText(controls.Rpm, fan.Rpm?.ToString("0") ?? "—");
                controls.Rpm.Opacity = fan.Rpm > 0 ? 1 : .5;
            }
            if (fan.Index == FanChannel.Pump)
            {
                SetText(controls.Duty, "只读");
                controls.Bar.Visibility = Visibility.Collapsed;
                continue;
            }
            if (displayed != null && displayed.Fans[i].Duty == fan.Duty) continue;
            controls.Duty.Text = fan.Duty.HasValue ? $"{fan.Duty:0}%" : "—";
            controls.Bar.Value = Math.Clamp(fan.Duty ?? 0, 0, 100);
            controls.Bar.Visibility = fan.Duty.HasValue ? Visibility.Visible : Visibility.Collapsed;
        }
        if (displayed == null || displayed.Package != data.Package)
        {
            Package.Text = Temp(data.Package);
            Gauge.Invalidate();
        }
        displayed = data;
        double sum = 0, min = double.MaxValue, max = double.MinValue;
        for (int i = 0; i < count; i++)
        {
            float value = SampleAt(i).Value;
            sum += value;
            min = Math.Min(min, value);
            max = Math.Max(max, value);
        }
        SetText(High, Temp(count > 0 ? max : null));
        SetText(Low, Temp(count > 0 ? min : null));
        SetText(Mean, Temp(count > 0 ? sum / count : null));
        Plot.Invalidate();
    }

    private void DrawGauge(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var session = args.DrawingSession;
        var center = new Vector2(100, 104);
        const float start = 3 * MathF.PI / 4;
        const float sweep = 3 * MathF.PI / 2;

        void Arc(float fraction, Color color)
        {
            if (fraction <= 0) return;
            using var path = new CanvasPathBuilder(session);
            path.BeginFigure(center + 88 * new Vector2(MathF.Cos(start), MathF.Sin(start)));
            path.AddArc(center, 88, 88, start, sweep * fraction);
            path.EndFigure(CanvasFigureLoop.Open);
            using var geometry = CanvasGeometry.CreatePath(path);
            session.DrawGeometry(geometry, color, 13, roundStroke);
        }

        Arc(1, track.Color);
        if (latest?.Package is float temp) Arc(Math.Clamp(temp / 100, 0, 1), blue);
    }

    private void DrawPlot(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var session = args.DrawingSession;
        float width = (float)sender.ActualWidth;
        float height = (float)sender.ActualHeight;
        for (int i = 0; i <= 4; i++)
            session.DrawLine(0, height * i / 4, width, height * i / 4, track.Color, 1);

        Vector2 last = default;
        long previous = 0;
        for (int i = 0; i < count; i++)
        {
            var (time, value) = SampleAt(i);
            var point = new Vector2((width - 10) * (1 - (now - time) / 60000f) + 5,
                5 + (height - 10) * (1 - Math.Clamp(value / 100, 0, 1)));
            if (i > 0 && time - previous < 2400)
                session.DrawLine(last, point, blue, 2.5f, roundStroke);
            last = point;
            previous = time;
        }
        if (count != 0) session.FillCircle(last, 4.5f, blue);
    }
}
