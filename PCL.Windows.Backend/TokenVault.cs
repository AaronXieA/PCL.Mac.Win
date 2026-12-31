using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Pcl.Windows.Backend;

internal static class TokenVault
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public int Size; public IntPtr Data; }
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref Blob input, string? description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    private static byte[] Transform(byte[] data, bool protect)
    {
        IntPtr memory = Marshal.AllocHGlobal(data.Length);
        Blob output = default;
        try
        {
            Marshal.Copy(data, 0, memory, data.Length);
            var input = new Blob { Size = data.Length, Data = memory };
            bool ok = protect ? CryptProtectData(ref input, "PCL Community", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out output);
            if (!ok) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            byte[] result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, output.Size);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
            if (output.Data != IntPtr.Zero) LocalFree(output.Data);
        }
    }
    public static void Save(string path, string token) => File.WriteAllBytes(path, Transform(Encoding.UTF8.GetBytes(token), true));
    public static string? Load(string path) => File.Exists(path) ? Encoding.UTF8.GetString(Transform(File.ReadAllBytes(path), false)) : null;
}
