using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using System.Numerics;
using Windows.UI;

namespace HwMonitor;

public sealed partial class MainWindow
{
    private FanState fanState = new([], [], "", "");
    private readonly Dictionary<int, FanProfile> drafts = [];
    private FanProfile draft = FanProfile.Standard;
    private int channel;
    private int point = 2;
    private bool syncing;
    private bool dragging;
    private int[] channelIds = [];
    private bool openEditor = Environment.GetCommandLineArgs().Contains("--fans");
    private string lastMessage = "";
    private bool Editing => Editor.Visibility == Visibility.Visible;

    private void SwitchPage(object sender, RoutedEventArgs args)
    {
        if (paused) TogglePause(sender, args);
        bool open = !Editing;
        Overview.Visibility = open ? Visibility.Collapsed : Visibility.Visible;
        Editor.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        PageLabel.Text = open ? "返回监控" : "风扇调速";
        PageIcon.Glyph = open ? "\uE72B" : "\uE9E9";
        if (latest != null) RefreshPage(latest);
    }

    private void RefreshPage(Snapshot snapshot)
    {
        FanPage.IsEnabled = true;
        if (openEditor)
        {
            openEditor = false;
            Overview.Visibility = Visibility.Collapsed;
            Editor.Visibility = Visibility.Visible;
            PageLabel.Text = "返回监控";
            PageIcon.Glyph = "\uE72B";
        }
        Pause.IsEnabled = !Editing && fanState.Targets.Count == 0 && !controller.Busy;
        if (!Editing)
        {
            ShowData(snapshot);
            if (fanState.Targets.Count > 0)
                Status.Text = $"调速中 · {fanState.Targets.Count} 个通道   {DateTime.Now:HH:mm:ss}";
            if (fanState.Message.Contains("异常") || fanState.Message.Contains("冲突") || fanState.Message.Contains("未应用"))
            {
                Warning.Message = fanState.Message;
                Warning.IsOpen = true;
            }
            return;
        }

        SetText(Device, $"{snapshot.Cpu}     /     {snapshot.Board}");
        Warning.IsOpen = false;
        Status.Text = $"实时  {DateTime.Now:HH:mm:ss}";
        if (PointPicker.Items.Count == 0)
        {
            for (int i = 1; i <= 6; i++) PointPicker.Items.Add($"节点 {i}");
        }
        if (!channelIds.SequenceEqual(snapshot.Fans.Select(f => f.Index)))
        {
            channelIds = snapshot.Fans.Select(f => f.Index).ToArray();
            ChannelButtons.Children.Clear();
            foreach (int id in channelIds)
            {
                var button = new Button
                {
                    Content = FanChannel.Name(id), Tag = id, MinWidth = 70, Height = 32,
                    Padding = new Thickness(13, 3, 13, 4), CornerRadius = new CornerRadius(7)
                };
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(button, $"FanChannel{id}");
                button.Click += (_, _) => PickChannel(id);
                ChannelButtons.Children.Add(button);
            }
            PickChannel(channelIds.Contains(channel) ? channel : channelIds.FirstOrDefault());
        }
        if (lastMessage != fanState.Message)
        {
            ActionMessage.Text = lastMessage = fanState.Message;
        }
        UpdateFeedback();
    }

    private void UpdateFeedback()
    {
        var fan = latest?.Fans.Find(f => f.Index == channel);
        if (channel == FanChannel.Pump)
        {
            Conflict.IsOpen = false;
            ApplyFan.IsEnabled = SaveFan.IsEnabled = ReleaseOne.IsEnabled = ReleaseAll.IsEnabled = false;
            Feedback.Text = $"{fan?.Rpm?.ToString("0") ?? "—"} RPM";
            ActiveSummary.Text = "只读 · 由龙神 III 控制器调速";
            return;
        }
        string reason = fanState.Conflict;
        if (!fanState.Channels.Contains(channel)) reason = "此通道只提供转速信息。";
        else if (fan?.Rpm is not > 0 && !fanState.Targets.ContainsKey(channel)) reason = "当前通道没有有效的转速反馈，暂时无法接管。";
        Conflict.Message = reason;
        Conflict.IsOpen = reason.Length > 0;
        ApplyFan.IsEnabled = reason.Length == 0 && fan != null && !stop.IsCancellationRequested;
        SaveFan.IsEnabled = fan != null;
        ReleaseOne.IsEnabled = fanState.Targets.ContainsKey(channel);
        ReleaseAll.IsEnabled = fanState.Targets.Count > 0;
        ActiveSummary.Text = fanState.Targets.Count == 0 ? "当前由外部程序或主板管理" :
            "本程序目标  " + string.Join("   ", fanState.Targets.Select(p => $"{FanChannel.Name(p.Key)} · {p.Value}%"));
        if (channel == FanChannel.Cpu && fanState.Targets.GetValueOrDefault(channel, -1) == 0)
            ActiveSummary.Text += fan?.Rpm switch
            {
                > 0 => "    ·    已请求停转，仍有转速反馈",
                0 => "    ·    集线盒反馈 0 RPM",
                _ => "    ·    等待测速"
            };
        Feedback.Text = $"{fan?.Rpm?.ToString("0") ?? "—"} RPM    /    PWM {fan?.Duty?.ToString("0'%'") ?? "—"}";
        Preview();
    }

