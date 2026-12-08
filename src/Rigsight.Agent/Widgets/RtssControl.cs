using System.Diagnostics;
using System.Text.Json;
using Microsoft.Win32;
using Rigsight.Core;

namespace Rigsight.Agent.Widgets;

/// <summary>One RivaTuner setting RigSight changed while the overlay was on, to be put back when it's turned off.</summary>
internal sealed class RtssChange
{
    /// <summary>"" for Global, else a game's profile by its exe.</summary>
    public string Profile { get; set; } = "";
    public string Section { get; set; } = "";
    public string Key { get; set; } = "";
    /// <summary>What it held before, as written; null when it wasn't there (put back by taking it out again).</summary>
    public string? Before { get; set; }
    public string Ours { get; set; } = "";
    /// <summary>The profile file's creation time (UTC ticks) when it was changed: another time means it was made again since.</summary>
    public long Created { get; set; }
    /// <summary>Its last-write time (UTC ticks) right after the change.</summary>
    public long Written { get; set; }
    /// <summary>
    /// Saved before the helper was run and not yet confirmed by its answer (it may have been ended, or the agent with it):
    /// the next look reads the file to settle it (<see cref="RtssPlan.Settle"/>).
    /// </summary>
    public bool Pending { get; set; }

    public string Id => RtssPlan.Id(Profile, Section, Key);
    public override string ToString() => $"{RtssPlan.NameOf(Profile)} {Key} {Before ?? "(none)"} → {Ours}";
}

/// <summary>
/// What RigSight changed in RivaTuner for one person's agent, kept for the whole PC (RivaTuner's profiles are the PC's) where
/// only an admin can write (<see cref="RtssRecordStore"/>), so it survives updates and the uninstaller can put it back.
/// </summary>
internal sealed class RtssRecords
{
    /// <summary>RTSS.exe and its version when the changes were made: either different later means RivaTuner was reinstalled.</summary>
    public string RtssExe { get; set; } = "";
    public string RtssVersion { get; set; } = "";
    public List<RtssChange> Changes { get; set; } = [];
    /// <summary>
    /// Settings the person set back in RivaTuner while the overlay was on (<see cref="RtssPlan.Id"/>): left as they are until
    /// the overlay is turned off.
    /// </summary>
    public List<string> LeftAlone { get; set; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsEmpty => Changes.Count == 0 && LeftAlone.Count == 0;
}

/// <summary>What to do in RivaTuner's profiles, worked out from how they are now and what was changed before.</summary>
internal sealed record RtssApplyPlan(List<RtssEdit> Edits, List<(RtssChange Change, string Why)> Dropped, List<string> OffGames, List<string> Notes)
{
    /// <summary>Global turns RivaTuner's on-screen display off ([OSD] EnableOSD = 0): the overlay can't show through it.</summary>
    public bool GlobalOsdOff { get; init; }
}

internal sealed record RtssRestorePlan(List<RtssEdit> Edits, List<RtssChange> Restoring, List<(RtssChange Change, string Why)> Dropped);

/// <summary>
/// Which of RivaTuner's settings change while the overlay is on, and which go back when it's off (the owner, 2026-12-08:
/// "we control the whole of RivaTuner ... we can just do it ourselves"). Only one: RivaTuner's own frame rate ("Show own
/// statistics", [OSD] EnableStat) is turned off in Global and in every game's own profile that turns it on, since it draws
/// itself where the overlay's text ends. Global's on-screen display ([OSD] EnableOSD) off is only said (the lead: turned on,
/// it would show MSI Afterburner's display in every app too). A game whose own profile turns RivaTuner off (its on-screen
/// display, or its detection, [Hooking] EnableHooking = 0, "Application detection level: None") is the person's choice,
/// often for anti-cheat: it's only listed. Everything else (position, colours, zoom, coordinate space, rendering mode
/// "Implementation", detection level) stays theirs.
/// </summary>
internal static class RtssPlan
{
    internal const string Osd = "OSD", Stat = "EnableStat", OsdOn = "EnableOSD", Hooking = "Hooking", Hook = "EnableHooking";

    internal static string Id(string profile, string section, string key) => $"{profile}|{section}|{key}".ToLowerInvariant();

