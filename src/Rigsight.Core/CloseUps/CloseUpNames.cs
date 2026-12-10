using Rigsight.Core.Drivers;
using Rigsight.Core.Stability;

namespace Rigsight.Core.CloseUps;

/// <summary>
/// What a module or driver seen in a close-up is, so the report can say "the Steam overlay" or "NVIDIA's graphics
/// driver" instead of a file name. Only plain matches: anything not known keeps its own file name.
/// </summary>
public static class CloseUpNames
{
    /// <summary>The graphics drivers' kernel parts and Windows' own graphics layer: a thread woken from one of these waited for the GPU.</summary>
    private static readonly HashSet<string> GraphicsKernel = new(StringComparer.OrdinalIgnoreCase)
    {
        "dxgkrnl.sys", "dxgmms1.sys", "dxgmms2.sys", "nvlddmkm.sys", "amdkmdag.sys", "atikmdag.sys", "atikmpag.sys",
        "igdkmd64.sys", "igdkmdn64.sys", "igdkmdnd64.sys", "igdkmd32.sys", "basicrender.sys",
    };

    /// <summary>The graphics drivers' parts inside the game's own process (they run its draw calls and wait on the GPU).</summary>
    private static readonly Dictionary<string, string> GraphicsUser = new(StringComparer.OrdinalIgnoreCase)
    {
        ["nvwgf2umx.dll"] = "NVIDIA", ["nvwgf2um.dll"] = "NVIDIA", ["nvd3dumx.dll"] = "NVIDIA", ["nvoglv64.dll"] = "NVIDIA",
        ["nvldumdx.dll"] = "NVIDIA", ["nvgpucomp64.dll"] = "NVIDIA", ["nvcuda64.dll"] = "NVIDIA",
        ["amdxx64.dll"] = "AMD", ["amdxc64.dll"] = "AMD", ["atidxx64.dll"] = "AMD", ["atiumd64.dll"] = "AMD", ["amdvlk64.dll"] = "AMD",
        ["atio6axx.dll"] = "AMD", ["amd_ags_x64.dll"] = "AMD",
        ["igd12umd64.dll"] = "Intel", ["igd10iumd64.dll"] = "Intel", ["igdumdim64.dll"] = "Intel", ["igvk64.dll"] = "Intel",
        ["igxelpicd64.dll"] = "Intel", ["igc64.dll"] = "Intel",
    };

    /// <summary>Drive drivers: a thread woken from one of these waited for the drive.</summary>
    private static readonly HashSet<string> Storage = new(StringComparer.OrdinalIgnoreCase)
    {
        "storport.sys", "stornvme.sys", "storahci.sys", "classpnp.sys", "disk.sys", "ataport.sys", "iastora.sys",
        "iastorac.sys", "iastorav.sys", "secnvme.sys", "samsungnvme.sys", "amdsata.sys", "rcraid.sys", "nvme.sys",
    };

