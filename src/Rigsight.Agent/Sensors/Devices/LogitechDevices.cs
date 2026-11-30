using Rigsight.Core;

namespace Rigsight.Agent.Sensors.Devices;

/// <summary>
/// Logitech mice, keyboards and pads on a Logitech receiver (LIGHTSPEED, Unifying, Bolt) or on their cable, read the
/// way Logitech documents for its own devices (HID++ 2.0): the device's name and kind, then its battery from the
/// Unified Battery feature (a percent, and whether it's charging) or the older Battery Status one. Questions only:
/// nothing is ever set on a device. A device that reports only a voltage (Battery Voltage, 1001: some older gaming
/// mice like the G502 LIGHTSPEED) gets a percent estimated from that voltage (user's ruling 2026-11-28), said as an
/// estimate where it's shown; a device in G HUB shows G HUB's figure instead (see <see cref="DeviceBatteries"/>).
/// One thread only (<see cref="DeviceBatteries"/>'s).
/// </summary>
internal sealed class LogitechDevices : IDisposable
{
    private const ushort Logitech = 0x046D;
    // Our own number on each question, so the answers to G HUB's questions (which come to us too) aren't taken for ours.
    private const byte Software = 0x0E;
    // A first question can take most of a second: the receiver wakes its link to the device.
    private const int AnswerMs = 1500;
    // How many rounds a device that answers only in part is asked again before it's taken as it is.
    private const int PartialRounds = 4;
    /// <summary>The name of a device that gave none.</summary>
    internal const string NoName = "Logitech device";

    private sealed class Device
    {
        public required string Key, Name;
        public required DeviceKind Kind;
        public required byte Index, BatteryFeature;
        public required ushort BatteryType;
        public DeviceBattery? Last;
        // A voltage-only device: its last few voltages while not charging (averaged, so one dip under load doesn't
        // swing the estimate), whether it was charging at the last reading, and its last estimate before charging.
        public readonly List<int> Volts = [];
        public bool? WasCharging;
        public double? Estimate;
    }

    /// <summary>A receiver's (or a device's) two HID++ ports: long reports for questions and answers, short ones for its "nothing there".</summary>
    private sealed class Receiver(Hid.Interface port, Hid.Channel? channel, Hid.Channel? shortChannel, Answers? made = null) : IDisposable
    {
        public Hid.Interface Port { get; } = port;
        public Hid.Channel? Channel { get; } = channel;
        public Hid.Channel? Short { get; } = shortChannel;
        /// <summary>A test's made-up port, in place of the two channels.</summary>
        public Answers? Made { get; } = made;
        public void Dispose() { Channel?.Dispose(); Short?.Dispose(); }
        /// <summary>The last question was answered with "nothing there" or "can't" (not by silence).</summary>
        public bool Refused { get; set; }
        /// <summary>Its places 1 to 6 have been asked (never on a device's own port).</summary>
        public bool PlacesAsked { get; set; }
        public List<Device> Devices { get; } = [];
        public HashSet<byte> Silent { get; } = [];
        /// <summary>Places that answered only in part (a mouse still waking up), and how many times they were asked.</summary>
        public Dictionary<byte, int> Partial { get; } = [];
    }

    /// <summary>A question (its whole report) and its answer: null for none, with whether "nothing there" was said; empty for the device's "can't".</summary>
    internal delegate (byte[]? Answer, bool Refused) Answers(byte[] question);

    private readonly List<Receiver> _receivers = [];
    private string _seenPorts = "";
    private long _lastLookMs = long.MinValue / 2;

    /// <summary>
    /// Finds Logitech HID++ ports when the list of ports changed, and every 10 minutes asks again on the places that
    /// gave no answer (a mouse switched on later). Then reads every device found. Returns their batteries.
    /// </summary>
    public List<DeviceBattery> Read(long nowMs)
    {
        var all = Hid.List(v => v == Logitech);
        var ports = all.Where(i => i.UsagePage == 0xFF00 && i.Usage == 0x0002 && i.OutputLength >= 20).ToList();
        string seen = string.Join('|', ports.Select(p => p.Path).Order(StringComparer.Ordinal));
        if (seen != _seenPorts)
        {
            _seenPorts = seen;
            Close();
            foreach (var port in ports)
            {
                if (Hid.Channel.Open(port) is not { } channel)
                {
                    Log.Write("devices", $"Expected to open Logitech port {port.Vendor:x4}:{port.Product:x4} for its devices' batteries; Windows wouldn't open it");
                    continue;
                }
                // Its short-report port, the same interface's other collection ("...&col01" beside "...&col02").
                var shortPort = all.FirstOrDefault(i => i.UsagePage == 0xFF00 && i.Usage == 0x0001 && SameInterface(i.Path, port.Path));
                var receiver = new Receiver(port, channel, shortPort is null ? null : Hid.Channel.Open(shortPort));
                _receivers.Add(receiver);
                Look(receiver, [Own]);
            }
            _lastLookMs = nowMs;
        }
        else
        {
            // One that answered only in part is asked again each round: what it is, is only settled by whole answers.
            foreach (var r in _receivers.Where(r => r.Partial.Count > 0)) Look(r, [.. r.Partial.Keys]);
            if (nowMs - _lastLookMs >= 600_000)
            {
                _lastLookMs = nowMs;
                foreach (var r in _receivers.Where(r => r.Silent.Count > 0)) Look(r, [.. r.Silent]);
            }
        }

        return Readings();
    }