    internal static string NameOf(string profile) => profile.Length == 0 ? "Global" : profile;

    /// <summary>While the overlay is on: the edits still to make, the records the person overruled, and the games RivaTuner is off in.</summary>
    /// <param name="skip">An edit not to plan now (one that failed before, until its file is written again).</param>
    internal static RtssApplyPlan Apply(RtssSnapshot s, RtssRecords r, Func<RtssEdit, RtssProfile, bool>? skip = null)
    {
        var edits = new List<RtssEdit>();
        var dropped = new List<(RtssChange, string)>();
        var notes = new List<string>();

        // What was changed before: still RigSight's value, or the person's own again (then theirs until the overlay goes off).
        foreach (var c in r.Changes)
        {
            var p = s.Find(c.Profile);
            if (p is null) dropped.Add((c, "its profile is gone"));
            else if (p.Created != c.Created) dropped.Add((c, "its profile was made again"));
            else if (RtssProfiles.Raw(p.Text, c.Section, c.Key) is var now && !RtssProfiles.Same(now, c.Ours))
                dropped.Add((c, $"set to {now ?? "nothing"} in RivaTuner since"));
        }
        var kept = r.Changes.Where(c => !dropped.Any(d => d.Item1 == c)).Select(c => c.Id).ToHashSet();
        var left = r.LeftAlone.Concat(dropped.Where(d => d.Item2.StartsWith("set to", StringComparison.Ordinal)).Select(d => d.Item1.Id)).ToHashSet();
        bool Ours(string profile, string key) => kept.Contains(Id(profile, Osd, key)) || left.Contains(Id(profile, Osd, key));

        // An edit the helper would refuse (a profile named like a path), one in a UTF-16 file, or one that failed before
        // and whose file hasn't been written since: not planned, said once.
        void Plan(RtssProfile p, string? expect)
        {
            var edit = new RtssEdit { Profile = p.Name, Section = Osd, Key = Stat, Expect = expect, Value = "0" };
            if (RtssEdits.Refuse(edit) is { } why) notes.Add($"RivaTuner's profile \"{p.Name}\" is left as it is: {why}");
            else if (skip?.Invoke(edit, p) != true) edits.Add(edit);
        }

        bool osdOff;
        if (s.Global is { Utf16: true })
        {
            notes.Add("RivaTuner's Global profile is saved as UTF-16: left as it is");
            osdOff = false;
        }
        else if (s.Global is { } g)
        {
            // Global's own value, else the template's (RivaTuner's defaults).
            string? stat = RtssProfiles.Raw(g.Text, Osd, Stat);
            if (!Ours("", Stat) && RtssProfiles.Parse(stat ?? Template(s, Stat)) is int on && on != 0) Plan(g, stat);
            osdOff = RtssProfiles.Parse(RtssProfiles.Raw(g.Text, Osd, OsdOn) ?? Template(s, OsdOn)) == 0;
        }
        else
        {
            if (RtssProfiles.Parse(Template(s, Stat)) is int on && on != 0)
                // RivaTuner writes Global the first time a setting is changed in it; one made here could miss what it puts there.
                notes.Add("RivaTuner has no Global profile yet and its defaults show its own frame rate: left as they are");
            osdOff = RtssProfiles.Parse(Template(s, OsdOn)) == 0;
        }

        var off = new List<string>();
        foreach (var game in s.Games)
        {
            // Saved as UTF-16 (Windows reads it, this doesn't): nothing known of it, nothing changed.
            if (game.Utf16) { notes.Add($"RivaTuner's profile {game.Name} is saved as UTF-16: left as it is"); continue; }
            string? stat = RtssProfiles.Raw(game.Text, Osd, Stat);
            // Only a game that turns it on itself: one without the setting follows Global.
            if (!Ours(game.Name, Stat) && RtssProfiles.Parse(stat) is int on && on != 0) Plan(game, stat);
            if (RtssProfiles.Find(game.Text, Osd, OsdOn) == 0 || RtssProfiles.Find(game.Text, Hooking, Hook) == 0) off.Add(game.Name);
        }
        return new RtssApplyPlan(edits, dropped, off, notes) { GlobalOsdOff = osdOff };
    }

