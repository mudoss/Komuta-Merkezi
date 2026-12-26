using System.Runtime.InteropServices;

namespace GpuKontrol.Gpu;

[Flags]
public enum GkMask { None = 0, MinClock = 1, MaxClock = 2, Voltage = 4, VramClock = 8, Power = 16, FanCurve = 32, ZeroRpm = 64, TempLimit = 128, LockClock = 256 }

[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
public struct GkCaps
{
    [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name;
    public int Gfx, Vram, Fan, Power, ZeroRpm;
    public int MinClockLo, MinClockHi, MaxClockLo, MaxClockHi, VoltLo, VoltHi;
    public int VramLo, VramHi, PowerLo, PowerHi, FanSpeedLo, FanSpeedHi, FanTempLo, FanTempHi;
    public int Temp, TempLo, TempHi, Lock, LockLo, LockHi;
    public int Nvidia;   // 1: saatler ofsettir; min saat, voltaj ve donanım fan eğrisi yok
}

[StructLayout(LayoutKind.Sequential)]
public unsafe struct GkState
{
    public const int FanPoints = 8;
    public int MinClock, MaxClock, Voltage, VramClock, PowerLimit, ZeroRpm, FanCount;
    public fixed int FanTemp[FanPoints];
    public fixed int FanSpeed[FanPoints];
    public int TempLimit, LockClock;
}

/// <summary>native/gpu/gkgpu.h ile aynı düzen. DLL yoksa veya AMD sürücüsü yoksa çağrılar güvenle başarısız olur.</summary>
internal static class GpuNative
{
    const string Dll = "GkGpu.dll";
    [DllImport(Dll)] public static extern int gk_init();
    [DllImport(Dll)] public static extern void gk_shutdown();
    [DllImport(Dll)] public static extern int gk_caps(int gpu, out GkCaps caps);
    [DllImport(Dll)] public static extern int gk_read(int gpu, out GkState state, int defaults);
    [DllImport(Dll)] public static extern int gk_apply(int gpu, ref GkState state, int mask);
    [DllImport(Dll)] public static extern int gk_reset(int gpu);
}
