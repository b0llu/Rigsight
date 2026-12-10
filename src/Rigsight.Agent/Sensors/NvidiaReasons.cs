using System.Runtime.InteropServices;
using Rigsight.Core;

namespace Rigsight.Agent.Sensors;

/// <summary>
/// Why an NVIDIA card is holding its clocks back (issue #20, 9a), as NVIDIA's own management library says: its power
/// limit, its temperature limit, a hardware slowdown. Read once a second; nothing on a PC without an NVIDIA card or its
/// driver (AMD and Intel cards give no reasons). The first card only, as the fast path reads.
/// </summary>
internal static class NvidiaReasons
{
    private static readonly Lock Gate = new();
    private static IntPtr _device;
    private static bool _tried, _older;

    /// <summary>The reasons' bits now (see <see cref="Core.Parts.GpuLimits"/>), or null when it can't be read.</summary>
    public static ulong? Read()
    {
        lock (Gate)
        {
            if (!_tried)
            {
                _tried = true;
                try
                {
                    if (nvmlInit_v2() != 0 || nvmlDeviceGetHandleByIndex_v2(0, out _device) != 0) _device = IntPtr.Zero;
                }
                catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
                {
                    _device = IntPtr.Zero;
                }
                if (_device == IntPtr.Zero) Log.Write("gpu", "No NVIDIA management library: the GPU's reasons for lower clocks aren't read");
            }
            if (_device == IntPtr.Zero) return null;
            try
            {
                ulong reasons;
                int rc = _older ? nvmlDeviceGetCurrentClocksThrottleReasons(_device, out reasons) : nvmlDeviceGetCurrentClocksEventReasons(_device, out reasons);
                return rc == 0 ? reasons : null;
            }
            catch (EntryPointNotFoundException) when (!_older)
            {
                // A driver from before the call was renamed (R535): its older name gives the same bits.
                _older = true;
                return nvmlDeviceGetCurrentClocksThrottleReasons(_device, out ulong reasons) == 0 ? reasons : null;
            }
        }
    }

    [DllImport("nvml.dll")] private static extern int nvmlInit_v2();
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetCurrentClocksEventReasons(IntPtr device, out ulong reasons);
    [DllImport("nvml.dll")] private static extern int nvmlDeviceGetCurrentClocksThrottleReasons(IntPtr device, out ulong reasons);
}