    /// <summary>Every device found, read now. One that's there but can't say how full it is yet (see <see cref="FromVoltage"/>) has no figure.</summary>
    private List<DeviceBattery> Readings()
    {
        var list = new List<DeviceBattery>();
        foreach (var r in _receivers)
            foreach (var d in r.Devices)
            {
                var reading = Battery(r, d);
                bool figure = reading is { HasFigure: true };
                if (!figure && d.Last is { } last) reading = last with { Connected = false };
                if (reading is null) continue;
                if (figure) d.Last = reading;
                list.Add(reading);
            }
        return list;
    }

    /// <summary>For the tests: a made-up port, looked at as a real one is.</summary>
    internal void AddPort(ushort product, Answers answers)
    {
        var r = new Receiver(new Hid.Interface("", Logitech, product, 0xFF00, 0x0002, 20, 20), null, null, answers);
        _receivers.Add(r);
        Look(r, [Own]);
    }

    /// <summary>For the tests: a round of the made-up ports' readings, with what answered in part asked again.</summary>
    internal List<DeviceBattery> Round()
    {
        foreach (var r in _receivers.Where(r => r.Partial.Count > 0)) Look(r, [.. r.Partial.Keys]);
        return Readings();
    }

    /// <summary>
    /// Asks each place on the port for a device, and keeps the ones that answer with a battery. The port's own place comes
    /// first: a device on its cable is the port itself, and some answer whatever place is asked (a G502 LIGHTSPEED on its
    /// cable was seven mice, a user's log 2026-11-30), so there's nothing else to ask it. A port of its own that doesn't
    /// answer yet is asked again, and its other places only once it's known not to be the device.
    /// </summary>
    private void Look(Receiver r, IEnumerable<byte> places)
    {
        var asked = places.ToList();
        if (asked.Remove(Own))
        {
            var found = LookAt(r, Own);
            if (found == Found.Device)
            {
                r.Silent.RemoveWhere(p => p != Own);
                foreach (byte p in r.Partial.Keys.Where(p => p != Own).ToList()) r.Partial.Remove(p);
                if (r.Devices.RemoveAll(d => d.Index != Own) is > 0 and var extra)
                    Log.Write("devices", $"{r.Port.Vendor:x4}:{r.Port.Product:x4} is a device on its cable: {extra} answers from other places left out");
                return;
            }
            if (found == Found.Waiting && !IsReceiver(r.Port.Product)) return;
            if (!r.PlacesAsked) asked = [.. Places];
        }
        if (asked.Count == 0) return;
        r.PlacesAsked = true;
        foreach (byte place in asked) LookAt(r, place);
    }

    // The port's own place (a receiver itself, or a device on its cable), and a receiver's places for its devices.
    private const byte Own = 0xFF;
    private static readonly byte[] Places = [1, 2, 3, 4, 5, 6];

    /// <summary>Logitech's receivers are c5xx (c52b Unifying, c539 and c547 LIGHTSPEED, c548 Bolt); a device's own cable isn't.</summary>
    internal static bool IsReceiver(ushort product) => product >> 8 == 0xC5;

    /// <summary>What a place turned out to be: nothing to go by (empty, asleep, the receiver itself), a device, or one to ask again.</summary>
    private enum Found { Nothing, Device, Waiting }