    /// <summary>
    /// Changes saved before the helper ran and never confirmed (it was ended, or the agent was): settled by what the file
    /// holds now. RigSight's value: it was written (kept, to be put back later). The value from before: it wasn't (forgotten).
    /// Anything else: the person's (forgotten, and left alone while the overlay is on). Returns what happened, for the log.
    /// </summary>
    internal static List<string> Settle(RtssSnapshot s, RtssRecords r)
    {
        var said = new List<string>();
        foreach (var c in r.Changes.Where(c => c.Pending).ToList())
        {
            var p = s.Find(c.Profile);
            string? now = p is null ? null : RtssProfiles.Raw(p.Text, c.Section, c.Key);
            if (p is not null && RtssProfiles.Same(now, c.Ours))
            {
                (c.Pending, c.Created, c.Written) = (false, p.Created, p.Written);
                said.Add($"{c} was written before the helper's answer was lost: kept, to be put back");
                continue;
            }
            r.Changes.Remove(c);
            if (p is null) said.Add($"{c} wasn't confirmed and its profile is gone: forgotten");
            else if (RtssProfiles.Same(now, c.Before)) said.Add($"{c} wasn't written: forgotten");
            else
            {
                if (!r.LeftAlone.Contains(c.Id)) r.LeftAlone.Add(c.Id);
                said.Add($"{c} wasn't confirmed and holds {now ?? "nothing"}: the person's, left as it is until the overlay is turned off");
            }
        }
        return said;
    }

    private static string? Template(RtssSnapshot s, string key) => s.Template is { } t ? RtssProfiles.Raw(t, Osd, key) : null;

    /// <summary>
    /// The overlay is off: each change goes back where it still holds RigSight's value. One the person changed since, or
    /// whose profile is gone or was made again, is theirs now and stays as it is.
    /// </summary>
    internal static RtssRestorePlan Restore(RtssSnapshot s, RtssRecords r)
    {
        var edits = new List<RtssEdit>();
        var restoring = new List<RtssChange>();
        var dropped = new List<(RtssChange, string)>();
        foreach (var c in r.Changes)
        {
            var p = s.Find(c.Profile);
            if (p is null) dropped.Add((c, "its profile is gone"));
            else if (p.Created != c.Created) dropped.Add((c, "its profile was made again"));
            else if (RtssProfiles.Raw(p.Text, c.Section, c.Key) is var now && RtssProfiles.Same(now, c.Before))
                dropped.Add((c, "it's already back as it was"));
            else if (!RtssProfiles.Same(now, c.Ours))
                dropped.Add((c, $"set to {now ?? "nothing"} in RivaTuner since"));
            else
            {
                edits.Add(new RtssEdit { Profile = c.Profile, Section = c.Section, Key = c.Key, Expect = now, Value = c.Before });
                restoring.Add(c);
            }
        }
        return new RtssRestorePlan(edits, restoring, dropped);
    }

    /// <summary>
    /// The records belong to a RivaTuner installed in another folder than the one there now: its profiles aren't the ones
    /// they're about, so they're dropped without putting anything back. Another version in the same folder keeps them
    /// (an update keeps the profiles); a profile made again is caught by its own creation time. Null when they still fit.
    /// </summary>
    internal static string? Stale(RtssRecords r, string exe)
    {
        if (r.IsEmpty || r.RtssExe.Length == 0) return null;
        string Folder(string e) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetDirectoryName(e) ?? e));
        return string.Equals(Folder(r.RtssExe), Folder(exe), StringComparison.OrdinalIgnoreCase) ? null : $"RivaTuner is now in {Folder(exe)}, not {Folder(r.RtssExe)}";
    }

    /// <summary>Only the games among <paramref name="exes"/>, by the names the app shows (the rest, like Discord or a browser, RivaTuner's own pre-made profiles turn off).</summary>
    internal static List<string> GamesOnly(IEnumerable<string> exes, Func<string, (string Name, bool Game)?> app) =>
        [.. exes.Select(app).Where(a => a is { Game: true }).Select(a => a!.Value.Name)];

    /// <summary>RTSS.exe's version as its file says ("7.3.7"); "" when it can't be read.</summary>
    internal static string VersionOf(string exe)
    {
        try { return FileVersionInfo.GetVersionInfo(exe) is { } v ? (v.ProductVersion ?? v.FileVersion ?? "").Trim() : ""; }
        catch (FileNotFoundException) { return ""; }
    }
}

