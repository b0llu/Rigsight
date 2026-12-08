using System.Text;
using Rigsight.Core;

namespace Rigsight.Agent.Widgets;

/// <summary>
/// RivaTuner's own settings, read from its profile files (issue #21): whether it draws its own frame rate ("Show own
/// statistics", [OSD] EnableStat), and the profiles as they are for <see cref="RtssControl"/>, which changes a few of them
/// while the overlay is on. Its Global profile holds every setting; a game's own profile (Profiles\&lt;exe&gt;.cfg) holds only
/// what differs for that game. With no Global profile written yet, RivaTuner runs on ProfileTemplates\Global's defaults.
/// Plain file reads and edits: nothing of RivaTuner's is loaded or run here.
/// </summary>
internal static class RtssProfiles
{
    private const string Section = "OSD", Key = "EnableStat";

    /// <summary>
    /// RivaTuner shows its own frame rate: in <paramref name="exe"/> (its profile's value when it has one, else Global's), or
    /// with no game named, by default or in any game whose own profile turns it on. Null when a file that matters couldn't
    /// be read (RivaTuner writing it, no rights): the caller keeps what it knew.
    /// </summary>
    public static bool? OwnStatsOn(string rtssDir, string? exe = null)
    {
        try
        {
            bool global = GlobalOwnStats(rtssDir);
            if (exe is not null)
                return ReadSetting(Path.Combine(rtssDir, "Profiles", Path.GetFileName(exe) + ".cfg")) is int own ? own != 0 : global;
            if (global) return true;
            string profiles = Path.Combine(rtssDir, "Profiles");
            if (!Directory.Exists(profiles)) return false;
            foreach (var file in Directory.EnumerateFiles(profiles, "*.cfg"))
                if (ReadSetting(file) is int v && v != 0) return true;
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("overlay", $"RivaTuner's profiles couldn't be read ({ex.Message})");
            return null;
        }
    }

    /// <summary>Global's own value, else the template's default (0: off).</summary>
    private static bool GlobalOwnStats(string rtssDir) =>
        (ReadSetting(Path.Combine(rtssDir, "Profiles", "Global")) ?? ReadSetting(Path.Combine(rtssDir, "ProfileTemplates", "Global")) ?? 0) != 0;

    /// <summary>
    /// [OSD] EnableStat in a profile file; null when the file or the setting isn't there. A file that's there but can't be
    /// read throws (IOException, UnauthorizedAccessException), so a locked Global is never taken for a missing one.
    /// </summary>
    internal static int? ReadSetting(string path)
    {
        if (!File.Exists(path)) return null;
        return Find(ReadText(path), Section, Key);
    }

    /// <summary>
    /// A whole-number setting in INI text as RivaTuner writes it ("[OSD]", "EnableStat\t\t\t\t= 1"; a number may end in h
    /// for hex); null when the section or key isn't there or isn't a number.
    /// </summary>
    internal static int? Find(string text, string section, string key) => Parse(Raw(text, section, key));

    /// <summary>
    /// A setting's value as Windows' own INI reading finds it, which RivaTuner uses: in the FIRST section of that name only (a
    /// second [OSD] further down is never read), the first line of that key there; the value is its first word, so a
    /// "; note" after it isn't part of it. Null when it isn't there.
    /// </summary>
    internal static string? Raw(string text, string section, string key)
    {
        var lines = text.Split('\n');
        var (_, at) = Locate(lines, section, key);
        if (at < 0) return null;
        var (from, to) = Token(lines[at]);
        return lines[at][from..to];
    }

    /// <summary>Where the value's first word is in a "key = value ; note" line (it may be empty).</summary>
    private static (int From, int To) Token(string line)
    {
        int from = line.IndexOf('=') + 1;
        while (from < line.Length && line[from] is ' ' or '\t') from++;
        int to = from;
        while (to < line.Length && line[to] is not (' ' or '\t' or '\r' or ';')) to++;
        return (from, to);
    }

