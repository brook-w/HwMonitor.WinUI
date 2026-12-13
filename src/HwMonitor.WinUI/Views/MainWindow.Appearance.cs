using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.Win32;

using Windows.UI;

namespace HwMonitor;

public sealed partial class MainWindow
{
    private static readonly string[] EffectNames = ["单色","呼吸","彩虹","关灯","循环","星夜","波浪","流星","音乐","键闪","智能"];
    private static readonly (string Name, int Rgb)[] Presets =
    [
        ("红色", 0xFF1616), ("橙色", 0xFF7900), ("黄色", 0xFFDC00),
        ("绿色", 0x00FF40), ("青色", 0x00EBFF), ("蓝色", 0x0000FF),
        ("紫色", 0x9333FF), ("粉色", 0xFF43AD), ("暖白", 0xFFD8A0), ("白色", 0xFFFFFF)
    ];
    private LightEffect selectedEffect;
    private readonly List<Button> swatchButtons = [];
    private readonly SolidColorBrush selectedBorder = new(Microsoft.UI.Colors.DodgerBlue);
    private readonly SolidColorBrush normalBorder = new(Color.FromArgb(55, 132, 147, 166));

    private void ShowSignal()
    {
        bool active = lighting.Running && lighting.Active?.Mode == selectedEffect;
        int level = active ? lighting.OutputLevel : 0;
        SignalBar.Value = level;
        SignalValue.Text = active ? $"{level}%" : "—";
        SignalLabel.Text = !active ? "应用灯效后显示实时响应" :
            selectedEffect == LightEffect.Audio
                ? level == 0 ? "等待音频播放" : "音乐响应"
                : level == 0 ? "等待键鼠活动" : "键闪响应";
    }

    private void InitializeLighting()
    {
        var feedbackTimer = DispatcherQueue.CreateTimer();
        feedbackTimer.Interval = TimeSpan.FromMilliseconds(80);
        feedbackTimer.Tick += (_, _) =>
        {
            if (!tray.Hidden && Lighting.Visibility == Visibility.Visible && FeedbackRow.Visibility == Visibility.Visible)
                ShowSignal();
        };
        feedbackTimer.Start();
        Closed += (_, _) => feedbackTimer.Stop();
        masterLevel = Registry.GetValue(Key, "LightingBrightness", 100) is int valueSaved ? Math.Clamp(valueSaved, 0, 100) : 100;
        Master.Value = masterLevel;
        MasterValue.Text = $"{masterLevel}%";
        Master.ValueChanged += (_, e) => MasterValue.Text = $"{e.NewValue:F0}%";
        Speed.ValueChanged += (_, e) => SpeedLabel.Text = $"{e.NewValue:F0}%";
        Lighting.SizeChanged += (_, e) => LightContent.Width = Math.Max(690, e.NewSize.Width);
        foreach (var (name, value) in Presets)
        {
            Color color = Color.FromArgb(255, (byte)(value >> 16), (byte)(value >> 8), (byte)value);
            var stack = new StackPanel { Spacing = 8 };
            stack.Children.Add(new Ellipse { Width = 34, Height = 34, Fill = new SolidColorBrush(color),
                Stroke = normalBorder, StrokeThickness = 1 });
            stack.Children.Add(new TextBlock { Text = name, HorizontalAlignment = HorizontalAlignment.Center });
            var button = new Button { Content = stack, Tag = color, CornerRadius = new CornerRadius(10),
                HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(2, 10, 2, 10) };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(button, name);
            button.Click += (_, _) => Picker.Color = color;
            Grid.SetColumn(button, swatchButtons.Count);
            Swatches.ColumnDefinitions.Add(new ColumnDefinition());
            Swatches.Children.Add(button);
            swatchButtons.Add(button);
        }
        Picker.ColorChanged += (_, _) => PreviewLighting();
        Level.ValueChanged += (_, _) => PreviewLighting();
        PreviewLighting();
    }

    private void PickMode(object sender, RoutedEventArgs args)
    {
        selectedEffect = (LightEffect)int.Parse((string)((Button)sender).Tag);
        PreviewLighting();
    }

    private void PickLevel(object sender, RoutedEventArgs args) =>
        Level.Value = int.Parse((string)((Button)sender).Tag);

    private void Mark(Button button, bool selected)
    {
        button.BorderThickness = new Thickness(2);
        button.BorderBrush = selected ? selectedBorder : normalBorder;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetItemStatus(button, selected ? "已选中" : "");
    }

