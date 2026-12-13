using System.Security.Principal;

namespace HwMonitor;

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