    /// <summary>Overlays drawn into games, by the module they load into the game.</summary>
    private static readonly Dictionary<string, string> Overlays = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gameoverlayrenderer64.dll"] = "The Steam overlay", ["gameoverlayrenderer.dll"] = "The Steam overlay",
        ["discordhook64.dll"] = "The Discord overlay", ["discord_hook64.dll"] = "The Discord overlay",
        ["rtsshooks64.dll"] = "The RivaTuner overlay", ["rtsshooks.dll"] = "The RivaTuner overlay",
        ["nvspcap64.dll"] = "The NVIDIA overlay", ["nvcamera64.dll"] = "The NVIDIA overlay", ["nvppex64.dll"] = "The NVIDIA overlay",
        ["graphics-hook64.dll"] = "OBS", ["obs-vulkan64.dll"] = "OBS",
        ["owclient.dll"] = "The Overwolf overlay", ["ow-graphics-hook64.dll"] = "The Overwolf overlay",
        ["xboxgipsynthetic.dll"] = "The Xbox Game Bar", ["gamebar.dll"] = "The Xbox Game Bar",
        ["medal-hook64.dll"] = "Medal", ["eosovh-win64-shipping.dll"] = "The Epic overlay", ["uplay_overlay64.dll"] = "The Ubisoft overlay",
    };

    /// <summary>Anti-cheat, by the module it loads into the game.</summary>
    private static readonly Dictionary<string, string> AntiCheat = new(StringComparer.OrdinalIgnoreCase)
    {
        ["easyanticheat_x64.dll"] = "Easy Anti-Cheat", ["easyanticheat_eos.dll"] = "Easy Anti-Cheat", ["easyanticheat.dll"] = "Easy Anti-Cheat",
        ["beclient_x64.dll"] = "BattlEye", ["beclient.dll"] = "BattlEye",
        ["vgc.dll"] = "Vanguard", ["faceit.dll"] = "FACEIT", ["xigncode.dll"] = "XIGNCODE3", ["acesdk.dll"] = "ACE",
    };

    public static bool IsGraphicsKernel(string? file) => file is not null && GraphicsKernel.Contains(file);
    public static bool IsStorage(string? file) => file is not null && Storage.Contains(file);
    public static bool IsGraphicsUser(string? file) => file is not null && GraphicsUser.ContainsKey(file);

    /// <summary>Windows' own shared drivers (the ones whose name says little): a delay in one gets looked inside.</summary>
    public static bool IsShared(string? file) => file is { Length: > 0 } && (DriverParts.IsShared(file) || DriverFiles.IsWindowsCore(file));

    /// <summary>A kernel module (a driver, Windows' kernel) rather than one loaded into a program.</summary>
    public static bool IsKernel(CuModule m) => m.File.EndsWith(".sys", StringComparison.OrdinalIgnoreCase)
        || m.File is "ntoskrnl.exe" or "ntkrnlmp.exe" or "hal.dll" || m.Path.Length == 0 || !m.Path.Contains('\\');

    /// <summary>Who a module seen on the game's thread is, with the name to show.</summary>
    public static (CpuWho Who, string Name) Who(CuModule m, string? gameExe, string? gameFolder)
    {
        string file = m.File;
        if (file.Length == 0) return (CpuWho.Other, "");
        if (Overlays.TryGetValue(file, out var overlay)) return (CpuWho.Overlay, overlay);
        if (AntiCheat.TryGetValue(file, out var ac)) return (CpuWho.AntiCheat, ac);
        if (GraphicsUser.TryGetValue(file, out var maker)) return (CpuWho.GraphicsDriver, maker);
        if (IsGraphicsKernel(file) && !file.StartsWith("dxg", StringComparison.OrdinalIgnoreCase))
            return (CpuWho.GraphicsDriver, file.StartsWith("nv", StringComparison.OrdinalIgnoreCase) ? "NVIDIA" : file.StartsWith("i", StringComparison.OrdinalIgnoreCase) ? "Intel" : "AMD");
        if (gameExe is not null && string.Equals(file, gameExe, StringComparison.OrdinalIgnoreCase)) return (CpuWho.Game, "");
        if (gameFolder is { Length: > 0 } && m.Path.StartsWith(gameFolder, StringComparison.OrdinalIgnoreCase)) return (CpuWho.Game, "");
        if (IsWindowsPath(m.Path) || IsShared(file) || DriverFiles.IsWindowsCore(file)) return (CpuWho.Windows, "");
        if (IsKernel(m)) return (CpuWho.Driver, file);
        return (CpuWho.Other, file);
    }

    private static bool IsWindowsPath(string path)
    {
        if (path.Length == 0) return false;
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        return (win.Length > 0 && path.StartsWith(win, StringComparison.OrdinalIgnoreCase))
            || path.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\Windows\System32\", StringComparison.OrdinalIgnoreCase)
            || path.Contains(@"\Windows\SysWOW64\", StringComparison.OrdinalIgnoreCase);
    }
}