    private void PickChannel(int id)
    {
        dragging = false;
        channel = id;
        foreach (Button button in ChannelButtons.Children)
        {
            bool selected = (int)button.Tag == id;
            Mark(button, selected);
        }
        bool pump = id == FanChannel.Pump;
        PumpInfo.Visibility = pump ? Visibility.Visible : Visibility.Collapsed;
        FanSettings.Visibility = ReleaseOne.Visibility = ReleaseAll.Visibility =
            pump || id == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (pump || id == 0) { UpdateFeedback(); return; }
        ActionMessage.Text = "保存仅记录草稿。应用后自动恢复，释放后取消自动恢复。";
        if (!drafts.TryGetValue(channel, out var profile))
        {
            try { profile = FanProfile.Load(channel); }
            catch (Exception ex)
            {
                profile = FanProfile.Standard.ForChannel(channel);
                ActionMessage.Text = $"方案读取失败，已加载默认值。{ex.Message}";
            }
        }
        draft = drafts[channel] = profile;
        SyncEditor();
        UpdateFeedback();
    }

    private void SyncEditor()
    {
        syncing = true;
        bool cpu = channel == FanChannel.Cpu;
        StopOptions.Visibility = cpu ? Visibility.Visible : Visibility.Collapsed;
        FanStop.IsOn = cpu && draft.FanStop;
        DutyHint.Text = cpu ? "最低 1% · 60°C 起至少 20% · 90°C 全速。集线盒可能限制最低转速。"
            : "最低 30% · 达到 75°C 强制全速。";
        Mode.SelectedIndex = draft.Manual ? 1 : 0;
        PointPanel.Visibility = draft.Manual ? Visibility.Collapsed : Visibility.Visible;
        PointPicker.SelectedIndex = point;
        Temperature.IsEnabled = point is > 0 and < 5;
        Temperature.Minimum = 20;
        Temperature.Maximum = draft.Temperatures[^1];
        if (Temperature.IsEnabled)
        {
            Temperature.Minimum = draft.Temperatures[point - 1] + 1;
            Temperature.Maximum = draft.Temperatures[point + 1] - 1;
        }
        Temperature.Value = draft.Temperatures[point];
        TemperatureLabel.Text = $"节点温度    {Temperature.Value} °C";
        Duty.Maximum = 100;
        Duty.Minimum = cpu ? 1 : 30;
        Duty.IsEnabled = draft.Manual || point != 5;
        if (!draft.Manual)
        {
            if (point > 0) Duty.Minimum = draft.Duties[point - 1];
            if (point < 5) Duty.Maximum = draft.Duties[point + 1];
        }
        Duty.Value = draft.Manual ? draft.FixedDuty : draft.Duties[point];
        DutyLabel.Text = $"目标占空比    {Duty.Value}%";
        syncing = false;
        Preview();
    }

    private void ChangeStop(object sender, RoutedEventArgs args)
    {
        if (syncing || channel != FanChannel.Cpu) return;
        draft = drafts[channel] = draft with { FanStop = FanStop.IsOn };
        ChangedDraft();
    }

    private void Preview()
    {
        if (latest?.Package is float temp)
        {
            int target = draft.Target(temp);
            if (channel == FanChannel.Cpu && temp >= 60) target = Math.Max(target, 20);
            string preview = draft.FanStop && temp < 60 && (temp < 55 || fanState.Targets.GetValueOrDefault(channel, -1) == 0)
                ? "低温区 · 目标 0%" : $"预览 {target}%";
            PreviewText.Text = $"CPU {Temp(temp)}    →    {preview}";
        }
        else PreviewText.Text = "等待 CPU 温度";
        Curve.Invalidate();
    }

    private void ChangeMode(object sender, SelectionChangedEventArgs args)
    {
        if (syncing || channel == 0) return;
        draft = drafts[channel] = draft with { Manual = Mode.SelectedIndex == 1 };
        ChangedDraft();
    }

    private void SelectPoint(object sender, SelectionChangedEventArgs args)
    {
        if (syncing || PointPicker.SelectedIndex < 0) return;
        point = PointPicker.SelectedIndex;
        SyncEditor();
    }

    private void EditValue(object sender, RangeBaseValueChangedEventArgs args)
    {
        if (syncing || channel == 0) return;
        if (draft.Manual) draft = drafts[channel] = draft with { FixedDuty = (int)Duty.Value };
        else
        {
            draft.Temperatures[point] = (int)Temperature.Value;
            draft.Duties[point] = (int)Duty.Value;
        }
        ChangedDraft();
    }

    private void ChangedDraft()
    {
        ActionMessage.Text = "草稿已修改，点击应用后生效。";
        SyncEditor();
    }

    private void ResetDraft(object sender, RoutedEventArgs args)
    {
        draft = drafts[channel] = FanProfile.Standard.ForChannel(channel);
        point = 2;
        ChangedDraft();
    }

