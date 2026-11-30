using System.Globalization;

namespace Rigsight.Core.Notices;

/// <summary>
/// What a kept notification's own figures were (1.24), so the bell can fold repeats into one row and say each in its
/// hover: the reading, its limit, this PC's usual for it, the app it was with, and why it came as a card or was only kept
/// (<see cref="Why"/>). Kept with the notification as short text ("v=86;lim=83;lo=82;hi=87;app=Crimson%20Desert;why=inside").
/// </summary>
public sealed record NoticeFacts
{
    /// <summary>The first of a play: always a card.</summary>
    public const string First = "first";
    /// <summary>The first of a hot stretch outside a game: always a card.</summary>
    public const string Stretch = "stretch";
    /// <summary>A card, above this PC's usual in that game.</summary>
    public const string Above = "above";
    /// <summary>A card, hotter than the last one, with no usual known.</summary>
    public const string Hotter = "hotter";
    /// <summary>Kept in the list, inside this PC's usual in that game.</summary>
    public const string Inside = "inside";
    /// <summary>Kept in the list, the same stretch as the card before, with no usual to judge it by.</summary>
    public const string Again = "again";

    /// <summary>The reading, in °C (a temperature alert about one reading).</summary>
    public double? Value { get; init; }
    public double? Limit { get; init; }
    public double? Low { get; init; }
    public double? High { get; init; }
    /// <summary>The app it was with, by the name it had then.</summary>
    public string? App { get; init; }
    /// <summary>The reading in English ("CPU", "GPU", "GPU hot spot"); several: "CPU+GPU".</summary>
    public string? Part { get; init; }
    public string? Why { get; init; }

    public bool HasUsual => Low is not null && High is not null;

    public string Format()
    {
        var list = new List<string>();
        void Num(string key, double? v) { if (v is double d) list.Add($"{key}={d.ToString("0.#", CultureInfo.InvariantCulture)}"); }
        void Text(string key, string? v) { if (v is { Length: > 0 }) list.Add($"{key}={Uri.EscapeDataString(v)}"); }
        Num("v", Value);
        Num("lim", Limit);
        Num("lo", Low);
        Num("hi", High);
        Text("part", Part);
        Text("app", App);
        Text("why", Why);
        return string.Join(';', list);
    }

    public static NoticeFacts? Parse(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in text.Split(';'))
            if (pair.IndexOf('=') is > 0 and var at) map[pair[..at]] = pair[(at + 1)..];
        double? Num(string key) => map.TryGetValue(key, out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : null;
        string? Text(string key) => map.TryGetValue(key, out var s) ? Uri.UnescapeDataString(s) : null;
        return new NoticeFacts { Value = Num("v"), Limit = Num("lim"), Low = Num("lo"), High = Num("hi"), Part = Text("part"), App = Text("app"), Why = Text("why") };
    }
}
