using System.Buffers.Binary;
using System.Text;

namespace Rigsight.Core.Games;

/// <summary>
/// Steam games that aren't installed any more: which one a program belonged to, by the folder it was in
/// (…\steamapps\common\PBZ\…), and the pictures Steam still keeps of it on this PC. From Steam's own list of the games it
/// knows (appcache\appinfo.vdf); nothing is downloaded. A game it no longer lists has none.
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
            {
                var file = Path.Combine(root, "appcache", "appinfo.vdf");
                try
                {
                    if (!File.Exists(file)) continue;
                    foreach (var (folder, id) in Read(File.ReadAllBytes(file))) all.TryAdd(folder, (root, id));
                }
                catch (Exception ex) { Log.Write("games", $"Steam's list of games {file} couldn't be read ({ex.GetType().Name}: {ex.Message})"); }
            }
            Log.Write("games", $"Steam's list of games names {all.Count} folders");
            return _byFolder = all;
        }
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
    /// (versions 27 and 28) or numbers into a table at the file's end (29); "installdir" is the only one looked for.
    /// </summary>
    internal static IEnumerable<(string Folder, string Id)> Read(byte[] file)
    {
        uint magic = U32(file, 0);
        bool table = magic == 0x07564429;
        if (!table && magic is not (0x07564427 or 0x07564428)) throw new InvalidDataException($"a version RigSight doesn't know (0x{magic:X8})");
        byte[] key = [1, .. "installdir\0"u8];
        if (table)
        {
            long offset = BinaryPrimitives.ReadInt64LittleEndian(file.AsSpan(8));
            int count = (int)U32(file, (int)offset), at = (int)offset + 4, index = -1;
            for (int i = 0; i < count && index < 0; i++)
            {
                int end = Array.IndexOf(file, (byte)0, at);
                if (end < 0) break;
                if (file.AsSpan(at, end - at).SequenceEqual("installdir"u8)) index = i;
                at = end + 1;
            }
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