    private Found LookAt(Receiver r, byte index)
    {
        r.Silent.Remove(index);
        if (r.Devices.Any(d => d.Index == index)) return Found.Device;
        string where = $"{r.Port.Vendor:x4}:{r.Port.Product:x4} place {index}";
        // The protocol version: a device answers 2.0 or later; an empty place, a receiver itself, or an asleep device doesn't.
        var ping = Ask(r, index, 0x00, 1, [0, 0, 0xAA]);
        if (ping is null || ping[4] < 2)
        {
            // A port of its own that said nothing at all may be a device still waking up on its cable.
            int silences = r.Partial.GetValueOrDefault(index) + 1;
            if (index == Own && ping is null && !r.Refused && !IsReceiver(r.Port.Product) && !r.PlacesAsked && silences < PartialRounds)
            {
                r.Partial[index] = silences;
                return Found.Waiting;
            }
            r.Partial.Remove(index);
            if (index != Own) r.Silent.Add(index);
            return Found.Nothing;
        }
        var (name, kind, whole) = NameAndKind(r, index);
        if (kind is null) { r.Partial.Remove(index); return Found.Nothing; } // the receiver itself
        byte? unified = Feature(r, index, 0x1004), status = 0, voltage = 0;
        if (unified == 0) status = Feature(r, index, 0x1000);
        if (unified == 0 && status == 0) voltage = Feature(r, index, 0x1001);
        // With no battery to show, its kind says it's a device and not a receiver that gave none.
        var found = kind == DeviceKind.Other ? Found.Nothing : Found.Device;
        // Its name is part of its reading's id, so a name cut short by a question out of time would make it another
        // device until the next start; and a battery question out of time isn't a device with no battery.
        bool battery = unified is not null && status is not null && voltage is not null;
        if (!whole || !battery)
        {
            int asked = r.Partial[index] = r.Partial.GetValueOrDefault(index) + 1;
            Log.Write("devices", $"Logitech {name} ({where}): expected its {(whole ? "battery feature" : battery ? "name and kind" : "name, kind and battery feature")}; not all came in time (asked {asked} of {PartialRounds})");
            if (asked < PartialRounds) return Found.Waiting;
            if (!battery)
            {
                r.Partial.Remove(index);
                r.Silent.Add(index);
                return found;
            }
        }
        r.Partial.Remove(index);
        if (unified == 0 && status == 0 && voltage == 0)
        {
            Log.Write("devices", $"Logitech {name} ({where}): expected a battery feature (1004, 1000 or 1001); found none");
            return found;
        }
        var device = new Device
        {
            Key = $"logitech/{r.Port.Product:x4}/{index}/{name}", Name = name, Kind = kind.Value, Index = index,
            BatteryFeature = (unified != 0 ? unified : status != 0 ? status : voltage) ?? 0,
            BatteryType = unified != 0 ? (ushort)0x1004 : status != 0 ? (ushort)0x1000 : (ushort)0x1001,
        };
        r.Devices.Add(device);
        Log.Write("devices", $"Logitech {name} ({kind}, {where}): battery from feature {device.BatteryType:x4}");
        return Found.Device;
    }

    /// <summary>The device's name and kind (null: a receiver), and whether all of it came (a question can run out of time while it wakes up).</summary>
    private static (string Name, DeviceKind? Kind, bool Whole) NameAndKind(Receiver channel, byte index)
    {
        string name = NoName;
        DeviceKind? kind = DeviceKind.Other;
        if (Feature(channel, index, 0x0005) is not { } feature) return (name, kind, false);
        if (feature == 0) return (name, kind, true);
        bool whole = false;
        if (Ask(channel, index, feature, 0, []) is { } count && count[4] is > 0 and <= 64 and var length)
        {
            var chars = new List<byte>();
            while (chars.Count < length && Ask(channel, index, feature, 1, [(byte)chars.Count]) is { } part)
            {
                int take = Math.Min(16, length - chars.Count);
                chars.AddRange(part.AsSpan(4, take).ToArray());
                if (take == 0) break;
            }
            whole = chars.Count >= length;
            string text = System.Text.Encoding.UTF8.GetString([.. chars]).TrimEnd('\0', ' ');
            if (text.Length > 0) name = Log.Printable(text);
        }
        if (Ask(channel, index, feature, 2, []) is { } type)
            kind = type[4] switch
            {
                0 or 2 => DeviceKind.Keyboard,
                3 or 4 or 5 => DeviceKind.Mouse,
                7 => null,
                8 => DeviceKind.Headset,
                10 or 11 or 12 => DeviceKind.Controller,
                _ => DeviceKind.Other,
            };
        else whole = false;
        return (name, kind, whole);
    }

