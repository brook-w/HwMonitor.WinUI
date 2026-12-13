using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Win32;
using System.Security.Principal;

namespace HwMonitor;

public sealed partial class MainWindow
{
    private const string Key = @"HKEY_CURRENT_USER\Software\HwMonitor";
    private bool changing, lightBusy;

    private void InitializePages()
    {
        InitializeLighting();
        Sections.SelectedIndex = Environment.GetCommandLineArgs().Contains("--rgb") ? 1 : 0;
        try
        {
            tray.MinimizeToTray = Minimize.IsOn = Registry.GetValue(Key, "MinimizeToTray", 1) is not 0;
            Startup.IsOn = LoginTask.Configure(null);
        }
        catch (Exception e) { ReportSettingsError(e.Message); }
        Minimize.Toggled += ChangeSetting;
        Startup.Toggled += ChangeSetting;
    }

    private void ReportSettingsError(string message)
    {
        SettingsError.Message = message;
        SettingsError.IsOpen = true;
    }

    private void ChangeSetting(object sender, RoutedEventArgs args)
    {
        if (changing) return;
        var toggle = (ToggleSwitch)sender;
        changing = true;
        try
        {
            SettingsError.IsOpen = false;
            if (toggle == Startup) LoginTask.Configure(toggle.IsOn);
            else
            {
                Registry.SetValue(Key, "MinimizeToTray", toggle.IsOn ? 1 : 0);
                tray.MinimizeToTray = toggle.IsOn;
            }
        }
        catch (Exception e)
        {
            toggle.IsOn = !toggle.IsOn;
            ReportSettingsError(e.Message);
        }
        finally { changing = false; }
    }

    private void Navigate(object sender, SelectionChangedEventArgs args)
    {
        int page = Sections.SelectedIndex;
        if (page < 0) return;
        TemperaturePage.Visibility = page == 0 ? Visibility.Visible : Visibility.Collapsed;
        Lighting.Visibility = page == 1 ? Visibility.Visible : Visibility.Collapsed;
        Preferences.Visibility = page == 2 ? Visibility.Visible : Visibility.Collapsed;
        if (page == 1) DetectLighting(sender, args);
        if (page == 0 && latest != null) RefreshPage(latest);
    }

    private readonly MaxsunLighting lighting = new();
    private int masterLevel = 100;
    private bool updatingTemperature;
    private LightPlan? startupLight;
    private static bool UsesColor(LightEffect mode) => mode is not
        (LightEffect.Rainbow or LightEffect.ColorCycle or LightEffect.Smart or LightEffect.LightOff);

    private async void RefreshLighting(float? temperature)
    {
        if (lightBusy || updatingTemperature) return;
        if (startupLight is { } saved && (saved.Mode != LightEffect.Smart || temperature != null))
        {
            startupLight = null;
            selectedEffect = saved.Mode;
            Picker.Color = Windows.UI.Color.FromArgb(255, saved.R, saved.G, saved.B);
            Master.Value = masterLevel = saved.Master;
            Level.Value = saved.Brightness;
            Speed.Value = saved.Speed;
            PreviewLighting();
            await LightingOperation(true);
            return;
        }
        if (lighting.Active is not { } plan) return;
        if (!lighting.Running)
        {
            LightStatus.Text = "灯效进程已停止，请重新应用。";
            lighting.Dispose();
            return;
        }
        if (plan.Mode != LightEffect.Smart || temperature == null || temperature == plan.Temperature) return;
        updatingTemperature = true;
        try { await lighting.SendAsync(plan with { Temperature = temperature }, stop.Token); }
        catch (Exception ex) { LightStatus.Text = ex.Message; }
        finally { updatingTemperature = false; }
    }