    private void PreviewLighting()
    {
        var color = Picker.Color;
        bool colored = UsesColor(selectedEffect);
        FeedbackRow.Visibility = selectedEffect is LightEffect.Audio or LightEffect.InputReactive
            ? Visibility.Visible : Visibility.Collapsed;
        if (FeedbackRow.Visibility == Visibility.Visible) ShowSignal();
        Motion.Visibility = selectedEffect is LightEffect.Static or LightEffect.LightOff or LightEffect.Audio or LightEffect.Smart
            ? Visibility.Collapsed : Visibility.Visible;
        bool off = selectedEffect == LightEffect.LightOff;
        PaletteCard.Visibility = colored ? Visibility.Visible : Visibility.Collapsed;
        LevelCard.Visibility = off ? Visibility.Collapsed : Visibility.Visible;
        Button[] modes = [Mode0, Mode1, Mode2, Mode3, Mode4, Mode5, Mode6, Mode7, Mode8, Mode9, Mode10];
        for (int i = 0; i < modes.Length; i++) Mark(modes[i], i == (int)selectedEffect);
        int match = swatchButtons.FindIndex(b => color.Equals((Color)b.Tag));
        foreach (var b in swatchButtons) Mark(b, color.Equals((Color)b.Tag));
        Mark(CustomColor, match < 0);
        foreach (var b in new[] { Level25, Level50, Level75, Level100 })
            Mark(b, Level.Value == int.Parse((string)b.Tag));
        Percent.Text = $"{Level.Value:F0}%";
        HexValue.Text = $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        PreviewDot.Fill = new SolidColorBrush(color);
        PreviewDot.Visibility = colored ? Visibility.Visible : Visibility.Collapsed;
        string shade = match < 0 ? HexValue.Text : Presets[match].Name;
        LightPreview.Text = "预览   ·   " + EffectNames[(int)selectedEffect]
            + (colored ? $"   ·   {shade}" : "") + (off ? "" : $"   ·   总亮度 {Level.Value * masterLevel / 100:F0}%")
            + (selectedEffect switch
            {
                LightEffect.Audio => "   ·   跟随所有播放设备",
                LightEffect.InputReactive => "   ·   按键或移动鼠标触发",
                LightEffect.Smart => "   ·   CPU 30–70°C 蓝至红",
                _ => ""
            });
    }

    private void InitializeAppearance()
    {
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(CaptionArea);
        var saved = Registry.GetValue(Key, "Theme", "Dark") as string;
        var active = saved switch { "Light" => LightTheme, "System" => SystemTheme, _ => DarkTheme };
        active.IsChecked = true;
        Root.ActualThemeChanged += (_, _) => DispatcherQueue.TryEnqueue(UpdateAppearance);
        Activated += (_, _) => UpdateAppearance();
        Root.RequestedTheme = active == SystemTheme ? ElementTheme.Default :
            active == LightTheme ? ElementTheme.Light : ElementTheme.Dark;
        UpdateAppearance();
        foreach (var button in new[] { LightTheme, DarkTheme, SystemTheme })
            button.Checked += (_, _) =>
            {
                var theme = button == SystemTheme ? ElementTheme.Default :
                    button == LightTheme ? ElementTheme.Light : ElementTheme.Dark;
                Root.RequestedTheme = theme;
                UpdateAppearance();
                try { Registry.SetValue(Key, "Theme", theme == ElementTheme.Default ? "System" : theme.ToString()); }
                catch (Exception ex) { ReportSettingsError(ex.Message); }
            };
    }

    private void UpdateAppearance()
    {
        bool dark = Root.RequestedTheme == ElementTheme.Dark ||
            (Root.RequestedTheme == ElementTheme.Default && Root.ActualTheme == ElementTheme.Dark);
        Root.Background = new SolidColorBrush(dark ? Microsoft.UI.Colors.Black : Color.FromArgb(255, 244, 246, 249));
        var title = AppWindow.TitleBar;
        title.PreferredTheme = dark ? Microsoft.UI.Windowing.TitleBarTheme.Dark : Microsoft.UI.Windowing.TitleBarTheme.Light;
        var text = dark ? Microsoft.UI.Colors.White : Microsoft.UI.Colors.Black;
        var muted = dark ? Color.FromArgb(255, 204, 210, 218) : Color.FromArgb(255, 67, 72, 80);
        var surface = dark ? Microsoft.UI.Colors.Black : Color.FromArgb(255, 244, 246, 249);
        title.BackgroundColor = title.InactiveBackgroundColor = surface;
        title.ButtonBackgroundColor = title.ButtonInactiveBackgroundColor = surface;
        title.ForegroundColor = title.ButtonForegroundColor = text;
        title.InactiveForegroundColor = title.ButtonInactiveForegroundColor = muted;
        title.ButtonHoverForegroundColor = title.ButtonPressedForegroundColor = text;
        title.ButtonHoverBackgroundColor = dark ? Color.FromArgb(255, 48, 48, 48) : Color.FromArgb(255, 224, 226, 230);
        title.ButtonPressedBackgroundColor = dark ? Color.FromArgb(255, 65, 65, 65) : Color.FromArgb(255, 209, 212, 216);
        Curve.Invalidate();
    }
}
