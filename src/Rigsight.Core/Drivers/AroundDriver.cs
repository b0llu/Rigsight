using System.Diagnostics;
using Microsoft.Win32;
using Rigsight.Core.Stability;

namespace Rigsight.Core.Drivers;

/// <summary>A driver installed around one of Windows' shared drivers: its name, its file, its maker, and whether it's Windows' own.</summary>
/// <param name="Off">An adapter that's turned off or not plugged in now.</param>
public sealed record AroundItem(string Name, string File, string? Maker, bool Windows, bool Off = false);

/// <summary>One list of what's installed around it ("NETWORK ADAPTERS", "ADDED TO THE ADAPTERS").</summary>
public sealed record AroundGroup(string Title, IReadOnlyList<AroundItem> Items);

/// <summary>
/// What's installed around one of Windows' shared drivers (issue #20, Step 1; mock-up screen 6): for ndis.sys the network
/// adapters and the filters added to them; for the drive drivers the drive controllers and the filters every file read goes
/// through; for the others the devices of that kind and the filters added to them. Read from Windows' registry, once, as
/// it is now. It is what's installed, never which of them a delay came from: the page says so.
/// </summary>
public static class AroundDriver
{
    private const string Class = @"SYSTEM\CurrentControlSet\Control\Class\";
    private const string NetClass = "{4d36e972-e325-11ce-bfc1-08002be10318}", DiskClass = "{4d36e967-e325-11ce-bfc1-08002be10318}",
        ScsiClass = "{4d36e97b-e325-11ce-bfc1-08002be10318}", HdcClass = "{4d36e96a-e325-11ce-bfc1-08002be10318}", VolumeClass = "{71a27cdd-812a-11d0-bec7-08002be2092f}",
        DisplayClass = "{4d36e968-e325-11ce-bfc1-08002be10318}", MediaClass = "{4d36e96c-e325-11ce-bfc1-08002be10318}", UsbClass = "{36fc9e60-c465-11cf-8056-444553540000}",
        HidClass = "{745a17a0-74d3-11d0-b6fe-00a0c90f57da}", KeyboardClass = "{4d36e96b-e325-11ce-bfc1-08002be10318}", MouseClass = "{4d36e96f-e325-11ce-bfc1-08002be10318}",
        BluetoothClass = "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}", NetServiceClass = "{4d36e974-e325-11ce-bfc1-08002be10318}";

    /// <summary>What's installed around <paramref name="file"/> now; empty for a driver that isn't one of Windows' shared ones.</summary>
    public static List<AroundGroup> For(string file)
    {
        var area = DriverWords.AreaOf(file, null);
        var groups = new List<AroundGroup>();
        try
        {
            switch (area)
            {
                case DriverArea.Network:
                    Add(groups, Lang.T("NETWORK ADAPTERS"), Adapters());
                    Add(groups, Lang.T("ADDED TO THE ADAPTERS"), NetFilters());
                    break;
                case DriverArea.Storage:
                    Add(groups, Lang.T("DRIVE CONTROLLERS"), Devices(ScsiClass, HdcClass));
                    Add(groups, Lang.T("ADDED TO THE DRIVES"), ClassFilters(DiskClass, VolumeClass));
                    Add(groups, Lang.T("CHECKING EVERY FILE READ"), FileFilters());
                    break;
                case DriverArea.Graphics:
                    Add(groups, Lang.T("GPUS"), Devices(DisplayClass));
                    Add(groups, Lang.T("ADDED TO THEM"), ClassFilters(DisplayClass));
                    break;
                case DriverArea.Sound:
                    Add(groups, Lang.T("SOUND DEVICES"), Devices(MediaClass));
                    Add(groups, Lang.T("ADDED TO THEM"), ClassFilters(MediaClass));
                    break;
                case DriverArea.Usb or DriverArea.Framework:
                    Add(groups, Lang.T("USB CONTROLLERS AND HUBS"), Devices(UsbClass));
                    Add(groups, Lang.T("ADDED TO THEM"), ClassFilters(UsbClass, HidClass));
                    break;
                case DriverArea.Input:
                    Add(groups, Lang.T("KEYBOARDS, MICE AND CONTROLLERS"), Devices(HidClass));
                    Add(groups, Lang.T("ADDED TO THEM"), ClassFilters(KeyboardClass, MouseClass, HidClass));
                    break;
                case DriverArea.Bluetooth:
                    Add(groups, Lang.T("BLUETOOTH ADAPTERS"), Devices(BluetoothClass));
                    Add(groups, Lang.T("ADDED TO THEM"), ClassFilters(BluetoothClass));
                    break;
            }
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            Log.Write("latency", $"What's installed around {file} couldn't be read: {ex.Message}");
        }
        Log.Write("latency", $"Installed around {file}: " + (groups.Count == 0 ? "nothing listed" : string.Join("; ", groups.Select(g => $"{g.Title} {g.Items.Count}"))));
        return groups;
    }

