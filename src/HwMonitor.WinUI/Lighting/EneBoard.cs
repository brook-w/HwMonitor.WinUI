using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Xml.Linq;

namespace HwMonitor;

// Private x64 ENE ABI. Only these two locally validated builds are supported.
internal sealed class EneBoard : IDisposable
{
    private delegate int ClassObject(in Guid cls, in Guid iid, out nint factory);
    private delegate int Create(nint self, nint outer, in Guid iid, out nint hal);
    private delegate int Enumerate(nint self, nint items, ref int count);
    private delegate int GetXml(nint self, out nint xml);
    private delegate int SetFrame(nint self, int mode, [In] uint[] colors, int length);
    private nint factory, hal, device;
    private SetFrame? write;

    private static T Method<T>(nint self, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(self), slot * IntPtr.Size));

    private static void Check(int code)
    {
        if (code != 0) throw new IOException($"ENE 返回 0x{code:X8}，请检查设备连接。");
    }

    private static string Verify(string file, string hash)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "LocalEne", file);
        if (!File.Exists(path) || Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))) != hash)
            throw new IOException($"本地灯控组件 {file} 缺失或版本不匹配。");
        return path;
    }

    public void Open()
    {
        string sdk = Verify("SK_64.dll", "D60FC0DE78CAE289B9A157A6D7177266BD338B47084C3AAD36EDB2B573549EA1");
        string dll = Verify("AacHal_x64.dll", "6AE18A6D75410A7826E92992FA74D9B4824FDC78D1E6C624372EFBCABCD246A5");
        // Keep both libraries loaded until the isolated renderer process exits.
        NativeLibrary.Load(sdk);
        nint module = NativeLibrary.Load(dll);
        var get = Marshal.GetDelegateForFunctionPointer<ClassObject>(NativeLibrary.GetExport(module, "DllGetClassObject"));
        Check(get(new Guid("9d590787-6015-445d-9076-30b360cdf24b"), new Guid("00000001-0000-0000-c000-000000000046"), out factory));
        Check(Method<Create>(factory, 3)(factory, 0, new Guid("66238451-ea6d-408d-920c-f096ac8b8712"), out hal));
        var enumerate = Method<Enumerate>(hal, 3);
        int count = 0;
        Check(enumerate(hal, 0, ref count));
        if (count != 1) throw new IOException("未找到唯一的 ENE 主板，请检查 Sync2 是否占用了设备。");
        var slot = Marshal.AllocHGlobal(IntPtr.Size);
        try
        {
            Check(enumerate(hal, slot, ref count));
            device = Marshal.ReadIntPtr(slot);
        }
        finally { Marshal.FreeHGlobal(slot); }
        Check(Method<GetXml>(device, 3)(device, out var xml));
        string description;
        try { description = Marshal.PtrToStringBSTR(xml); }
        finally { Marshal.FreeBSTR(xml); }
        var board = XElement.Parse(description).Element("device");
        if ((string?)board?.Element("name") != "MAXSUN MOTHERBOARD LED ENE" ||
            (int?)board.Element("layout")?.Element("led_count") != 264 ||
            (int?)board.Element("supported_effect")?.Element("effect")?.Element("id") != 0)
            throw new IOException("灯控设备与已验证的 264 灯位主板不匹配。");
        write = Method<SetFrame>(device, 4);
    }

    public void Send(uint[] frame)
    {
        if (frame.Length != 264) throw new ArgumentException(nameof(frame));
        Check(write!(device, 0, frame, frame.Length));
    }

    public void Dispose()
    {
        if (device != 0) Marshal.Release(device);
        if (hal != 0) Marshal.Release(hal);
        if (factory != 0) Marshal.Release(factory);
        device = hal = factory = 0;
    }
}
