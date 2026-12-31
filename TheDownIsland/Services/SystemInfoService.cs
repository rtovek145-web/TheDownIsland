using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using TheDownIsland.Infrastructure;

namespace TheDownIsland.Services;

public sealed record SystemSnapshot(
    double CpuPercent,
    double RamPercent,
    double RamUsedGb,
    double RamTotalGb,
    int? BatteryPercent,
    bool BatteryCharging,
    bool BatteryPresent,
    bool NetworkConnected,
    string NetworkName,
    TimeSpan Uptime);

/// <summary>Системные показатели без сторонних служб и без повышения прав.</summary>
public sealed class SystemInfoService
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME { public uint Low, High; public ulong ToU64() => ((ulong)High << 32) | Low; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength; public uint dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile,
            ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus, BatteryFlag, BatteryLifePercent, SystemStatusFlag;
        public uint BatteryLifeTime, BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS sps);

    [DllImport("kernel32.dll")]
    private static extern ulong GetTickCount64();

    private readonly object _gate = new();
    private ulong _lastIdle, _lastKernel, _lastUser;
    private double _lastCpu;
    private bool _hasCpuSample;

    public SystemInfoService()
    {
        Sample();
    }

    private double NextCpu()
    {
        try
        {
            if (!GetSystemTimes(out var idle, out var kernel, out var user)) return _lastCpu;
            ulong i = idle.ToU64(), k = kernel.ToU64(), u = user.ToU64();
            if (!_hasCpuSample)
            {
                _lastIdle = i; _lastKernel = k; _lastUser = u; _hasCpuSample = true; return 0;
            }
            ulong di = i - _lastIdle, dk = k - _lastKernel, du = u - _lastUser;
            _lastIdle = i; _lastKernel = k; _lastUser = u;
            ulong total = dk + du;
            if (total == 0) return _lastCpu;
            double busy = total > di ? (double)(total - di) / total : 0;
            _lastCpu = Math.Clamp(busy * 100.0, 0, 100);
            return _lastCpu;
        }
        catch { return _lastCpu; }
    }

    public SystemSnapshot Sample()
    {
        lock (_gate)
        {
            double cpu = NextCpu();
            double ramPct = 0, totalGb = 0, usedGb = 0;
            try
            {
                var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
                if (GlobalMemoryStatusEx(ref mem))
                {
                    totalGb = mem.ullTotalPhys / 1073741824.0;
                    usedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / 1073741824.0;
                    ramPct = totalGb > 0 ? usedGb / totalGb * 100.0 : 0;
                }
            }
            catch { }

            int? battery = null; bool charging = false, present = false;
            try
            {
                if (GetSystemPowerStatus(out var ps))
                {
                    present = ps.BatteryFlag != 128 && ps.BatteryFlag != 255 && ps.BatteryLifePercent <= 100;
                    if (present && ps.BatteryLifePercent <= 100) battery = ps.BatteryLifePercent;
                    charging = ((ps.BatteryFlag & 8) != 0) || (present && ps.ACLineStatus == 1);
                    if (!present) charging = false;
                }
            }
            catch { }

            bool net = false; string netName = "Нет сети";
            try
            {
                net = NetworkInterface.GetIsNetworkAvailable();
                if (net)
                {
                    var ni = NetworkInterface.GetAllNetworkInterfaces()
                        .FirstOrDefault(n => n.OperationalStatus == OperationalStatus.Up &&
                                             n.NetworkInterfaceType is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.Ppp);
                    netName = ni is null ? (net ? "Сеть подключена" : "Нет сети")
                        : ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? "Wi-Fi · " + CleanName(ni.Name, ni.Description) : "Ethernet · " + CleanName(ni.Name, ni.Description);
                }
            }
            catch { }

            return new SystemSnapshot(cpu, ramPct, usedGb, totalGb, battery, charging, present, net, netName, TimeSpan.FromMilliseconds(GetTickCount64()));
        }
    }

    private static string CleanName(string name, string desc)
    {
        // В Windows имя адаптера бывает длинным; для компактной карточки достаточно первых слов.
        var s = string.IsNullOrWhiteSpace(name) ? desc : name;
        return s.Length > 24 ? s[..24] + "…" : s;
    }

    public bool IsFullscreenActive() => Native.IsFullscreenAppActive();
}
