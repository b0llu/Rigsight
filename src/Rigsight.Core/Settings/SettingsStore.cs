using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rigsight.Core.Settings;

/// <summary>
/// The settings file's reading and writing, made when RigSight is built (System.Text.Json's source generator) instead of
/// worked out by reflection at the first read: built ahead with the rest of the program, opening doesn't wait for it to be
/// compiled (measured 2026-11-06: about half a second on the window's thread before the window showed).
/// </summary>
/// <remarks>The same options as the reflection reading before it: indented, NaN and infinity kept, enums as their names.</remarks>
[JsonSourceGenerationOptions(WriteIndented = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals, UseStringEnumConverter = true)]
[JsonSerializable(typeof(RigsightSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext;

public static class SettingsStore
{
    // A NaN or infinity in a setting is written and read back, not thrown on (copying the settings goes through JSON).
    public static JsonSerializerOptions JsonOptions => SettingsJson.Default.Options;

    public static RigsightSettings Load() => Load(RigsightPaths.SettingsFile);

    /// <summary>
    /// The language in the settings file, read on its own: what the app needs before anything else as it opens, while
    /// <see cref="Load()"/> reads the rest on another thread. English when the file has none (as <see cref="Load()"/> would
    /// give); null when there's no file or it can't be read, and then <see cref="Load()"/> decides.
    /// </summary>
    public static string? LanguageIn(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (!doc.RootElement.TryGetProperty(nameof(RigsightSettings.Language), out var language)) return LanguagePack.English;
            return language.ValueKind == JsonValueKind.String ? language.GetString() : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Reads the settings file at <paramref name="path"/>: <see cref="RigsightPaths.SettingsFile"/>, or a test's.</summary>
    /// <remarks>
    /// A file that's there but can't be read (cut short by a power loss, a hand edit gone wrong) must not turn into
    /// defaults: the next save would write those over everything the user had set up. The copy from the save before is
    /// used instead, and the unreadable file is kept beside it (".bad"). Only with neither does it start from defaults.
    /// </remarks>
    public static RigsightSettings Load(string path)
    {
        // A new install: the welcome, once, which asks which pages the sidebar shows, and a tip the first time each page
        // opens (an unreadable file isn't one: see below).
        if (!File.Exists(path)) { var fresh = Normalize(new RigsightSettings()); fresh.Sidebar.AskPages = true; fresh.PageIntros = true; return fresh; }
        if (Read(path) is { } settings) return settings;
        try { File.Copy(path, path + BadSuffix, overwrite: true); }
        catch (Exception ex) { Log.Error("settings", ex); }
        if (File.Exists(path + BackupSuffix) && Read(path + BackupSuffix) is { } previous)
        {
            Log.Write("settings", "The settings file couldn't be read: using the copy from the save before (the unreadable one is kept as settings.json.bad)");
            return previous;
        }
        Log.Write("settings", "The settings file couldn't be read and there's no earlier copy: starting from defaults (the unreadable one is kept as settings.json.bad)");
        return Normalize(new RigsightSettings());
    }

    internal const string BackupSuffix = SafeFile.BackupSuffix;
    internal const string BadSuffix = ".bad";

    /// <summary>The settings in <paramref name="path"/>, or null when it can't be read. A file in use for a moment (being saved, scanned) is tried again.</summary>
    private static RigsightSettings? Read(string path)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return Normalize(Deserialize(File.ReadAllText(path)));
            }
            catch (IOException) when (attempt < 5)
            {
                Thread.Sleep(60);
            }
            catch (Exception ex)
            {
                Log.Error("settings", ex);
                return null;
            }
        }
    }

    public static void Save(RigsightSettings settings) => Save(settings, RigsightPaths.SettingsFile);

    /// <summary>Written whole to a file beside it, then swapped in; the file it replaces stays as the ".bak" copy (see <see cref="Load(string)"/>).</summary>
    public static void Save(RigsightSettings settings, string path)
    {
        try
        {
            SafeFile.WriteText(path, Serialize(settings));
        }
        catch (Exception ex)
        {
            Log.Error("settings", ex);
        }
    }

    public static string Serialize(RigsightSettings s) => JsonSerializer.Serialize(s, SettingsJson.Default.RigsightSettings);

    /// <summary>Colours made with the picker: readable codes, each once, the newest kept when there are too many.</summary>
    private static List<string> CustomColors(List<string>? list)
    {
        var codes = (list ?? []).Select(TrayColors.Parse).OfType<(byte R, byte G, byte B)>().Select(c => TrayColors.Hex(c.R, c.G, c.B)).Distinct().ToList();
        return [.. codes.Skip(Math.Max(0, codes.Count - RigsightSettings.MaxTrayCustomColors))];
    }

    public static RigsightSettings Deserialize(string json) =>
        Normalize(JsonSerializer.Deserialize(json, SettingsJson.Default.RigsightSettings) ?? new RigsightSettings());

    private const int CurrentVersion = 14;

    /// <summary>
    /// Settings RigSight once had and took away. Fields this version doesn't know are kept (a newer RigSight's, see each
    /// section's Unknown), but these go as they always did: nothing will read them again.
    /// </summary>
    internal static readonly HashSet<string> Retired = new(StringComparer.Ordinal)
    {
        "Changes", "FullScreen", "Games", "Half", "Heat", "Internet", "KeepDetailedDays", "LeftOut", "Locked", "Metric",
        "MinSessionMinutes", "Month", "Problems", "Quarter", "SessionGapMinutes", "ShareAccent", "ShareTheme", "ShowAsk",
        "Sits", "Time", "Tray", "TrayCombined", "UseRivaTuner", "WidgetFade", "Year",
    };

    private static void ForgetRetired(Dictionary<string, JsonElement>? unknown)
    {
        if (unknown is null) return;
        foreach (var name in unknown.Keys.Where(Retired.Contains).ToList()) unknown.Remove(name);
    }

    private static void ForgetRetired(RigsightSettings s)
    {
        ForgetRetired(s.Unknown);
        ForgetRetired(s.HistoryFile?.Unknown);
        ForgetRetired(s.Tracking?.Unknown);
        ForgetRetired(s.Alerts?.Unknown);
        ForgetRetired(s.Ai?.Unknown);
        ForgetRetired(s.Overlay?.Unknown);
        ForgetRetired(s.Rewind?.Unknown);
        ForgetRetired(s.Sidebar?.Unknown);
        ForgetRetired(s.Support?.Unknown);
        ForgetRetired(s.Ai?.OllamaPreferences?.Unknown);
        ForgetRetired(s.Ai?.OwnKeyPreferences?.Unknown);
        foreach (var w in s.Widgets ?? []) ForgetRetired(w?.Unknown);
        foreach (var p in s.CustomPages ?? []) ForgetRetired(p?.Unknown);
    }

    /// <summary>Repairs settings from older versions or hand edits (missing widgets, out-of-range numbers…).</summary>
    private static RigsightSettings Normalize(RigsightSettings s)
    {
        ForgetRetired(s);
        // v13 (the widget boxes): a built-in widget can be removed, so one missing is only put back in a file from before.
        bool builtInsFixed = s.SettingsVersion < 13;
        // A hand edit can leave null where a section or list belongs: that part starts from its defaults, the rest is kept.
        s.Widgets = s.Widgets is null ? WidgetConfig.Defaults() : [.. s.Widgets.Where(w => w is not null)];
        s.Tracking ??= new TrackingSettings();
        s.Tracking.ExcludedApps ??= [];
        s.Tracking.PingApps = [.. (s.Tracking.PingApps ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase)];
        s.Alerts ??= new AlertSettings();
        s.Ai ??= new AiSettings();
        s.HistoryFile ??= new HistoryFileState();
        s.CustomPages = [.. (s.CustomPages ?? []).Where(p => p is not null)];
        s.SensorLabels ??= [];
        s.HiddenSensors ??= [];
        s.CollapsedHardware ??= [];
        s.HardwareOrder ??= [];
        // A list from before 1.5.0 is just exes, one per colour in order: each becomes "slot:exe".
        var netColors = (s.NetColorApps ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        if (netColors.Count > 0 && netColors.All(x => RigsightSettings.ParseNetColor(x) is null)) netColors = [.. netColors.Take(4).Select((exe, i) => $"{i}:{exe}")];
        s.NetColorApps = [.. netColors.Where(x => RigsightSettings.ParseNetColor(x) is not null)
            .DistinctBy(x => RigsightSettings.ParseNetColor(x)!.Value.Exe, StringComparer.OrdinalIgnoreCase).Take(RigsightSettings.MaxNetColorApps)];
        s.StartPage ??= "home";

        if (s.SettingsVersion < 2)
        {
            // v2: the slim bar is the default widget.
            s.Widgets = WidgetConfig.Defaults();
        }
        if (s.SettingsVersion < 3)
        {
            // v3: the overlay replaced "only show this widget over fullscreen apps".
            foreach (var w in s.Widgets.Where(w => w.Visibility == WidgetVisibility.OnlyInFullscreen))
            {
                w.Visibility = WidgetVisibility.Always;
                w.Enabled = false;
            }
        }
        if (s.SettingsVersion < 4 && s.Overlay is { } overlay)
        {
            // v4: the overlay can show frame rate; turn it on once for existing setups.
            overlay.Metrics ??= [];
            if (!overlay.Metrics.Contains(OverlayMetric.Fps)) overlay.Metrics.Add(OverlayMetric.Fps);
            if (!overlay.Metrics.Contains(OverlayMetric.OnePercentLow)) overlay.Metrics.Add(OverlayMetric.OnePercentLow);
        }
        if (s.SettingsVersion < 5)
        {
            // v5: one retention for all history. "Forever" used to be stored as ten years; it now means never delete.
            if (s.Tracking.KeepHistoryDays >= 3650) s.Tracking.KeepHistoryDays = 0;
        }
        // v6: separate background and content opacity. The old single value faded both, so both start there
        // (the widgets and overlay look exactly as before).
        foreach (var w in s.Widgets)
            if (w.Opacity is double old) (w.BackgroundOpacity, w.ContentOpacity, w.Opacity) = (old, old, null);
        if (s.Overlay?.Opacity is double oldOverlay)
            (s.Overlay.BackgroundOpacity, s.Overlay.ContentOpacity, s.Overlay.Opacity) = (oldOverlay, oldOverlay, null);
        // v7: stepping aside for RGB and fan apps. Settings from an earlier version belong to a PC where Rigsight already
        // works, so the first-start check is considered done and the switch stays off. (A new install has no file:
        // SettingsVersion 0, and its agent does the check before the first hardware scan.)
        if (s.SettingsVersion is > 0 and < 7) s.HardwareAppsChecked = true;
        // v8: "What's new" after an update. Settings from an earlier version mean an update from 0.6.3 or before: it
        // shows what came after that (a new install has no file, and sees nothing).
        if (s.SettingsVersion is > 0 and < 8) s.WhatsNewSeen ??= "0.6.3";
        // v9: grayscale taskbar readings. A new install starts in grayscale; an earlier setup keeps its colours.
        if (s.SettingsVersion is > 0 and < 9) s.TrayGrayscale = false;
        // v10: crash alerts are on by default, and turned on once for setups from before: there it was off unless
        // someone had found the switch, and a crash with no word from Rigsight read as one it had missed.
        if (s.SettingsVersion is > 0 and < 10) s.Alerts.CrashNotifications = true;
        // The "record" switch became pausing until resumed (one way to stop tracking, and one way to start it again).
        if (s.Tracking.Enabled == false) s.Tracking.PausedUntil = -1;
        s.Tracking.Enabled = null;
        // v11: What's new opens by itself by default again. 0.36.0 gave everyone the title-bar button as the default, so the
        // button in a file from before becomes the card once; one picked after this stays.
        if (s.SettingsVersion is > 0 and < 11 && s.WhatsNewAfter == WhatsNewAfter.Button) s.WhatsNewAfter = WhatsNewAfter.Open;
        // The old switch, where a file has it, says whether What's new was on.
        if (s.ShowWhatsNew is { } shown) { s.WhatsNewAfter = shown ? WhatsNewAfter.Open : WhatsNewAfter.Off; s.ShowWhatsNew = null; }
        // Ctrl+K opens the ask box from anywhere by default (2026-10-27), given once to setups that had no shortcut;
        // one someone set up stays, and one cleared after this stays cleared (Clear marks it given). Settings that
        // already have a shortcut are left as they are, so the defaults need no repair.
        if (!s.Ai.ShortcutGiven && string.IsNullOrWhiteSpace(s.Ai.Shortcut))
        {
            s.Ai.Shortcut = "Ctrl+K";
            s.Ai.ShortcutGiven = true;
        }
        // v12 (1.3): a graph is drawn beside the number unless its reading asks for it behind; before, every graph was
        // behind. Applied below, once the looks are read (the user: "make sure we dont change the users already setup readings").
        bool graphsWereBehind = s.SettingsVersion is > 0 and < 12;
        // v14 (1.24): the taskbar's words are its own. A short name given on All sensors was the taskbar's word too: each
        // reading in the taskbar that shows one now keeps it as its label. Applied below, once the readings are read.
        bool namesWereWords = s.SettingsVersion < 14;
        // Never lowered: a file from a newer RigSight read by an older one keeps its number, so its one-time steps don't
        // run a second time once the newer one is back (v13 would put back built-in widgets someone had removed).
        s.SettingsVersion = Math.Max(s.SettingsVersion, CurrentVersion);

        if (!ThemeCatalog.IsKnown(s.Theme)) s.Theme = ThemeCatalog.DefaultDark;
        // Same as Windows' two picks: a dark (or colorful) one and a light one. Settings from before them (or edited by
        // hand) start from the theme in use, so the picked card stays the picked card.
        if (!ThemeCatalog.IsDarkKind(s.DarkTheme)) s.DarkTheme = ThemeCatalog.IsDarkKind(s.Theme) ? s.Theme : ThemeCatalog.DefaultDark;
        if (!ThemeCatalog.IsLight(s.LightTheme)) s.LightTheme = ThemeCatalog.IsLight(s.Theme) ? s.Theme : ThemeCatalog.DefaultLight;
        if (ThemeCatalog.IsDarkKind(s.Theme) && s.DarkTheme == ThemeCatalog.DefaultDark) s.DarkTheme = s.Theme;
        if (ThemeCatalog.IsLight(s.Theme) && s.LightTheme == ThemeCatalog.DefaultLight) s.LightTheme = s.Theme;
        if (string.IsNullOrWhiteSpace(s.Accent)) s.Accent = "mono";
        s.Sidebar ??= new();
        s.Sidebar.Order ??= [];
        s.Sidebar.Hidden ??= [];
        s.Sidebar.Collapsed ??= [];
        s.Sidebar.Hidden.Remove("home");
        // Names stay as typed (a space at the end may be half a name still being typed): only empty ones go.
        s.Sidebar.Groups = Filled(s.Sidebar.Groups);
        s.Sidebar.Names = Filled(s.Sidebar.Names);
        s.Sidebar.HeadingNames = Filled(s.Sidebar.HeadingNames);
        s.Sidebar.Tabs = Filled(s.Sidebar.Tabs);
        s.Sidebar.HiddenHeadings ??= [];
        s.Sidebar.Chosen ??= [];
        s.Sidebar.CardsLater ??= [];

        // The built-in widgets, each at most once, in order, then the user's own (each with its own identifier, name and
        // layout or tiles). Before v13 every built-in one was always there; since, Remove takes one away for good.
        var widgets = (s.Widgets ?? []).Where(w => w is not null && Enum.IsDefined(w.Style)).ToList();
        if (builtInsFixed)
            foreach (var style in WidgetCatalog.BuiltIn)
                if (widgets.All(w => w.Style != style))
                    widgets.Add(new WidgetConfig { Style = style, Grayscale = true });
        var builtIn = widgets.Where(w => w.Style != WidgetStyle.Custom).GroupBy(w => w.Style).Select(g => g.First()).OrderBy(w => w.Style);
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var custom = new List<WidgetConfig>();
        foreach (var w in widgets.Where(w => w.Style == WidgetStyle.Custom).Take(WidgetCatalog.MaxCustom))
        {
            if (string.IsNullOrWhiteSpace(w.Id) || !w.Id.StartsWith("custom-", StringComparison.Ordinal) || !ids.Add(w.Id))
                ids.Add(w.Id = WidgetCatalog.NewId());
            string name = (w.Name ?? "").Trim();
            w.Name = name.Length == 0 ? WidgetCatalog.Title(WidgetStyle.Custom) : name.Length > WidgetCatalog.MaxNameLength ? name[..WidgetCatalog.MaxNameLength] : name;
            if (w.Tiles is null && (w.Layout is not { } layout || !WidgetCatalog.CustomLayouts.Contains(layout))) w.Layout = WidgetLayout.Bar;
            custom.Add(w);
        }
        s.Widgets = [.. builtIn, .. custom];

        foreach (var w in s.Widgets)
        {
            // A built-in widget turned into tiles keeps its identifier and may have a name of its own.
            if (w.Style != WidgetStyle.Custom)
            {
                string? own = (w.Name ?? "").Trim();
                (w.Id, w.Name, w.Layout) = (w.Style.ToString(), w.Tiles is null || own.Length == 0 ? null : own.Length > WidgetCatalog.MaxNameLength ? own[..WidgetCatalog.MaxNameLength] : own, null);
            }
            WidgetCatalog.Clean(w);
            WidgetTiles.Clean(w);
            if (!Enum.IsDefined(w.Theme)) w.Theme = WidgetTheme.Dark;
            if (!Enum.IsDefined(w.Corners)) w.Corners = WidgetCorners.Round;
            if (!Enum.IsDefined(w.Gap)) w.Gap = WidgetGap.None;
            if (w.Accent is { } accent && !System.Text.RegularExpressions.Regex.IsMatch(accent, "^#[0-9A-Fa-f]{6}$")) w.Accent = null;
            w.BackgroundColor = TrayColors.Parse(w.BackgroundColor) is { } bg ? TrayColors.Hex(bg.R, bg.G, bg.B) : null;
            if (string.IsNullOrWhiteSpace(w.Font)) w.Font = null;
            if (w.Theme == WidgetTheme.Black) w.Theme = WidgetTheme.Dark;
            w.BackgroundOpacity = Math.Clamp(w.BackgroundOpacity, 0, 1.0);
            w.ContentOpacity = Math.Clamp(w.ContentOpacity, 0.2, 1.0);
            w.Scale = Math.Clamp(w.Scale, 0.6, 2.5);
        }

        if (s.WidgetsHotkey is { } shownKey && !Hotkey.TryParse(shownKey, out _)) s.WidgetsHotkey = null;
        // Close-ups' shortcuts (issue #20): one that doesn't read as a shortcut is off (empty), never put back to the default.
        var cu = s.CloseUps ??= new CloseUpSettings();
        if (cu.Shortcut is { Length: > 0 } cs && !Hotkey.TryParse(cs, out _)) cu.Shortcut = "";
        if (cu.MarkShortcut is { Length: > 0 } ms && !Hotkey.TryParse(ms, out _)) cu.MarkShortcut = "";
        if (s.WidgetsFrontHotkey is { } frontKey && !Hotkey.TryParse(frontKey, out _)) s.WidgetsFrontHotkey = null;

        var o = s.Overlay ??= new OverlaySettings { Grayscale = true };
        o.BackgroundOpacity = Math.Clamp(o.BackgroundOpacity, 0, 1.0);
        o.ContentOpacity = Math.Clamp(o.ContentOpacity, 0.2, 1.0);
        o.Scale = Math.Clamp(o.Scale, 0.6, 2.5);
        // Before 0.8 the overlay went in one of four corners: no anchor means that corner's (see OverlayPlacement.AnchorOf).
        if (o.Anchor is int anchor) o.Anchor = Math.Clamp(anchor, 0, 8);
        o.OffsetX = double.IsFinite(o.OffsetX) ? Math.Clamp(o.OffsetX, -1, 1) : 0;
        o.OffsetY = double.IsFinite(o.OffsetY) ? Math.Clamp(o.OffsetY, -1, 1) : 0;
        if (!Hotkey.TryParse(o.Hotkey, out _)) o.Hotkey = OverlaySettings.DefaultHotkey;
        // Written as null or empty (by hand): the font it always had. Any other name is kept (a newer RigSight may offer more).
        if (string.IsNullOrWhiteSpace(o.Font)) o.Font = OverlaySettings.DefaultFont;
        o.Metrics = [.. (o.Metrics ?? []).Where(m => Enum.IsDefined(m)).Distinct().Order()];
        o.Sensors = [.. (o.Sensors ?? []).Where(x => !string.IsNullOrWhiteSpace(x?.Id)).DistinctBy(x => x.Id).Take(OverlaySettings.MaxSensors)];
        foreach (var x in o.Sensors)
        {
            x.Label = string.IsNullOrWhiteSpace(x.Label) ? null : x.Label.Trim();
            if (x.Label is { Length: > OverlaySettings.MaxLabelLength }) x.Label = x.Label[..OverlaySettings.MaxLabelLength];
        }

        s.TraySensors = [.. (s.TraySensors ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct()];
        // A reading's own colours: only codes RigSight can read (and "heat" for a number); nothing picked, no entry.
        var colors = new Dictionary<string, TrayColor>();
        foreach (var (id, c) in s.TrayColors ?? [])
        {
            if (string.IsNullOrWhiteSpace(id) || c is null) continue;
            string? number = c.Number == TrayColors.Heat ? TrayColors.Heat : TrayColors.Parse(c.Number) is { } n ? TrayColors.Hex(n.R, n.G, n.B) : null;
            string? name = TrayColors.Parse(c.Name) is { } m ? TrayColors.Hex(m.R, m.G, m.B) : null;
            string? tile = TrayColors.Parse(c.Tile) is { } p ? TrayColors.Hex(p.R, p.G, p.B) : null;
            if (number is not null || name is not null || tile is not null) colors[id] = new TrayColor { Number = number, Name = name, Tile = tile };
        }
        s.TrayColors = colors;
        s.TrayNumberColors = CustomColors(s.TrayNumberColors);
        s.TrayNameColors = CustomColors(s.TrayNameColors);
        s.TrayTileColors = CustomColors(s.TrayTileColors);
        s.WidgetBackgroundColors = CustomColors(s.WidgetBackgroundColors);
        // 1.2: a graph behind a reading became one of its looks. Each reading that had one keeps it, as a filled graph
        // (what it drew). Only known looks are kept, and Number is the same as none.
        s.TrayLooks = new Dictionary<string, TrayLook>((s.TrayLooks ?? []).Where(kv => !string.IsNullOrWhiteSpace(kv.Key)
            && Enum.IsDefined(kv.Value) && kv.Value != TrayLook.Number));
        foreach (var id in s.TrayGraphs ?? []) if (!string.IsNullOrWhiteSpace(id)) s.TrayLooks.TryAdd(id, TrayLook.Area);
        s.TrayGraphs = [];
        // v12: each reading that had a graph before 1.3 keeps it behind its name, where 1.2 drew it.
        s.TrayGraphsBehind ??= [];
        if (graphsWereBehind)
            foreach (var (id, look) in s.TrayLooks)
                if (look is TrayLook.Area or TrayLook.Line or TrayLook.Bars && !s.TrayGraphsBehind.Contains(id)) s.TrayGraphsBehind.Add(id);
        if (!Enum.IsDefined(s.TrayWidth)) s.TrayWidth = TrayWidth.Standard;
        if (!Enum.IsDefined(s.TrayGap)) s.TrayGap = TrayGap.Normal;
        if (!Enum.IsDefined(s.TrayStyle)) s.TrayStyle = TrayStyle.Strip;
        s.TrayAlone = [.. (s.TrayAlone ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct()];
        // 1.3: a style, a size and a look drawn from another reading, each reading's own. Only known ones are kept; the
        // style everyone has and Auto are the same as none, and a look can't come from the reading itself.
        s.TrayStyles = new Dictionary<string, TrayStyle>((s.TrayStyles ?? []).Where(kv => !string.IsNullOrWhiteSpace(kv.Key)
            && Enum.IsDefined(kv.Value) && kv.Value != s.TrayStyle));
        s.TraySizes = new Dictionary<string, TraySize>((s.TraySizes ?? []).Where(kv => !string.IsNullOrWhiteSpace(kv.Key)
            && Enum.IsDefined(kv.Value) && kv.Value != TraySize.Auto));
        s.TrayLookFrom = new Dictionary<string, string>((s.TrayLookFrom ?? []).Where(kv => !string.IsNullOrWhiteSpace(kv.Key)
            && !string.IsNullOrWhiteSpace(kv.Value) && kv.Key != kv.Value));
        // 1.3: spots shared, and each reading's own colours, background and one-letter names (null pairs: as before 1.3).
        if (s.TrayPairs is not null) s.TrayPairs = [.. s.TrayPairs.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct()];
        s.TrayGrayOf = new Dictionary<string, bool>((s.TrayGrayOf ?? []).Where(kv => !string.IsNullOrWhiteSpace(kv.Key)));
        s.TrayTilesOf = new Dictionary<string, bool>((s.TrayTilesOf ?? []).Where(kv => !string.IsNullOrWhiteSpace(kv.Key)));
        s.TrayLetters = [.. (s.TrayLetters ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct()];
        // 1.24: each reading's own label, for the readings in the taskbar only (removed from it, its label goes with it). As
        // typed while it's being typed (a space at the end may be half a label): only an empty one is put right.
        s.TrayWords = new Dictionary<string, string>((s.TrayWords ?? []).Where(kv => s.TraySensors.Contains(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value)));
        s.TrayWordsBefore = [.. (s.TrayWordsBefore ?? []).Where(id => id is not null && s.TrayWords.ContainsKey(id)).Distinct()];
        if (namesWereWords)
            foreach (var id in s.TraySensors)
                if (s.SensorLabels.GetValueOrDefault(id)?.Trim() is { Length: > 0 and <= TrayParts.ShortName } name && s.TrayWords.TryAdd(id, name))
                    s.TrayWordsBefore.Add(id);
        s.TrayGraphsBehind = [.. (s.TrayGraphsBehind ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct()];
        s.MutedCrashApps = [.. (s.MutedCrashApps ?? []).Where(e => !string.IsNullOrWhiteSpace(e)).Distinct(StringComparer.OrdinalIgnoreCase)];

        var t = s.Tracking;
        t.SensorIntervalMs = Math.Clamp(t.SensorIntervalMs, 500, 30_000);
        t.ProcessIntervalSeconds = Math.Clamp(t.ProcessIntervalSeconds, 2, 60);
        t.IdleMinutes = Math.Clamp(t.IdleMinutes, 1, 120);
        // Snap to the choices Settings offers: 3 months, 1 year, 2 years, forever (0).
        t.KeepHistoryDays = t.KeepHistoryDays switch
        {
            <= 0 => 0,
            <= 180 => 90,
            <= 547 => 365,
            <= 1500 => 730,
            _ => 0,
        };
        s.LiveRefreshMs = Math.Clamp(s.LiveRefreshMs, 250, 10_000);
        // The temperature chart offers 5 minutes, 1 hour, 6 hours, 24 hours, a day (0: today since midnight, or an
        // earlier one), a week, a month and a year (604800, 2592000 and 31536000 stand for those: one on the calendar).
        if (s.ChartWindowSeconds is not (0 or 300 or 3600 or 21600 or 86400 or 604800 or 2592000 or 31536000))
            s.ChartWindowSeconds = s.ChartWindowSeconds <= 300 ? 300 : 3600;

        foreach (var page in s.CustomPages)
        {
            if (string.IsNullOrWhiteSpace(page.Id)) page.Id = CustomPageConfig.NewId();
            if (string.IsNullOrWhiteSpace(page.Name)) page.Name = "Dashboard";
            page.Tiles = [.. (page.Tiles ?? []).Where(tile => !string.IsNullOrEmpty(tile?.Kind)).DistinctBy(tile => tile.Id)];
            if (page.Grid < CustomPageConfig.CurrentGrid)
            {
                // 4 columns → 12, and each row → two half-height rows: same look, finer resizing.
                foreach (var tile in page.Tiles)
                {
                    tile.X *= 3;
                    tile.W *= 3;
                    tile.Y *= 2;
                    tile.H *= 2;
                }
                page.Grid = CustomPageConfig.CurrentGrid;
            }
            foreach (var tile in page.Tiles)
            {
                tile.W = Math.Clamp(tile.W, 1, TileConfig.Columns);
                tile.H = Math.Clamp(tile.H, 1, TileConfig.MaxHeight);
                tile.X = Math.Clamp(tile.X, 0, TileConfig.Columns - tile.W);
                tile.Y = Math.Max(0, tile.Y);
            }
        }
        s.CustomPages = [.. s.CustomPages.DistinctBy(p => p.Id)];
        // A dashboard that is gone leaves nothing behind in the sidebar's layout (its place, its group, being hidden).
        var dashboards = s.CustomPages.Select(p => "custom:" + p.Id).ToHashSet();
        bool Gone(string key) => key.StartsWith("custom:", StringComparison.Ordinal) && !dashboards.Contains(key);
        s.Sidebar.Order.RemoveAll(Gone);
        s.Sidebar.Hidden.RemoveAll(Gone);
        foreach (var key in s.Sidebar.Groups.Keys.Where(Gone).ToList()) s.Sidebar.Groups.Remove(key);

        // JSON loses the case-insensitive comparers.
        s.AppNames = CaseInsensitive(s.AppNames);
        s.AppCategories = CaseInsensitive(s.AppCategories);
        return s;
    }

    /// <summary>A copy that finds keys in any case. Of keys differing only in case (from a copy that lost its comparer), the last wins.</summary>
    private static Dictionary<string, T> CaseInsensitive<T>(Dictionary<string, T>? source)
    {
        var result = new Dictionary<string, T>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, value) in source ?? []) result[key] = value;
        return result;
    }

    /// <summary>A copy without the entries that say nothing (a hand edit can leave null or an empty text).</summary>
    private static Dictionary<string, string> Filled(Dictionary<string, string>? source) =>
        (source ?? []).Where(kv => !string.IsNullOrWhiteSpace(kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value);
}