/// <summary>
/// Where <see cref="RtssRecords"/> are kept: HKLM\SOFTWARE\Rigsight, one value per person's agent ("RivaTuner S-1-5-21-…",
/// a test copy's with its suffix), JSON. Only an admin can write there, as only an elevated agent changes RivaTuner; every
/// update keeps it; the uninstaller reads them all before it takes the key away.
/// </summary>
internal sealed class RtssRecordStore(Func<string, string?> read, Action<string, string?> write, Func<IEnumerable<string>> names)
{
    internal const string Prefix = "RivaTuner";
    private const string Key = @"SOFTWARE\Rigsight";

    /// <summary>This agent's own value name: the person, and a test copy's suffix.</summary>
    internal static string Owner { get; } = $"{Prefix} {CurrentSid()}{RigsightPaths.InstanceSuffix}";

    private static string CurrentSid()
    {
        using var me = System.Security.Principal.WindowsIdentity.GetCurrent();
        return me.User?.Value ?? "unknown";
    }

    internal static RtssRecordStore Registry { get; } = new(
        name => { using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(Key); return k?.GetValue(name) as string; },
        (name, value) =>
        {
            using var k = Microsoft.Win32.Registry.LocalMachine.CreateSubKey(Key);
            if (value is null) k.DeleteValue(name, throwOnMissingValue: false);
            else k.SetValue(name, value, RegistryValueKind.String);
        },
        () => { using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(Key); return k?.GetValueNames() ?? []; });

    public RtssRecords Load(string owner)
    {
        try
        {
            return read(owner) is { Length: > 0 } json ? JsonSerializer.Deserialize(json, RtssJson.Default.RtssRecords) ?? new() : new();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Write("overlay", $"What RigSight changed in RivaTuner couldn't be read ({ex.Message})");
            return new();
        }
    }

    /// <summary>Saves them; empty ones are taken away. False when they couldn't be written (said in the log).</summary>
    public bool Save(string owner, RtssRecords records)
    {
        try
        {
            write(owner, records.IsEmpty ? null : JsonSerializer.Serialize(records, RtssJson.Default.RtssRecords));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Write("overlay", $"What RigSight changed in RivaTuner couldn't be saved ({ex.Message})");
            return false;
        }
    }

    /// <summary>
    /// How far this person's overlay has come since 1.27, kept beside the records ("Overlay shown S-1-5-21-…"): 0 never shown,
    /// 1 shown at least once (from then on RivaTuner is looked after while the overlay is on), 2 and the one-time
    /// notification was sent. Not under <see cref="Prefix"/>, so it's never taken for records.
    /// </summary>
    public int Stage(string owner)
    {
        try { return int.TryParse(read(StageName(owner)), out int n) ? n : 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return 0; }
    }

