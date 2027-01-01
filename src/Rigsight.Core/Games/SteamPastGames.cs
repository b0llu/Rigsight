using System.Buffers.Binary;
using System.Text;

namespace Rigsight.Core.Games;

/// <summary>
/// Steam games that aren't installed any more: which one a program belonged to, by the folder it was in
/// (…\steamapps\common\PBZ\…), and the pictures Steam still keeps of it on this PC. From Steam's own list of the games it
/// knows (appcache\appinfo.vdf, or since December 2026 the 256 files of appcache\appinfo); nothing is downloaded. A game it
/// no longer lists has none.
/// </summary>
public static class SteamPastGames
{
    private static readonly Lock Gate = new();
    private static Dictionary<string, (string Root, string Id)>? _byFolder;

    /// <summary>The pictures Steam keeps of the game a program was part of; none for a program of no Steam game.</summary>
    public static GameArt ArtOf(string? exePath) =>
        FolderOf(exePath) is { } folder && Load().TryGetValue(folder, out var game) ? GameLibrary.SteamArt(game.Root, game.Id) : GameArt.None;

    /// <summary>Steam's list, read once (it's a few MB: called first where the caller isn't holding the window up).</summary>
    public static IReadOnlyDictionary<string, (string Root, string Id)> Load()
    {
        lock (Gate)
        {
            if (_byFolder is not null) return _byFolder;
            var all = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
            foreach (var root in GameSources.ThisPc().SteamRoots)
                foreach (var (folder, id) in ReadList(root)) all.TryAdd(folder, (root, id));
            Log.Write("games", $"Steam's list of games names {all.Count} folders");
            return _byFolder = all;
        }
    }

    /// <summary>The games one Steam folder lists. A file that can't be read loses only its own games.</summary>
    internal static List<(string Folder, string Id)> ReadList(string root)
    {
        var list = new List<(string, string)>();
        var cache = Path.Combine(root, "appcache");
        string[] files = [];
        var failed = new List<string>();
        try
        {
            var parts = Path.Combine(cache, "appinfo");
            if (Directory.Exists(parts)) files = [.. Directory.GetFiles(parts, "appinfo_*.vdf").Order(StringComparer.OrdinalIgnoreCase)];
            if (files.Length == 0 && Path.Combine(cache, "appinfo.vdf") is var one && File.Exists(one)) files = [one];
        }
        catch (Exception ex) { failed.Add($"{cache}, {ex.GetType().Name}: {ex.Message}"); }
        if (files.Length == 0 && failed.Count == 0) Log.Write("games", $"Steam's list of games wasn't found in {cache}");
        foreach (var file in files)
            try { list.AddRange(Read(File.ReadAllBytes(file))); }
            catch (Exception ex) { failed.Add($"{file}, {ex.GetType().Name}: {ex.Message}"); }
        if (failed.Count > 0) Log.Write("games", $"Steam's list of games couldn't be read in {failed.Count} of {Math.Max(1, files.Length)} files (the first: {failed[0]})");
        return list;
    }

    /// <summary>The game's folder in a Steam library ("PBZ"), or null for a path that isn't in one.</summary>
    internal static string? FolderOf(string? exePath)
    {
        const string common = @"\steamapps\common\";
        if (exePath is null) return null;
        var path = exePath.Replace('/', '\\');
        int at = path.IndexOf(common, StringComparison.OrdinalIgnoreCase);
        if (at < 0) return null;
        at += common.Length;
        int end = path.IndexOf('\\', at);
        return end > at ? path[at..end] : null;
    }

    /// <summary>
    /// The folder and number of each app in appinfo.vdf. Its apps follow one another, each with its size, its keys spelled out
    /// (versions 27 and 28) or numbers into a table at the file's end (29); "installdir" is the only one looked for. A part
    /// of the split list (2A) is laid out in its own way.
    /// </summary>
    internal static IEnumerable<(string Folder, string Id)> Read(byte[] file)
    {
        uint magic = U32(file, 0);
        if (magic == 0x0756442A)
        {
            foreach (var game in ReadPart(file)) yield return game;
            yield break;
        }
        bool table = magic == 0x07564429;
        if (!table && magic is not (0x07564427 or 0x07564428)) throw new InvalidDataException($"a version RigSight doesn't know (0x{magic:X8})");
        byte[] key = [1, .. "installdir\0"u8];
        if (table)
        {
            long offset = BinaryPrimitives.ReadInt64LittleEndian(file.AsSpan(8));
            int index = InstallDirKey(file, (int)offset + 4, (int)U32(file, (int)offset));
            if (index < 0) yield break;
            key = [1, .. BitConverter.GetBytes(index)];
        }
        for (int at = table ? 16 : 8; at + 8 <= file.Length;)
        {
            uint id = U32(file, at), size = U32(file, at + 4);
            if (id == 0) yield break;
            int from = at + 8;
            if (size > file.Length - from) yield break;
            if (FolderIn(file, from, (int)size, key) is { Length: > 0 } folder) yield return (folder, id.ToString(System.Globalization.CultureInfo.InvariantCulture));
            at = from + (int)size;
        }
    }

    /// <summary>
    /// A part of the split list: a header of 44 bytes with how many apps it has and the sizes of what follows, an entry for
    /// each app (its number, where it starts, its size, and how much more the entry holds), the keys, then the apps.
    /// </summary>
    private static IEnumerable<(string Folder, string Id)> ReadPart(byte[] file)
    {
        const int header = 44;
        if (file.Length < header) yield break;
        uint count = U32(file, 16);
        long keys = header + (long)U32(file, 20), apps = keys + U32(file, 28);
        if (apps > file.Length) yield break;
        int index = InstallDirKey(file, (int)keys, (int)U32(file, 24));
        if (index < 0) yield break;
        byte[] key = [1, .. BitConverter.GetBytes(index)];
        long at = header;
        for (uint i = 0; i < count && at + 16 <= keys; i++)
        {
            uint id = U32(file, (int)at), size = U32(file, (int)at + 8);
            long from = apps + U32(file, (int)at + 4);
            at += 16 + (long)U32(file, (int)at + 12);
            if (from + size > file.Length) continue;
            if (FolderIn(file, (int)from, (int)size, key) is { Length: > 0 } folder) yield return (folder, id.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    /// <summary>The number "installdir" has among the keys written one after another from here; -1 when it isn't one of them.</summary>
    private static int InstallDirKey(byte[] file, int at, int count)
    {
        for (int i = 0; i < count; i++)
        {
            int end = Array.IndexOf(file, (byte)0, at);
            if (end < 0) break;
            if (file.AsSpan(at, end - at).SequenceEqual("installdir"u8)) return i;
            at = end + 1;
        }
        return -1;
    }

    private static string? FolderIn(byte[] file, int from, int size, byte[] key)
    {
        var app = file.AsSpan(from, size);
        int i = app.IndexOf(key);
        if (i < 0) return null;
        var value = app[(i + key.Length)..];
        int end = value.IndexOf((byte)0);
        return end <= 0 || end > 260 ? null : Encoding.UTF8.GetString(value[..end]);
    }

    private static uint U32(byte[] file, int at) => BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at));
}
