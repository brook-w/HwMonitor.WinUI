namespace HwMonitor;

internal static class PowerLog
{
    private static readonly object Gate = new();
    public static void Write(string message)
    {
        try
        {
            lock (Gate)
            {
                var dir = Directory.CreateDirectory(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HwMonitor"));
                var file = Path.Combine(dir.FullName, "power.log");
                if (File.Exists(file) && new FileInfo(file).Length > 256 * 1024)
                    File.Move(file, file + ".old", true);
                File.AppendAllText(file, $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}");
            }
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
    }
}
