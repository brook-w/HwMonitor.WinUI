using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Text;

namespace HwMonitor;

public sealed partial class MainWindow
{
    private readonly List<TextBlock> hardwareValues = [];
    private string hardwareLayout = "";

    private sealed record CardRow(string Icon, string Title, string Subtitle)
    {
        public List<(string Label, string Value)> Items { get; } = [];
        public void Metric(string label, float? value, string unit, string format = "0.#")
        {
            if (value is >= 0) Items.Add((label, value.Value.ToString(format) + unit));
        }
    }

    private void ShowHardware(Snapshot snapshot)
    {
        var s = snapshot;
        List<CardRow> rows = [];
        CardRow Row(string icon, string title, string subtitle)
        {
            var row = new CardRow(icon, title, subtitle);
            rows.Add(row);
            return row;
        }
        var cpu = Row("\uE950", "CPU", "封装功耗已包含核心");
        cpu.Metric("封装功耗", s.CpuPower, " W");
        cpu.Metric("核心功耗", s.CorePower, " W");
        cpu.Metric("总负载", s.CpuLoad, "%", "0");
        cpu.Metric("核心电压", s.CpuVoltage, " V", "0.000");
        cpu.Metric("封装温度", s.Package, " °C");

        var gpu = Row("\uE7F4", "显卡", s.Gpu.Replace("NVIDIA GeForce ", ""));
        gpu.Metric("核心温度", s.GpuCore, " °C");
        gpu.Metric("热点温度", s.GpuHotSpot, " °C");
        gpu.Metric("显存温度", s.GpuMemory, " °C");
        gpu.Metric("功耗", s.GpuPower, " W");
        gpu.Metric("负载", s.GpuLoad, "%", "0");
        gpu.Metric("风扇 1", s.GpuFan, " RPM", "0");
        gpu.Metric("核心电压", s.GpuVoltage, " V", "0.000");

        var board = Row("\uE977", "主板", s.Chip);
        foreach (var t in s.Temperatures)
            board.Metric(t.Name.Replace("Temperature #", "探头 "), t.Value, " °C");
        board.Metric("主板功耗", s.BoardPower, " W");
        board.Metric("电源输出", s.PsuPower, " W");
        var raw = Row("\uE945", "主板电压", "原始通道 · 未标定");
        foreach (var v in s.Voltages)
        {
            if (v.Name.StartsWith("Voltage #"))
                raw.Metric(v.Name.Replace("Voltage #", "通道 "), v.Value, " V", "0.000");
            else
                board.Metric(v.Name switch { "+3V Standby" => "3V 待机", "CMOS Battery" => "CMOS 电池", _ => v.Name },
                    v.Value, " V", "0.000");
        }

        var ram = Row("\uE964", "内存", "物理内存");
        foreach (var dimm in s.Dimms)
            ram.Metric(dimm.Name.Replace("#", ""), dimm.Value, " °C", "0.##");
        ram.Metric("使用率", s.RamLoad, "%");
        ram.Metric("已用", s.RamUsed, " GB");
        ram.Metric("可用", s.RamAvailable, " GB");

        foreach (var d in s.Drives)
        {
            var disk = Row("\uEDA2", "硬盘", d.Name);
            disk.Metric("温度", d.Temperature, " °C");
            disk.Metric("剩余寿命", d.Life, "%");
            disk.Metric("活动时间", d.Load, "%");
            disk.Metric("空间占用", d.Used, "%");
            disk.Metric("累计写入", d.Written, " GB", "0");
            disk.Metric("通电时间", d.Hours, " h", "0");
            disk.Metric("功耗", d.Power, " W");
        }
        rows.RemoveAll(r => r.Items.Count == 0);
        var key = string.Join("|", rows.Select(r => r.Title + r.Subtitle + string.Join(",", r.Items.Select(i => i.Label))));
        if (hardwareLayout != key)
        {
            hardwareValues.Clear();
            HardwareCards.Children.Clear();
            int columns = Math.Max(7, rows.Select(r => r.Items.Count).DefaultIfEmpty().Max());
            foreach (var row in rows) AddHardwareRow(row, columns);
            hardwareLayout = key;
        }
        int index = 0;
        foreach (var row in rows)
            foreach (var item in row.Items)
                SetText(hardwareValues[index++], item.Value);
    }

    private void AddHardwareRow(CardRow row, int columns)
    {
        var grid = new Grid { ColumnSpacing = 6 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(165) });
        for (int i = 0; i < columns; i++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = 92 });
        var left = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        var header = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        header.Children.Add(new FontIcon { Glyph = row.Icon, FontSize = 16, Foreground = new SolidColorBrush(blue) });
        var title = Text(row.Title, 16);
        title.FontWeight = FontWeights.SemiBold;
        header.Children.Add(title);
        left.Children.Add(header);
        var subtitle = Text(row.Subtitle, 12);
        subtitle.Opacity = .7;
        subtitle.TextTrimming = TextTrimming.CharacterEllipsis;
        left.Children.Add(subtitle);
        Add(grid, left, 0);
        int col = 0;
        foreach (var item in row.Items)
        {
            var stack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            var label = Text(item.Label, 12);
            label.Opacity = .7;
            var value = Text(item.Value, 16);
            value.FontWeight = FontWeights.SemiBold;
            hardwareValues.Add(value);
            stack.Children.Add(label);
            stack.Children.Add(value);
            Add(grid, stack, ++col);
        }
        HardwareCards.Children.Add(new Border { Style = (Style)ShellGrid.Resources["Card"],
            Padding = new Thickness(20, 9, 14, 9), Child = grid });
    }
}