    /// <summary>A value as RivaTuner reads it: decimal, or hex ending in h ("0Ah" is 10); null when it isn't a number.</summary>
    internal static int? Parse(string? raw)
    {
        if (raw is null) return null;
        var value = raw.Trim();
        if (value.EndsWith('h') || value.EndsWith('H'))
            return int.TryParse(value[..^1], System.Globalization.NumberStyles.HexNumber, null, out int hex) ? hex : null;
        return int.TryParse(value, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n) ? n : null;
    }

    /// <summary>Two values RivaTuner reads alike ("1" and "01h"; both missing); text that isn't a number only as the same text.</summary>
    internal static bool Same(string? a, string? b)
    {
        if (a is null || b is null) return a is null && b is null;
        if (Parse(a) is int x && Parse(b) is int y) return x == y;
        return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The INI text with one setting changed and nothing else: only the value's word on the line <see cref="Raw"/> reads
    /// changes, so its name, spacing ("EnableStat\t\t\t\t= 0") and any "; note" after it stay; a missing one is added at the
    /// end of its (first) section, or in a new section at the end of the file; a null value takes the line out. The text's
    /// own line ends are kept.
    /// </summary>
    internal static string Set(string text, string section, string key, string? value)
    {
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        // A text ending in a line end splits into a last empty piece: kept, so the end stays as it was.
        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
        var (header, at) = Locate(lines, section, key);
        if (at >= 0)
        {
            if (value is null) lines.RemoveAt(at);
            else
            {
                var (from, to) = Token(lines[at]);
                lines[at] = lines[at][..from] + value + lines[at][to..];
            }
        }
        else if (value is not null)
        {
            if (header >= 0)
            {
                // After the section's last setting, before the blank lines that lead to the next one.
                int end = header + 1;
                while (end < lines.Count && !lines[end].TrimStart().StartsWith('[')) end++;
                while (end > header + 1 && lines[end - 1].Trim().Length == 0) end--;
                lines.Insert(end, $"{key}={value}");
            }
            else
            {
                int end = lines.Count;
                while (end > 0 && lines[end - 1].Trim().Length == 0) end--;
                var added = new List<string>();
                if (end > 0) added.Add("");
                added.Add($"[{section}]");
                added.Add($"{key}={value}");
                lines.InsertRange(end, added); // before any blank lines at the end, so the file ends as it did
            }
        }
        return string.Join(newline, lines);
    }

    /// <summary>
    /// Where a setting is in the lines: the first header of its section (-1 when there's none) and the setting's line in that
    /// section (-1 when it isn't there). Later sections of the same name are ignored, as Windows' INI reading ignores them.
    /// </summary>
    private static (int Header, int Line) Locate(IList<string> lines, string section, string key)
    {
        int header = -1;
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i].Trim();
            if (line.Length == 0 || line[0] is ';' or '#') continue;
            if (line[0] == '[')
            {
                if (header >= 0) break; // the first one is over
                int end = line.IndexOf(']');
                if (end > 0 && string.Equals(line[1..end].Trim(), section, StringComparison.OrdinalIgnoreCase)) header = i;
                continue;
            }
            if (header < 0) continue;
            int eq = line.IndexOf('=');
            if (eq > 0 && string.Equals(line[..eq].Trim(), key, StringComparison.OrdinalIgnoreCase)) return (header, i);
        }
        return (header, -1);
    }

    /// <summary>
    /// RivaTuner's files read as bytes, one character each: its files are plain ASCII, and an edit writes back every byte
    /// it didn't change exactly as it was.
    /// </summary>
    internal static readonly Encoding FileText = Encoding.Latin1;

    private const string Utf8Mark = "\u00EF\u00BB\u00BF";

    /// <summary>
    /// A profile file's text for reading and editing: a UTF-8 mark at its start is set apart (so "[OSD]" on the first line is
    /// still found, and written back as it was); a UTF-16 file (which Windows' INI reading also takes) is marked so, and is
    /// never edited.
    /// </summary>
    internal static (string Text, string Mark, bool Utf16) Decode(byte[] bytes)
    {
        if (bytes.Length >= 2 && (bytes[0], bytes[1]) is (0xFF, 0xFE) or (0xFE, 0xFF)) return ("", "", true);
        string all = FileText.GetString(bytes);
        return all.StartsWith(Utf8Mark, StringComparison.Ordinal) ? (all[Utf8Mark.Length..], Utf8Mark, false) : (all, "", false);
    }

    internal static byte[] Encode(string text, string mark) => FileText.GetBytes(mark + text);

    /// <summary>
    /// Every profile in RivaTuner's Profiles folder as it is now: Global (null when RivaTuner hasn't written one yet) and each
    /// game's own (&lt;exe&gt;.cfg), with ProfileTemplates\Global's text for the defaults. The pre-made profiles RivaTuner keeps in
    /// ProfileTemplates are its own, not the person's, and aren't listed. Throws IOException or UnauthorizedAccessException
    /// when one can't be read (RivaTuner writing it, no rights), so nothing is taken for missing that isn't.
    /// </summary>
    internal static RtssSnapshot Read(string rtssDir)
    {
        string profiles = Path.Combine(rtssDir, "Profiles");
        RtssProfile? global = ReadProfile("", Path.Combine(profiles, "Global"));
        string? template = File.Exists(Path.Combine(rtssDir, "ProfileTemplates", "Global"))
            ? ReadText(Path.Combine(rtssDir, "ProfileTemplates", "Global")) : null;
        var games = new List<RtssProfile>();
        if (Directory.Exists(profiles))
            foreach (var file in Directory.EnumerateFiles(profiles, "*.cfg").Order(StringComparer.OrdinalIgnoreCase))
                if (ReadProfile(Path.GetFileNameWithoutExtension(file), file) is { } game) games.Add(game);
        return new RtssSnapshot(rtssDir, global, template, games);
    }

    private static RtssProfile? ReadProfile(string name, string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) return null;
        var (text, _, utf16) = Decode(ReadBytes(path));
        return new RtssProfile(name, path, text, info.CreationTimeUtc.Ticks, info.LastWriteTimeUtc.Ticks) { Utf16 = utf16 };
    }

    internal static byte[] ReadBytes(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        return bytes;
    }

    internal static string ReadText(string path) => Decode(ReadBytes(path)).Text;

    /// <summary>
    /// What the Profiles folder looks like, cheaply (names, sizes and times only): the same between two looks when no
    /// profile was added, removed or written. Empty when the folder isn't there.
    /// </summary>
    internal static string Fingerprint(string rtssDir)
    {
        var dir = new DirectoryInfo(Path.Combine(rtssDir, "Profiles"));
        if (!dir.Exists) return "";
        var sb = new StringBuilder();
        foreach (var f in dir.EnumerateFiles().OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
            if (f.Name.Equals("Global", StringComparison.OrdinalIgnoreCase) || f.Name.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase))
                sb.Append(f.Name).Append('|').Append(f.Length).Append('|').Append(f.LastWriteTimeUtc.Ticks).Append('|').Append(f.CreationTimeUtc.Ticks).Append(';');
        return sb.ToString();
    }
}

/// <summary>One of RivaTuner's profiles as it was read: "" for Global, else the game's exe ("game.exe").</summary>
internal sealed record RtssProfile(string Name, string Path, string Text, long Created, long Written)
{
    /// <summary>Saved as UTF-16: read as having no settings here, and never edited.</summary>
    public bool Utf16 { get; init; }
}

/// <summary>RivaTuner's profiles at one moment (see <see cref="RtssProfiles.Read"/>).</summary>
internal sealed record RtssSnapshot(string Dir, RtssProfile? Global, string? Template, IReadOnlyList<RtssProfile> Games)
{
    /// <summary>A profile by its name ("" is Global); null when it isn't there.</summary>
    public RtssProfile? Find(string name) =>
        name.Length == 0 ? Global : Games.FirstOrDefault(g => string.Equals(g.Name, name, StringComparison.OrdinalIgnoreCase));
}