    private async void SetMaster(object sender, RoutedEventArgs args)
    {
        if (lightBusy) return;
        lightBusy = true;
        ApplyMaster.IsEnabled = ApplyLight.IsEnabled = Detect.IsEnabled = Master.IsEnabled = false;
        try
        {
            int target = (int)Master.Value;
            if (lighting.Active is { } plan)
                await lighting.SendAsync(plan with { Master = target }, stop.Token);
            if (lighting.Active != null) AppliedSettings.UpdateLighting(lighting.Active);
            masterLevel = target;
            PreviewLighting();
            Registry.SetValue(Key, "LightingBrightness", target);
            MasterStatus.Text = lighting.Active == null ? "已保存，下一次应用灯效时生效。" : "已应用并保存。";
        }
        catch (Exception ex) { MasterStatus.Text = ex.Message; }
        finally
        {
            lightBusy = false;
            ApplyMaster.IsEnabled = ApplyLight.IsEnabled = Detect.IsEnabled = Master.IsEnabled = true;
        }
    }

    private async void DetectLighting(object sender, RoutedEventArgs args) => await LightingOperation(false);
    private async void ApplyLighting(object sender, RoutedEventArgs args) => await LightingOperation(true);

    private async Task LightingOperation(bool apply)
    {
        if (lightBusy) return;
        lightBusy = true;
        ApplyMaster.IsEnabled = Detect.IsEnabled = ApplyLight.IsEnabled = LightChoices.IsHitTestVisible = false;
        LightStatus.Text = apply ? "正在应用…" : "正在连接本地主板…";
        try
        {
            if (apply)
            {
                var rgb = Picker.Color;
                var effect = selectedEffect;
                int brightness = (int)Level.Value;
                if (effect == LightEffect.Smart && (latest?.Package == null || paused))
                    throw new InvalidOperationException("请先恢复 CPU 温度采集。");
                await lighting.SendAsync(new LightPlan(effect, rgb.R, rgb.G, rgb.B, brightness, (int)Speed.Value, masterLevel, latest?.Package), stop.Token);
                startupLight = null;
                AppliedSettings.UpdateLighting(lighting.Active!);
                string color = UsesColor(effect) ? $"   #{rgb.R:X2}{rgb.G:X2}{rgb.B:X2}" : "";
                string level = effect == LightEffect.LightOff ? "" : $"   {brightness}%";
                LightStatus.Text = $"主板直连 · 已应用 · {EffectNames[(int)effect]}{color}{level}";
            }
            else
            {
                await lighting.SendAsync(null, stop.Token);
                LightStatus.Text = lighting.Active is { } current
                    ? $"主板直连 · 已应用 · {EffectNames[(int)current.Mode]}   {current.Brightness}%"
                    : "主板直连 · 264 个逻辑灯位";
            }
        }
        catch (OperationCanceledException) { LightStatus.Text = "主板响应超时，请重新检测。"; }
        catch (Exception e) { LightStatus.Text = e.Message; }
        finally
        {
            lightBusy = false;
            ApplyMaster.IsEnabled = Detect.IsEnabled = ApplyLight.IsEnabled = LightChoices.IsHitTestVisible = true;
        }
    }
}

// Elevated, interactive login for this user only. The default task time limit is 72 hours.
internal static class LoginTask
{
    public static bool Configure(bool? enable)
    {
        using var identity = WindowsIdentity.GetCurrent();
        string sid = identity.User!.Value;
        string name = "HwMonitor.Login." + sid;
        dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
        scheduler.Connect();
        dynamic folder = scheduler.GetFolder(@"\");
        dynamic? current = null;
        try { current = folder.GetTask(name); }
        catch (Exception e) when (e.HResult == unchecked((int)0x80070002)) { }
        if (enable == null) return current != null && current!.Enabled;
        if (!enable.Value)
        {
            if (current != null) folder.DeleteTask(name, 0);
            return false;
        }
        dynamic task = scheduler.NewTask(0);
        task.Principal.UserId = sid;
        task.Principal.LogonType = 3;
        task.Principal.RunLevel = 1;
        task.Settings.ExecutionTimeLimit = "PT0S";
        task.Settings.DisallowStartIfOnBatteries = false;
        task.Settings.StopIfGoingOnBatteries = false;
        task.Settings.MultipleInstances = 2;
        task.Triggers.Create(9).UserId = sid;
        dynamic action = task.Actions.Create(0);
        action.Path = Environment.ProcessPath!;
        action.WorkingDirectory = System.IO.Path.GetDirectoryName(Environment.ProcessPath!)!;
        folder.RegisterTaskDefinition(name, task, 6, sid, null, 3);
        return true;
    }
}