    private static void Add(List<AroundGroup> groups, string title, IEnumerable<AroundItem> items)
    {
        var list = items.GroupBy(i => (i.Name, i.File), StringTupleComparer.Instance).Select(g => g.First())
            .OrderBy(i => i.Windows).ThenBy(i => i.Off).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        if (list.Count > 0) groups.Add(new AroundGroup(title, list));
    }

    // ── Network ──

    /// <summary>Network adapters with a driver of their own: physical ones first; Windows' own virtual adapters left out.</summary>
    private static IEnumerable<AroundItem> Adapters()
    {
        foreach (var (key, name) in ClassKeys(NetClass))
        {
            using (key)
            {
                if (key.GetValue("DriverDesc") is not string desc) continue;
                string? service = Service(key);
                if (service is null) continue;
                var item = Item(desc, service);
                if (item is null) continue;
                // Windows' own virtual adapters (WAN Miniports, Kernel Debug, Wi-Fi Direct) say nothing about this PC.
                if (item.Windows && desc.Contains("Miniport", StringComparison.OrdinalIgnoreCase)) continue;
                if (item.Windows && desc.Contains("Kernel Debug", StringComparison.OrdinalIgnoreCase)) continue;
                yield return item with { Off = !Present(key) };
            }
        }
    }

    /// <summary>Filters added to every adapter (NDIS lightweight filters: a VPN, a packet capture, the packet scheduler).</summary>
    private static IEnumerable<AroundItem> NetFilters()
    {
        using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Network\" + NetServiceClass);
        if (root is null) yield break;
        foreach (var id in root.GetSubKeyNames())
        {
            using var ndi = root.OpenSubKey(id + @"\Ndi");
            if (ndi?.GetValue("Service") is not string service || service.Length == 0) continue;
            using var parent = root.OpenSubKey(id);
            string desc = parent?.GetValue("Description") as string ?? service;
            if (Item(desc, service) is { } item) yield return item;
        }
    }

    // ── Drives ──

    /// <summary>File system filters (minifilters): antivirus, backup and sync tools check reads through them.</summary>
    private static IEnumerable<AroundItem> FileFilters()
    {
        using var services = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
        if (services is null) yield break;
        foreach (var name in services.GetSubKeyNames())
        {
            using var key = services.OpenSubKey(name);
            if (key is null || key.GetValue("Type") is not int type || type != 2) continue;
            using var instances = key.OpenSubKey("Instances");
            if (instances is null || key.GetValue("Start") is int start && start == 4) continue;
            string desc = key.GetValue("DisplayName") as string ?? name;
            if (desc.StartsWith('@')) desc = name;
            if (Item(desc, name) is { } item) yield return item;
        }
    }

    // ── Devices of a class, and the filters added to them ──

    private static IEnumerable<AroundItem> Devices(params string[] classes)
    {
        foreach (var cls in classes)
            foreach (var (key, _) in ClassKeys(cls))
                using (key)
                {
                    if (key.GetValue("DriverDesc") is not string desc || Service(key) is not { } service) continue;
                    if (Item(desc, service) is { } item) yield return item with { Off = !Present(key) };
                }
    }

    /// <summary>The upper and lower filters of a class (every device of it) and of each device of it.</summary>
    private static IEnumerable<AroundItem> ClassFilters(params string[] classes)
    {
        foreach (var cls in classes)
        {
            using var key = Registry.LocalMachine.OpenSubKey(Class + cls);
            foreach (var f in Filters(key)) if (Item(f, f) is { } item) yield return item;
            foreach (var (device, _) in ClassKeys(cls))
                using (device)
                    foreach (var f in Filters(device)) if (Item(f, f) is { } item) yield return item;
        }
    }

    private static IEnumerable<string> Filters(RegistryKey? key)
    {
        if (key is null) yield break;
        foreach (var value in new[] { "UpperFilters", "LowerFilters" })
            if (key.GetValue(value) is string[] names)
                foreach (var n in names) if (n.Length > 0) yield return n;
    }

    // ── Helpers ──