    private DeviceBattery? Battery(Receiver r, Device d)
    {
        var a = Ask(r, d.Index, d.BatteryFeature, d.BatteryType == 0x1004 ? (byte)1 : (byte)0, []);
        if (a is null) { d.Volts.Clear(); return null; }
        if (d.BatteryType == 0x1001) return FromVoltage(d, a[4] << 8 | a[5], a[6]);
        var reading = d.BatteryType == 0x1004 ? Unified(a[4], a[5], a[6], a[7]) : Status(a[4], a[6]);
        if (reading is not var (percent, level, charging)) return null;
        // Full on power where it says so (1.22.0: "Full" after 100%), else charging or not.
        var charge = d.BatteryType == 0x1004 ? DeviceCharge.FromUnified(a[6], a[7]) : DeviceCharge.FromStatus(a[6]);
        return new DeviceBattery(d.Key, d.Name, d.Kind, percent, level, charging, true, "Logitech receiver") { Charge = charge };
    }

    /// <summary>
    /// A voltage-only device's reading: the percent estimated from its voltage (averaged over its last 5 readings), said
    /// as an estimate. While it charges the voltage reads high, so its last estimate from before stays, with the bolt;
    /// full on power is 100%.
    /// </summary>
    private static DeviceBattery? FromVoltage(Device d, int millivolts, byte flags)
    {
        var charge = VoltageCharge(flags);
        bool charging = charge != ChargeState.NotCharging;
        if (d.WasCharging != charging) d.Volts.Clear();
        d.WasCharging = charging;
        double? percent;
        if (charge == ChargeState.Full) percent = 100;
        else if (charging) percent = d.Estimate;
        else
        {
            d.Volts.Add(millivolts);
            if (d.Volts.Count > 5) d.Volts.RemoveAt(0);
            percent = d.Estimate = EstimateFromVoltage((int)Math.Round(d.Volts.Average()));
        }
        Trace?.Invoke($"{d.Name}: {millivolts} mV, flags {flags:x2} -> {percent}");
        // Charging since before RigSight started, so no estimate yet: no figure, but it's known to be there (G HUB's is its).
        return new DeviceBattery(d.Key, d.Name, d.Kind, percent, null, charging, true, TrayParts.ViaVoltage) { Charge = charge };
    }

    /// <summary>
    /// Battery Voltage's flags: bit 7 on outside power, then its two low bits say how (0 charging, 1 full, 2 on power
    /// but not charging, 3 a fault).
    /// </summary>
    internal static ChargeState VoltageCharge(byte flags) =>
        (flags & 0x80) == 0 ? ChargeState.NotCharging : (flags & 0x03) switch { 0 => ChargeState.Charging, 1 => ChargeState.Full, _ => ChargeState.NotCharging };

    // A single lithium cell at rest, millivolts to percent (a common published chart for one Li-ion/LiPo cell).
    private static readonly (int Mv, int Percent)[] Cell =
    [
        (3270, 0), (3610, 5), (3690, 10), (3710, 15), (3730, 20), (3750, 25), (3770, 30), (3790, 35), (3800, 40),
        (3820, 45), (3840, 50), (3850, 55), (3870, 60), (3910, 65), (3950, 70), (3980, 75), (4020, 80), (4080, 85),
        (4110, 90), (4150, 95), (4200, 100),
    ];

    /// <summary>
    /// A percent from a voltage, along one lithium cell's chart, in whole percents. An estimate: the device doesn't say
    /// its charge, and every battery differs a little (user's ruling 2026-11-28: estimated, and said so where shown).
    /// </summary>
    internal static double EstimateFromVoltage(int millivolts)
    {
        if (millivolts <= Cell[0].Mv) return 0;
        if (millivolts >= Cell[^1].Mv) return 100;
        for (int i = 1; i < Cell.Length; i++)
            if (millivolts <= Cell[i].Mv)
            {
                var (lowMv, lowP) = Cell[i - 1];
                var (highMv, highP) = Cell[i];
                return Math.Round(lowP + (highP - lowP) * (double)(millivolts - lowMv) / (highMv - lowMv));
            }
        return 100;
    }

    /// <summary>
    /// Unified Battery's status: the charge in percent (0 when the device only gives a level), the level's flags
    /// (8 full, 4 good, 2 low, 1 critical), the charging state (0 discharging, 1 charging, 2 charging slowly, 3 full on
    /// power, 4 a charging fault) and whether outside power is there.
    /// </summary>
    internal static (double? Percent, BatteryLevel? Level, bool? Charging)? Unified(byte percent, byte flags, byte state, byte power)
    {
        bool charging = state is 1 or 2 or 3 || power != 0;
        if (percent is > 0 and <= 100) return (percent, null, charging);
        BatteryLevel? level = (flags & 8) != 0 ? BatteryLevel.Full : (flags & 4) != 0 ? BatteryLevel.Medium
            : (flags & 3) != 0 ? BatteryLevel.Low : null;
        return level is null ? null : (null, level, charging);
    }

