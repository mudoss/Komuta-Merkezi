using System.ComponentModel;
using System.Runtime.InteropServices;

namespace GpuKontrol.Core;

/// <summary>
/// Oyun içi DLL'lerle paylaşılan bellek. Uygulama yönetici olarak çalıştığı için, normal yetkili
/// oyunların da açabilmesi amacıyla herkese erişim ve düşük bütünlük etiketi verilir.
/// </summary>
internal sealed unsafe class SharedBlock : IDisposable
{
    public byte* Ptr { get; private set; }
    IntPtr _map;

    [StructLayout(LayoutKind.Sequential)]
    struct SecurityAttributes { public int Length; public IntPtr Descriptor; public int Inherit; }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string sddl, int rev, out IntPtr sd, out int size);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern IntPtr CreateFileMappingW(IntPtr file, ref SecurityAttributes sa, int protect, int hi, int lo, string name);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern byte* MapViewOfFile(IntPtr map, int access, int hi, int lo, UIntPtr bytes);
    [DllImport("kernel32.dll")] static extern bool UnmapViewOfFile(byte* p);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr h);

    public static SharedBlock Create(string name, int size)
    {
        const string sddl = "D:(A;;GA;;;WD)(A;;GA;;;AC)S:(ML;;NW;;;LW)";
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl, 1, out var sd, out _))
            throw new Win32Exception();
        try
        {
            var sa = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), Descriptor = sd };
            var map = CreateFileMappingW(new IntPtr(-1), ref sa, 0x04 /*PAGE_READWRITE*/, 0, size, name);
            if (map == IntPtr.Zero) throw new Win32Exception();
            var p = MapViewOfFile(map, 0xF001F /*FILE_MAP_ALL_ACCESS*/, 0, 0, (UIntPtr)size);
            if (p == null) { var e = Marshal.GetLastWin32Error(); CloseHandle(map); throw new Win32Exception(e); }
            return new SharedBlock { _map = map, Ptr = p };
        }
        finally { LocalFree(sd); }
    }

    public void Dispose()
    {
        if (Ptr != null) { UnmapViewOfFile(Ptr); Ptr = null; }
        if (_map != IntPtr.Zero) { CloseHandle(_map); _map = IntPtr.Zero; }
    }
}