    private static IEnumerable<(RegistryKey Key, string Name)> ClassKeys(string cls)
    {
        using var root = Registry.LocalMachine.OpenSubKey(Class + cls);
        if (root is null) yield break;
        foreach (var name in root.GetSubKeyNames())
        {
            if (name.Length != 4 || !name.All(char.IsDigit)) continue;
            RegistryKey? key;
            try { key = root.OpenSubKey(name); }
            catch (System.Security.SecurityException) { continue; }
            if (key is not null) yield return (key, name);
        }
    }

    /// <summary>The service (driver) of a device's class key: its own "Service" value, else that of the device under Enum pointing at it.</summary>
    private static string? Service(RegistryKey device)
    {
        if (device.GetValue("Service") is string s && s.Length > 0) return s;
        // "HKEY_LOCAL_MACHINE\SYSTEM\...\Class\{guid}\0001" is "{guid}\0001", the Driver value of its device under Enum.
        int at = device.Name.IndexOf(@"\Class\", StringComparison.OrdinalIgnoreCase);
        return at >= 0 && EnumServices().TryGetValue(device.Name[(at + 7)..], out var service) ? service : null;
    }

    private static readonly Lock Gate = new();
    private static Dictionary<string, string>? _enumServices;
    private static DateTime _enumRead;

    /// <summary>Every device under Enum by its class key ("{guid}\0001") with its service: read again after a minute at most.</summary>
    private static Dictionary<string, string> EnumServices()
    {
        lock (Gate)
        {
            if (_enumServices is not null && DateTime.UtcNow - _enumRead < TimeSpan.FromMinutes(1)) return _enumServices;
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum");
            foreach (var bus in root?.GetSubKeyNames() ?? [])
            {
                try
                {
                    using var b = root!.OpenSubKey(bus);
                    foreach (var dev in b?.GetSubKeyNames() ?? [])
                    {
                        using var d = b!.OpenSubKey(dev);
                        foreach (var inst in d?.GetSubKeyNames() ?? [])
                        {
                            try
                            {
                                using var i = d!.OpenSubKey(inst);
                                if (i?.GetValue("Driver") is string drv && i.GetValue("Service") is string svc && svc.Length > 0) map[drv] = svc;
                            }
                            catch (System.Security.SecurityException) { }
                        }
                    }
                }
                catch (System.Security.SecurityException) { }
            }
            _enumRead = DateTime.UtcNow;
            return _enumServices = map;
        }
    }

    /// <summary>A network adapter that's there now: Windows keeps the keys of adapters long gone, without a device behind their connection.</summary>
    private static bool Present(RegistryKey device)
    {
        if (device.GetValue("NetCfgInstanceId") is not string id) return true;
        using var c = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Network\" + NetClass + @"\" + id + @"\Connection");
        return c?.GetValue("PnPInstanceId") is string pnp && pnp.Length > 0;
    }

    /// <summary>A driver by its service name: its file, its maker from the file, whether it's Windows' own. Null when it isn't installed.</summary>
    private static AroundItem? Item(string name, string service)
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + service);
        string file = key?.GetValue("ImagePath") is string image ? Path.GetFileName(image) : service + ".sys";
        string? path = key?.GetValue("ImagePath") is string img ? DriverFiles.Resolve(img) : Path.Combine(Environment.SystemDirectory, "drivers", file);
        string? maker = null;
        try
        {
            if (path is not null && File.Exists(path))
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                maker = info.CompanyName?.Trim();
                // A name Windows keeps as a resource ("@%windir%\...,-101"), or only the service's: the file's own description.
                if ((name.StartsWith('@') || string.Equals(name, service, StringComparison.OrdinalIgnoreCase)) && info.FileDescription is { Length: > 0 } d) name = d;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        if (name.StartsWith('@')) name = service;
        if (key is null && maker is null) return null;
        bool windows = maker is not null && maker.Contains("Microsoft", StringComparison.OrdinalIgnoreCase);
        return new AroundItem(name.Trim(), file, windows ? "Windows" : string.IsNullOrWhiteSpace(maker) ? null : maker, windows);
    }

    private sealed class StringTupleComparer : IEqualityComparer<(string, string)>
    {
        public static readonly StringTupleComparer Instance = new();
        public bool Equals((string, string) a, (string, string) b) => string.Equals(a.Item1, b.Item1, StringComparison.OrdinalIgnoreCase) && string.Equals(a.Item2, b.Item2, StringComparison.OrdinalIgnoreCase);
        public int GetHashCode((string, string) t) => HashCode.Combine(t.Item1.ToLowerInvariant(), t.Item2.ToLowerInvariant());
    }
}