    public void SetStage(string owner, int stage)
    {
        try { write(StageName(owner), stage.ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Write("overlay", $"That the overlay was shown couldn't be saved ({ex.Message})");
        }
    }

    internal static string StageName(string owner) => "Overlay shown" + (owner.StartsWith(Prefix, StringComparison.Ordinal) ? owner[Prefix.Length..] : " " + owner);

    /// <summary>Every agent's records on this PC (the uninstaller puts them all back).</summary>
    public IEnumerable<string> Owners()
    {
        try { return names().Where(n => n.StartsWith(Prefix + " ", StringComparison.Ordinal)).ToList(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return []; }
    }
}

/// <summary>
/// Runs <see cref="RtssPlan"/> for the agent: while the overlay is on and RivaTuner runs, its own frame rate is kept off
/// (looked at again when RivaTuner starts, when a profile is added or written, and every few minutes, by the files' times);
/// when the overlay is turned off, or the agent starts with it off and changes are still on record, they go back. Each
/// change is made by the short-lived elevated helper (<see cref="RtssEdits"/>), on a worker thread, one look at a time.
/// Only with admin rights (RivaTuner's folder is in Program Files); without them the Overlay page keeps its note instead.
/// </summary>
internal sealed class RtssControl : IDisposable
{
    /// <summary>What the controller works with (the tests give their own).</summary>
    internal sealed record Host(Func<string?> FindExe, Func<bool> IsRunning, Func<string, string> VersionOf,
        Func<RtssRequest, RtssResult?> Run, RtssRecordStore Store, string Owner)
    {
        /// <summary>RTSS.exe is where only admins can change it (Program Files): nothing elsewhere is changed with admin rights.</summary>
        public Func<string, bool> Trusted { get; init; } = RtssSetup.InTrustedFolder;
    }

    internal static Host Windows => new(Rtss.FindExe, Rtss.IsRunning, RtssPlan.VersionOf, RtssEdits.RunChild, RtssRecordStore.Registry, RtssRecordStore.Owner);

    private readonly Host _host;
    private readonly object _gate = new();
    private readonly System.Threading.Timer? _timer;
    private bool _busy, _again, _force, _on;
    private string _why = "";
    private string? _lastLook;
    // The overlay was shown (see NoteShown), and whether that's on record for this person.
    private volatile bool _markShown, _shown;
    private int _ticks;
    private volatile bool _changed;

    /// <summary>How often the profiles' times are looked at, and every how many looks the profiles are read whatever they say.</summary>
    internal const int LookSeconds = 30, ReadEvery = 10;

    /// <param name="manages">The agent has admin rights (and, for a test copy, an "rtss-manage" file in its data folder).</param>
    public RtssControl(bool manages, Host? host = null, bool timer = true)
    {
        Manages = manages;
        _host = host ?? Windows;
        if (manages && timer) _timer = new System.Threading.Timer(_ => Tick(), null, LookSeconds * 1000, LookSeconds * 1000);
    }

    /// <summary>RigSight looks after RivaTuner's settings on this PC (see the class).</summary>
    public bool Manages { get; }

    /// <summary>Profiles whose own settings turn RivaTuner off (exe names, games or not), as last read; empty until then.</summary>
    public IReadOnlyList<string> OffGames { get; private set; } = [];

    /// <summary>Global turns RivaTuner's on-screen display off, as last read (the page says so; RigSight leaves it).</summary>
    public bool GlobalOsdOff { get; private set; }

    /// <summary>The overlay has been shown on this PC for this person since 1.27: RivaTuner is looked after while it's on.</summary>
    public bool Shown => _shown;

    // Edits that failed (by profile and setting), with their file's last-write time then: not tried again until it changes.
    private readonly Dictionary<string, long> _failed = [];

    /// <summary>
    /// The first change RigSight made in RivaTuner for this person (said once, ever): the agent puts a quiet note in the
    /// notifications list. Raised on the worker thread.
    /// </summary>
    public event Action? FirstChange;

    /// <summary>
    /// The overlay was shown (its shortcut, the tray menu, back on): RivaTuner is looked after only once it has been, at least
    /// once on this PC for this person (the owner, 2026-12-08: not merely because the overlay's switch is on by default).
    /// Kept for good, then the profiles are looked at.
    /// </summary>
    public void MarkShown(bool overlayOn)
    {
        if (!Manages || _shown) return;
        NoteShown();
        Queue(overlayOn, "the overlay was shown", force: true);
    }

    /// <summary>Notes that it was shown, for the next look (the tests call it, then look themselves).</summary>
    internal void NoteShown() => _markShown = true;

    /// <summary>Whether <see cref="OffGames"/> changed since the last ask (the agent tells the app then).</summary>
    public bool TakeChanged() { bool was = _changed; _changed = false; return was; }

    /// <summary>
    /// Looks at RivaTuner's profiles soon, on a worker thread: keeps its own frame rate off while <paramref name="overlayOn"/>,
    /// puts back what was changed while it isn't. Asks that come while a look is going are folded into one more.
    /// </summary>
    public void Check(bool overlayOn, string why) => Queue(overlayOn, why, force: true);

    private void Tick()
    {
        bool on;
        lock (_gate) on = _on;
        Queue(on, "a regular look", force: ++_ticks % ReadEvery == 0);
    }

    private void Queue(bool overlayOn, string why, bool force)
    {
        if (!Manages) return;
        lock (_gate)
        {
            _on = overlayOn;
            _why = why;
            _force |= force;
            if (_busy) { _again = true; return; }
            _busy = true;
        }
        Task.Run(Run);
    }

    private void Run()
    {
        while (true)
        {
            bool on, force;
            string why;
            lock (_gate) { (on, why, force) = (_on, _why, _force); _force = false; _again = false; }
            try { Look(on, why, force); }
            catch (Exception ex) { Log.Error("overlay", ex); }
            lock (_gate)
            {
                if (!_again) { _busy = false; return; }
            }
        }
    }

    /// <summary>One look (the worker's; called directly by the tests).</summary>
    internal void Look(bool on, string why, bool force)
    {
        if (_markShown)
        {
            _markShown = false;
            if (_host.Store.Stage(_host.Owner) < 1)
            {
                _host.Store.SetStage(_host.Owner, 1);
                Log.Write("overlay", "The overlay was shown for the first time: from now on RivaTuner's own frame rate is kept off while it's on");
            }
            if (!_shown) _changed = true;
            _shown = true;
        }
        if (!_shown && _host.Store.Stage(_host.Owner) >= 1) (_shown, _changed) = (true, true);
        // Never shown yet: its switch being on (as it is by default) isn't using it, so RivaTuner is left as it is.
        if (on && !_shown)
        {
            LogOnce("The overlay hasn't been shown yet: RivaTuner's settings are left as they are until it is");
            on = false;
        }
        string? exe = _host.FindExe();
        if (exe is null || Path.GetDirectoryName(exe) is not { } dir) { SetOff([], false); return; }
        // Nothing is changed with admin rights where anyone could put a file, or through a link to elsewhere.
        if (!_host.Trusted(exe)) { LogOnce($"RivaTuner was found outside Program Files ({dir}): its settings are left as they are"); return; }
        try
        {
            if (RtssEdits.Linked(dir) is { } link) { LogOnce($"{link}: RivaTuner's settings are left as they are"); return; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return; }
        bool running = _host.IsRunning();
        // Nothing changed in the folder, the overlay or RivaTuner running since the last look: nothing to do.
        string look;
        try { look = $"{on}|{running}|{exe}|{RtssProfiles.Fingerprint(dir)}"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { look = ""; }
        if (!force && look.Length > 0 && look == _lastLook) return;

        var records = _host.Store.Load(_host.Owner);
        string version = _host.VersionOf(exe);
        if (RtssPlan.Stale(records, exe) is { } stale)
        {
            Log.Write("overlay", $"{stale}: what RigSight had changed in RivaTuner before ({string.Join("; ", records.Changes)}) is forgotten, nothing put back");
            records = new RtssRecords();
            _host.Store.Save(_host.Owner, records);
        }

        RtssSnapshot snapshot;
        try { snapshot = RtssProfiles.Read(dir); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("overlay", $"RivaTuner's profiles couldn't be read ({ex.Message}): looked at again later");
            return;
        }

        // Changes saved before a helper whose answer never came: settled by what the files hold now.
        if (records.Changes.Any(c => c.Pending))
        {
            foreach (var line in RtssPlan.Settle(snapshot, records)) Log.Write("overlay", $"RivaTuner's {line}");
            _host.Store.Save(_host.Owner, records);
        }
        if (on) KeepOn(snapshot, records, exe, version, running, why);
        else PutBack(snapshot, records, running, why);
        _lastLook = look;
        // Read again after the edits: what's on record and on disk now is what the next look compares with.
        try { _lastLook = $"{on}|{running}|{exe}|{RtssProfiles.Fingerprint(dir)}"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void KeepOn(RtssSnapshot snapshot, RtssRecords records, string exe, string version, bool running, string why)
    {
        var plan = RtssPlan.Apply(snapshot, records,
            (e, p) => _failed.TryGetValue(RtssPlan.Id(e.Profile, e.Section, e.Key), out long w) && w == p.Written);
        SetOff(plan.OffGames, plan.GlobalOsdOff);
        bool save = false;
        foreach (var (change, reason) in plan.Dropped)
        {
            records.Changes.Remove(change);
            // Set back by the person: theirs until the overlay is turned off. A profile gone or made again: nothing to keep.
            if (reason.StartsWith("set to", StringComparison.Ordinal))
            {
                if (!records.LeftAlone.Contains(change.Id)) records.LeftAlone.Add(change.Id);
                Log.Write("overlay", $"RivaTuner's {Describe(change)} was {reason}: left as it is until the overlay is turned off");
            }
            else Log.Write("overlay", $"RivaTuner's {Describe(change)}: {reason}, so nothing to put back there");
            save = true;
        }
        foreach (var note in plan.Notes) LogOnce(note);
        // RivaTuner isn't running: nothing changes until it starts (it reads its profiles then, and so does this).
        bool first = false;
        if (plan.Edits.Count > 0 && running)
        {
            // Saved before the helper runs: if its answer is lost (ended, or the agent with it), the next look settles them.
            var pending = plan.Edits.Select(e => new RtssChange
            {
                Profile = e.Profile, Section = e.Section, Key = e.Key, Before = e.Expect, Ours = e.Value!, Pending = true,
                Created = snapshot.Find(e.Profile)?.Created ?? 0,
            }).ToList();
            records.Changes.AddRange(pending);
            (records.RtssExe, records.RtssVersion) = (exe, version);
            _host.Store.Save(_host.Owner, records);
            var result = _host.Run(new RtssRequest { Dir = snapshot.Dir, Edits = plan.Edits, Reload = true });
            for (int i = 0; i < plan.Edits.Count; i++)
            {
                var (e, c) = (plan.Edits[i], pending[i]);
                var r = result is not null && i < result.Edits.Count ? result.Edits[i] : null;
                if (r is null) continue; // no answer: settled at the next look
                if (r.Outcome == "done")
                {
                    (c.Pending, c.Created, c.Written) = (false, r.Created, r.Written);
                    Log.Write("overlay", $"While the overlay is on: RivaTuner's {Describe(e.Profile, e.Key)} {e.Expect ?? "(none)"} → {e.Value} ({why})");
                    first = true;
                    continue;
                }
                records.Changes.Remove(c);
                if (r.Outcome is "failed" or "refused" && snapshot.Find(e.Profile) is { } p)
                {
                    // Not tried again until the file is written again (RivaTuner, the person): said once.
                    _failed[c.Id] = p.Written;
                    Log.Write("overlay", $"RivaTuner's {Describe(e.Profile, e.Key)} couldn't be changed ({r.Outcome}{(r.Error is null ? "" : $": {r.Error}")}): not tried again until that profile is written again");
                }
                else Log.Write("overlay", $"RivaTuner's {Describe(e.Profile, e.Key)} wasn't changed: {r.Outcome}{(r.Found is null ? "" : $", it holds {r.Found}")}");
            }
            save = true;
        }
        if (save || records.Changes.Count > 0 && (records.RtssExe != exe || records.RtssVersion != version))
        {
            (records.RtssExe, records.RtssVersion) = (exe, version);
            _host.Store.Save(_host.Owner, records);
        }
        // The first change ever for this person: said once, quietly (the page says it too, once).
        if (first && _host.Store.Stage(_host.Owner) < 2)
        {
            _host.Store.SetStage(_host.Owner, 2);
            try { FirstChange?.Invoke(); }
            catch (Exception ex) { Log.Error("overlay", ex); }
        }
    }

    private void PutBack(RtssSnapshot snapshot, RtssRecords records, bool running, string why)
    {
        var plan = RtssPlan.Restore(snapshot, records);
        var look = RtssPlan.Apply(snapshot, new RtssRecords());
        SetOff(look.OffGames, look.GlobalOsdOff);
        if (records.IsEmpty) return;
        foreach (var (change, reason) in plan.Dropped)
            Log.Write("overlay", $"RivaTuner's {Describe(change)} isn't put back: {reason}");
        var stillOwed = new List<RtssChange>();
        if (plan.Edits.Count > 0)
        {
            var result = _host.Run(new RtssRequest { Dir = snapshot.Dir, Edits = plan.Edits, Reload = running });
            for (int i = 0; i < plan.Edits.Count; i++)
            {
                var (e, c) = (plan.Edits[i], plan.Restoring[i]);
                var r = result is not null && i < result.Edits.Count ? result.Edits[i] : null;
                if (r?.Outcome == "done") Log.Write("overlay", $"Put back RivaTuner's {Describe(e.Profile, e.Key)} {e.Expect} → {e.Value ?? "(none, as before)"} ({why})");
                else if (r?.Outcome is "changed" or "missing") Log.Write("overlay", $"RivaTuner's {Describe(e.Profile, e.Key)} isn't put back: {(r.Outcome == "missing" ? "its profile is gone" : $"it holds {r.Found ?? "nothing"} now")}");
                else
                {
                    // Couldn't be run, or the file was busy: kept on record and tried again at the next look.
                    stillOwed.Add(c);
                    Log.Write("overlay", $"RivaTuner's {Describe(e.Profile, e.Key)} couldn't be put back yet{(r?.Error is null ? "" : $" ({r.Error})")}: tried again later");
                }
            }
        }
        records.Changes = stillOwed;
        records.LeftAlone.Clear();
        _host.Store.Save(_host.Owner, records);
        _failed.Clear();
    }

    private readonly HashSet<string> _said = [];

    private void LogOnce(string line)
    {
        if (_said.Add(line)) Log.Write("overlay", line);
    }

    private void SetOff(IReadOnlyList<string> games, bool globalOsdOff)
    {
        if (globalOsdOff != GlobalOsdOff)
        {
            GlobalOsdOff = globalOsdOff;
            _changed = true;
            Log.Write("overlay", globalOsdOff ? "RivaTuner's Global profile turns its on-screen display off (EnableOSD 0): the overlay can't show through it in games, left as it is"
                : "RivaTuner's on-screen display is on in its Global profile");
        }
        if (games.SequenceEqual(OffGames, StringComparer.OrdinalIgnoreCase)) return;
        OffGames = games;
        _changed = true;
        Log.Write("overlay", games.Count == 0 ? "No RivaTuner profile of its own turns it off for an app"
            : $"RivaTuner is turned off in its own profile for {string.Join(", ", games)} (its display or detection): left as it is");
    }

    private static string Describe(RtssChange c) => Describe(c.Profile, c.Key);

    private static string Describe(string profile, string key) => $"{(key == RtssPlan.Stat ? "own frame rate" : key)} ({key}) in {RtssPlan.NameOf(profile)}";

    public void Dispose() => _timer?.Dispose();

    // ── The uninstaller ──

    /// <summary>
    /// <c>Rigsight.Agent.exe --restore-rtss</c>, run by the uninstaller with admin rights after every agent has stopped: what
    /// every agent on this PC changed goes back, under the same rules (only where it still holds RigSight's value). Exit code
    /// 0, or 1 without admin rights.
    /// </summary>
    internal static int RestoreAll(Host host)
    {
        var owners = host.Store.Owners().ToList();
        if (owners.Count == 0) return 0;
        string? exe = host.FindExe();
        bool running = exe is not null && host.IsRunning();
        foreach (var owner in owners)
        {
            var records = host.Store.Load(owner);
            if (records.IsEmpty) { host.Store.Save(owner, records); continue; }
            if (exe is null || Path.GetDirectoryName(exe) is not { } dir)
            {
                Log.Write("overlay", $"Uninstall: RivaTuner isn't installed any more, so nothing of {records.Changes.Count} change(s) is put back");
                host.Store.Save(owner, new RtssRecords());
                continue;
            }
            if (RtssPlan.Stale(records, exe) is { } stale)
            {
                Log.Write("overlay", $"Uninstall: {stale}, so nothing is put back ({string.Join("; ", records.Changes)})");
                host.Store.Save(owner, new RtssRecords());
                continue;
            }
            var control = new RtssControl(true, host with { Owner = owner }, timer: false);
            control.Look(on: false, "uninstall", force: true);
        }
        return 0;
    }
}