    /// <summary>Battery Status's level in percent and its state (0 discharging, 1 charging, 2 almost full, 3 full, 4 charging slowly, 5-6 faults).</summary>
    internal static (double? Percent, BatteryLevel? Level, bool? Charging)? Status(byte percent, byte state) =>
        percent is > 0 and <= 100 ? (percent, null, state is 1 or 2 or 3 or 4) : null;

    /// <summary>The place of a feature on the device: 0 when it hasn't it (or says it can't say), null when no answer came.</summary>
    private static byte? Feature(Receiver channel, byte index, ushort id)
    {
        var a = Send(channel, index, 0x00, 0, [(byte)(id >> 8), (byte)id]);
        return a is null ? null : a.Length == 0 ? (byte)0 : a[4];
    }

    /// <summary>
    /// One question, as a long report; its answer (the whole report), or null when the device says it can't, the
    /// receiver says nothing is there (a short "8F" report), or nothing comes in time (off, asleep, out of range).
    /// </summary>
    private static byte[]? Ask(Receiver r, byte index, byte feature, byte function, ReadOnlySpan<byte> args) =>
        Send(r, index, feature, function, args) is { Length: > 0 } a ? a : null;

    /// <summary>As <see cref="Ask"/>, with the device's own "can't" told apart: an empty answer.</summary>
    private static byte[]? Send(Receiver r, byte index, byte feature, byte function, ReadOnlySpan<byte> args)
    {
        var q = new byte[20];
        q[0] = 0x11; q[1] = index; q[2] = feature; q[3] = (byte)(function << 4 | Software);
        args.CopyTo(q.AsSpan(4));
        r.Refused = false;
        if (r.Made is { } made)
        {
            var (answer, refused) = made(q);
            r.Refused = refused;
            return answer;
        }
        if (!r.Channel!.Send(q)) return null;
        long started = Environment.TickCount64;
        try { return Wait(r, q, index, feature); }
        finally { Trace?.Invoke($"{index:x2} {feature:x2} {function}: {Environment.TickCount64 - started} ms"); }
    }

    /// <summary>For a probe run by hand: each question and how long its answer took.</summary>
    internal static Action<string>? Trace;

    private static byte[]? Wait(Receiver r, byte[] q, byte index, byte feature)
    {
        using var cts = new CancellationTokenSource(AnswerMs);
        var longRead = r.Channel!.ReceiveAsync(cts.Token);
        var shortRead = r.Short?.ReceiveAsync(cts.Token);
        try
        {
            while (true)
            {
                var done = shortRead is null ? longRead : Task.WhenAny(longRead, shortRead).GetAwaiter().GetResult();
                if (done.GetAwaiter().GetResult() is not { } a) return null; // out of time
                if (done == longRead)
                {
                    if (a.Length >= 20 && a[0] == 0x11 && a[1] == index)
                    {
                        if (a[2] == feature && a[3] == q[3]) return a;
                        if (a[2] == 0xFF && a[3] == feature && a[4] == q[3]) { r.Refused = true; return []; } // the device's "can't"
                    }
                    longRead = r.Channel.ReceiveAsync(cts.Token);
                }
                else
                {
                    if (a.Length >= 5 && a[0] == 0x10 && a[1] == index && a[2] == 0x8F && a[3] == feature && a[4] == q[3]) { r.Refused = true; return null; }
                    shortRead = r.Short!.ReceiveAsync(cts.Token);
                }
            }
        }
        finally
        {
            // The reads still waiting end here, before the next question starts its own.
            cts.Cancel();
            longRead.Wait(500);
            shortRead?.Wait(500);
        }
    }

    /// <summary>
    /// Whether two collections' paths are the same interface: they differ only in "colNN" and the collection's number at
    /// the end of the instance ("...&amp;mi_02&amp;col02#8&amp;38b98d31&amp;0&amp;0001#" beside "...&amp;col01#8&amp;38b98d31&amp;0&amp;0000#").
    /// </summary>
    internal static bool SameInterface(string a, string b)
    {
        static string Strip(string p) => System.Text.RegularExpressions.Regex.Replace(p.ToLowerInvariant(), @"&col[0-9a-f]{2}#(.*)&[0-9a-f]{4}#", "#$1#");
        return Strip(a) == Strip(b);
    }

    private void Close()
    {
        foreach (var r in _receivers) r.Dispose();
        _receivers.Clear();
    }

    public void Dispose() => Close();
}
