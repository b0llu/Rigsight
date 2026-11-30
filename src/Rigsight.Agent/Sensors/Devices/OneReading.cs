using System.Text.Json;
using Rigsight.Core;

namespace Rigsight.Agent.Sensors.Devices;

/// <summary>
/// One battery reading for each device (user's ruling 2026-11-29). The same device can answer more than one way (its
/// receiver, its cable, Logitech G HUB, Bluetooth), each spelling its name its own way: a PRO X 3 headset showed twice,
/// "PRO X 3 LIGHTSPEED" from its receiver and "PRO X3 LIGHTSPEED" from G HUB. Names are compared here with what differs
/// between sources left out.
/// </summary>
internal static class OneReading
{
    /// <summary>A device's name with spaces, dashes, case, the maker and the words for what it is left out: "PRO X 3 LIGHTSPEED Wireless Gaming Headset" is "PROX3LIGHTSPEED".</summary>
    internal static string Core(string name)
    {
        var words = name.Split([' ', '-', '_', '(', ')', ','], StringSplitOptions.RemoveEmptyEntries).Where(w => !GeneralWords.Contains(w));
        return new string([.. string.Concat(words).Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant)]);
    }

    // The maker, and the words a longer name adds for what the device is.
    private static readonly HashSet<string> GeneralWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "Logitech", "Logi", "Wireless", "Gaming", "Mouse", "Headset", "Headphones", "Keyboard", "RGB", "Mechanical", "Controller", "Racing",
        "Wheel", "Earbuds", "Speaker",
    };

    /// <summary>
    /// Whether two names are one model's. A headset's "LIGHTSPEED" may be left out too (a mouse's may not: the G502 and
    /// the G502 LIGHTSPEED are two mice).
    /// </summary>
    internal static bool SameName(string a, string b, DeviceKind kind)
    {
        string x = Core(a), y = Core(b);
        if (x.Length == 0 || y.Length == 0) return false;
        return x == y || kind == DeviceKind.Headset && Short(x) == Short(y);
        static string Short(string core) => core.EndsWith("LIGHTSPEED", StringComparison.Ordinal) && core.Length > 10 ? core[..^10] : core;
    }

    /// <summary>Whether two kinds can be one device's: the same, or one that doesn't say.</summary>
    internal static bool SameKind(DeviceKind a, DeviceKind b) => a == b || a == DeviceKind.Other || b == DeviceKind.Other;

    private static bool Same(DeviceBattery a, DeviceBattery b) =>
        SameKind(a.Kind, b.Kind) && SameName(a.Name, b.Name, a.Kind == DeviceKind.Other ? b.Kind : a.Kind);

    /// <summary>
    /// The same device read by its cable and by its receiver (or by two of the Logitech readers): one row, under the
    /// first one's key, with the reading of the one that answers. Two that both answer are two devices.
    /// </summary>
    internal static List<DeviceBattery> Joined(List<DeviceBattery> own)
    {
        var list = new List<DeviceBattery>();
        foreach (var d in own)
        {
            int i = list.FindIndex(o => Way(o.Key) != Way(d.Key) && !(o.Connected && d.Connected) && Same(o, d));
            if (i < 0) list.Add(d);
            else if (d.Connected) list[i] = d with { Key = list[i].Key, Name = list[i].Name };
        }
        return list;
    }

    // "logitech/c547/1/G502" is "logitech/c547": the reader, and the port it answers on.
    private static string Way(string key) => string.Join('/', key.Split('/').Take(2));

    /// <summary>
    /// Bluetooth's devices after the others: one that's already there isn't added again. When the one there isn't
    /// connected, Bluetooth's reading is the newer one and takes its place, under the same key. One known from its
    /// receiver that isn't there now (<paramref name="blue"/>) goes on under that key.
    /// </summary>
    internal static void AddBluetooth(List<DeviceBattery> list, IEnumerable<DeviceBattery> bluetooth, Blue? blue = null)
    {
        int others = list.Count;
        var taken = new HashSet<int>();
        foreach (var b in bluetooth)
        {
            int i = Enumerable.Range(0, others).Where(n => !taken.Contains(n) && Same(list[n], b)).DefaultIfEmpty(-1).First();
            if (i < 0)
            {
                string key = blue?.KeyOf(b.Key) ?? b.Key;
                list.Add(key != b.Key && list.All(d => d.Key != key) ? b with { Key = key } : b);
                continue;
            }
            taken.Add(i);
            blue?.Pair(b.Key, list[i].Key);
            if (!list[i].Connected && b.Connected) list[i] = b with { Key = list[i].Key, Name = list[i].Name };
        }
    }

    /// <summary>
    /// The keys Logitech devices were first read under, kept in the data folder: a mouse started on its cable, or moved to
    /// another receiver, goes on under the key the person's taskbar and widgets know (a tester's G502 came back as a new
    /// reading after a restart, 2026-11-29).
    /// </summary>
    internal sealed class Ids(string? file)
    {
        private readonly Dictionary<string, List<string>> _known = Load(file);
        private readonly Dictionary<string, string> _moved = [];
        private readonly HashSet<string> _said = [];

        /// <summary>The devices, each under the key it's known by.</summary>
        internal List<DeviceBattery> Kept(List<DeviceBattery> own)
        {
            var present = own.Select(d => d.Key).ToHashSet();
            var list = new List<DeviceBattery>();
            foreach (var d in own) list.Add(Known(d, present) is { } key && key != d.Key ? d with { Key = key } : d);
            return list;
        }

        private string Known(DeviceBattery d, HashSet<string> present)
        {
            // "logitech/c539/1/G502 LIGHTSPEED": the receiver, the place on it, the name. A headset's key has neither.
            var parts = d.Key.Split('/', 4);
            if (parts.Length < 4 || parts[0] != "logitech" || d.Name == LogitechDevices.NoName || Core(d.Name) is not { Length: > 0 } model) return d.Key;
            var known = _known.TryGetValue(model, out var k) ? k : _known[model] = [];
            if (known.Contains(d.Key)) return d.Key;
            // Reached another way than the one it's known by, and nothing else is that one now: it's the same device.
            if (known.FirstOrDefault(key => !present.Contains(key) && Way(key) != Way(d.Key)) is { } same)
            {
                present.Add(same);
                if (_said.Add(d.Key + ">" + same))
                {
                    lock (_moved) _moved[d.Key] = same;
                    Log.Write("devices", $"{d.Key} is the device known as {same}: shown under that");
                }
                return same;
            }
            // On its cable it's only known once its receiver has been seen, which is how it's read the rest of the time.
            if (parts[2] == "255") return d.Key;
            known.Insert(0, d.Key);
            Save();
            return d.Key;
        }

        /// <summary>Keys shown under another one now, since last asked (any thread).</summary>
        internal Dictionary<string, string> TakeMoved()
        {
            lock (_moved)
            {
                var moved = new Dictionary<string, string>(_moved);
                _moved.Clear();
                return moved;
            }
        }

        private void Save()
        {
            if (file is null) return;
            try { File.WriteAllText(file, JsonSerializer.Serialize(_known)); }
            catch (Exception ex) { Log.Write("devices", $"Keeping the Logitech devices' keys failed: {ex.Message}"); }
        }

        private static Dictionary<string, List<string>> Load(string? file)
        {
            try { return file is not null && File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, List<string>>>(File.ReadAllText(file)) ?? [] : []; }
            catch (Exception ex)
            {
                Log.Write("devices", $"Reading the Logitech devices' keys failed: {ex.Message}");
                return [];
            }
        }
    }

    /// <summary>
    /// Which of RigSight's own keys a Bluetooth device has, kept in the data folder: a mouse on Bluetooth while its receiver
    /// is in the other PC goes on under the key the person's taskbar and widgets know, and one set up on Bluetooth moves to
    /// it once its receiver is seen.
    /// </summary>
    internal sealed class Blue(string? file)
    {
        private readonly Pairs _pairs = new(file, "Bluetooth's", "bluetooth/");

        internal string KeyOf(string key) => _pairs.KeyOf(key["bluetooth/".Length..]);
        internal void Pair(string key, string own) => _pairs.Pair(key["bluetooth/".Length..], own);
        internal Dictionary<string, string> TakeMoved() => _pairs.TakeMoved();
    }

    /// <summary>
    /// Which of RigSight's own keys a device in G HUB has, kept in the data folder: at the next start G HUB can have a
    /// headset before its receiver answers, and it keeps the key the person's taskbar and widgets know.
    /// </summary>
    internal sealed class Pairs(string? file, string whose = "G HUB's", string prefix = "ghub/")
    {
        private readonly Dictionary<string, string> _keys = Load(file);
        private readonly Dictionary<string, string> _moved = [];

        /// <summary>The key a G HUB device is shown under when its own reading isn't there: the one it had, or G HUB's.</summary>
        internal string KeyOf(string ghubName) => _keys.GetValueOrDefault(ghubName) ?? prefix + ghubName;

        /// <summary>A G HUB device turned out to be one RigSight reads itself.</summary>
        internal void Pair(string ghubName, string key)
        {
            string before = KeyOf(ghubName);
            if (before == key) return;
            _keys[ghubName] = key;
            // Only its own key is moved away from: another of RigSight's keys can be a second device of the same name.
            if (before.StartsWith(prefix, StringComparison.Ordinal)) lock (_moved) _moved[before] = key;
            Log.Write("devices", $"{whose} {ghubName} is the device read as {key}: one reading for both");
            if (file is null) return;
            try { File.WriteAllText(file, JsonSerializer.Serialize(_keys)); }
            catch (Exception ex) { Log.Write("devices", $"Keeping which of {whose} devices is which failed: {ex.Message}"); }
        }

        /// <summary>Keys that were G HUB's and are now a device's own, since last asked (any thread).</summary>
        internal Dictionary<string, string> TakeMoved()
        {
            lock (_moved)
            {
                var moved = new Dictionary<string, string>(_moved);
                _moved.Clear();
                return moved;
            }
        }

        private static Dictionary<string, string> Load(string? file)
        {
            try { return file is not null && File.Exists(file) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) ?? [] : []; }
            catch (Exception ex)
            {
                Log.Write("devices", $"Reading which G HUB device is which failed: {ex.Message}");
                return [];
            }
        }
    }
}
