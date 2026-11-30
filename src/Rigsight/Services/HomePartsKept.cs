using System.IO;
using System.Text.Json;
using Rigsight.Core;

namespace Rigsight.Services;

/// <summary>Home's parts as they were last time (their names, how much memory, the room its figure takes), so the bar has its size before the agent has sent anything.</summary>
public sealed record HomePartsKept(string Cpu, string Gpu, string Ram, string RamRoom)
{
    private static readonly HomePartsKept None = new("", "", "", "");
    private static string Kept => Path.Combine(RigsightPaths.DataDir, "home-parts.json");

    public static HomePartsKept Read()
    {
        try { return File.Exists(Kept) && JsonSerializer.Deserialize<HomePartsKept>(File.ReadAllText(Kept)) is { Cpu: not null, Gpu: not null, Ram: not null, RamRoom: not null } kept ? kept : None; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return None; }
    }

    public void Save()
    {
        try { File.WriteAllText(Kept, JsonSerializer.Serialize(this)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Write("home", $"The parts weren't kept for next time: {ex.Message}"); }
    }
}