    private void SaveDraft(object sender, RoutedEventArgs args)
    {
        try
        {
            draft.Save(channel);
            ActionMessage.Text = $"已保存 {FanChannel.Name(channel)} 草稿。应用后下次启动会自动恢复。";
        }
        catch (Exception ex) { ActionMessage.Text = ex.Message; }
    }

    private void ApplyDraft(object sender, RoutedEventArgs args)
    {
        if (channel == FanChannel.Pump || !draft.ValidFor(channel) || !ApplyFan.IsEnabled) return;
        Submit(channel, draft);
    }

    private void ReleaseFan(object sender, RoutedEventArgs args) =>
        Submit(ReferenceEquals(sender, ReleaseAll) ? 0 : channel, null);

    private void Submit(int id, FanProfile? profile)
    {
        controller.Submit(id, profile);
        ActionMessage.Text = "正在等待硬件采样…";
        lastMessage = "";
        Pause.IsEnabled = false;
    }

    private float AxisMax => draft.Temperatures[^1] == 90 ? 100 : 80;
    private float PlotWidth => Math.Max(1, (float)Curve.ActualWidth - 68);
    private float PlotHeight => Math.Max(1, (float)Curve.ActualHeight - 46);
    private Vector2 Position(float t, float duty) =>
        new(40 + (t - 20) / (AxisMax - 20) * PlotWidth, 16 + (100 - duty) / 100 * PlotHeight);

    private void DrawCurve(CanvasControl sender, CanvasDrawEventArgs args)
    {
        var ds = args.DrawingSession;
        var ink = Root.ActualTheme == ElementTheme.Dark ? Color.FromArgb(255, 196, 210, 228)
            : Color.FromArgb(255, 78, 92, 113);
        for (int y = 0; y <= 100; y += 20)
        {
            var left = Position(20, y);
            ds.DrawLine(left, Position(AxisMax, y), track.Color);
            ds.DrawText(y.ToString(), 3, left.Y - 9, ink);
        }
        for (int x = 20; x <= AxisMax; x += 10)
        {
            var bottom = Position(x, 0);
            ds.DrawLine(bottom, Position(x, 100), track.Color);
            ds.DrawText(x.ToString(), bottom.X - 10, bottom.Y + 6, ink);
        }
        if (draft.Manual)
        {
            ds.DrawLine(Position(20, draft.FixedDuty), Position(draft.Temperatures[^1], draft.FixedDuty), blue, 3);
            ds.DrawLine(Position(draft.Temperatures[^1], draft.FixedDuty), Position(draft.Temperatures[^1], 100), blue, 3);
        }
        else
        {
            for (int i = 0; i < draft.Duties.Length; i++)
            {
                var p = Position(draft.Temperatures[i], draft.Duties[i]);
                if (i > 0) ds.DrawLine(Position(draft.Temperatures[i-1], draft.Duties[i-1]), p, blue, 3);
                ds.FillCircle(p, i == point ? 8 : 5, blue);
                if (i == point) ds.DrawCircle(p, 11, blue, 1);
            }
        }
        ds.DrawLine(Position(draft.Temperatures[^1], 100), Position(AxisMax, 100), blue, 3);
        if (latest?.Package is float temp)
        {
            var p = Position(Math.Clamp(temp, 20, AxisMax), fanState.Targets.GetValueOrDefault(channel, draft.Target(temp)));
            ds.DrawLine(p, new Vector2(p.X, Position(20, 0).Y), ink, 1);
            ds.FillCircle(p, 5, Color.FromArgb(255, 0, 176, 125));
        }
    }

    private void StartDrag(object sender, PointerRoutedEventArgs args)
    {
        if (channel == FanChannel.Pump || draft.Manual) return;
        var pos = args.GetCurrentPoint(Curve).Position;
        var hit = new Vector2((float)pos.X, (float)pos.Y);
        for (int i = 0; i < 6; i++)
        {
            if (Vector2.Distance(hit, Position(draft.Temperatures[i], draft.Duties[i])) > 16) continue;
            point = i;
            SyncEditor();
            dragging = Curve.CapturePointer(args.Pointer);
            args.Handled = true;
            break;
        }
    }

    private void DragPoint(object sender, PointerRoutedEventArgs args)
    {
        if (!dragging) return;
        var pos = args.GetCurrentPoint(Curve).Position;
        if (Temperature.IsEnabled)
            Temperature.Value = Math.Clamp(Math.Round(20 + (pos.X - 40) * (AxisMax - 20) / PlotWidth), Temperature.Minimum, Temperature.Maximum);
        if (Duty.IsEnabled)
            Duty.Value = Math.Clamp(Math.Round(100 - (pos.Y - 16) * 100 / PlotHeight), Duty.Minimum, Duty.Maximum);
    }

    private void EndDrag(object sender, PointerRoutedEventArgs args)
    {
        if (!dragging) return;
        dragging = false;
        Curve.ReleasePointerCapture(args.Pointer);
    }
}
