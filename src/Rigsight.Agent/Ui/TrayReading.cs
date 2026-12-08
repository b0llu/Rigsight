using System.Drawing;
using Rigsight.Core;
using Rigsight.Core.Settings;
#if RIGSIGHT_APP
// Linked into the app for the Taskbar page's preview, in a namespace of its own there (the tests see both assemblies).
namespace Rigsight.TaskbarDrawing;
#else
using Rigsight.Agent.Widgets;

namespace Rigsight.Agent.Ui;
#endif

/// <summary>
/// A sensor for the taskbar, as read on the sampler thread: its name for the tooltip, its reading, the part it's
/// about (for its colour mark and grouping) with that hardware's name, and the word under it on the strip
/// (<see cref="TrayParts.ShortLabel"/>; <paramref name="OwnShort"/>: that word as it is, whatever its neighbours), the colours picked
/// for it on the Taskbar page (see <see cref="TrayColors"/>), and whether it has a box of its own in two rows.
/// Since 1.3 also its own <paramref name="Style"/> and <paramref name="Size"/>; the reading its look is drawn from
/// (<paramref name="LookId"/>, its kind and value: another reading's for "Together", else its own); a second value
/// (<paramref name="Second"/>: the upload speed of both speeds); and its cores' loads, 0 to 1, for Each core.
/// Since 1.3 also its own colours or grayscale (<paramref name="Gray"/>), background (<paramref name="Tiles"/>), names as
/// one letter in two rows (<paramref name="Letters"/>), and whether it shares its spot with the next (<paramref name="PairNext"/>;
/// null while no pairs are saved: as before 1.3), each already its own or the taskbar's (null: the taskbar's, as the drawing is told).
/// Shared with the Taskbar page, which draws its preview with the agent's own drawing (linked into the app).
/// Since 2026-11-20 its part's <paramref name="Icon"/> in place of its word (see TrayParts.IconKey; null: its word), under its
/// number or beside it (<paramref name="IconBeside"/>); <paramref name="PartIcon"/> its part's icon whatever its Names, for the
/// Icon style's Its icon look. Since 1.22.0 a wireless device's <paramref name="Charge"/> (a bolt after its number).
/// Since 1.24 its own <paramref name="Label"/> in place of its word (<paramref name="LabelBefore"/>: a short All sensors name from
/// before, see <see cref="RigsightSettings.TrayWordsBefore"/>), and the name its word's initials come from
/// (<paramref name="OwnName"/>; null: <paramref name="Name"/>), so a name given on All sensors never changes the taskbar.
/// Since 1.27 a temperature's <paramref name="HeatTop"/>: its look's part's heat limit in °C (see HeatLimits), which its
/// meters and rings fill against (null: out of 100°).
/// </summary>
internal readonly record struct TrayReading(string Id, string Name, SensorKind Kind, double? Value, TrayPart Part, string Hardware, string Short = "",
    string? NumberColor = null, string? NameColor = null, TrayLook Look = TrayLook.Number, string? TileColor = null, bool OwnShort = false, bool Alone = false,
    TrayStyle Style = TrayStyle.Strip, TraySize Size = TraySize.Auto, string? LookId = null, SensorKind? LookKind = null, double? LookValue = null,
    double? Second = null, float[]? Cores = null, bool? Gray = null, bool? Tiles = null, bool? Letters = null, bool? PairNext = null, bool GraphBehind = false,
    string? Icon = null, bool IconBeside = false, string? PartIcon = null, ChargeState Charge = ChargeState.Unknown,
    string? Label = null, bool LabelBefore = false, string? OwnName = null, double? HeatTop = null)
{
    /// <summary>The bolt after its number: a wireless device charging or full on power (1.22.0, see DeviceCharge.TileBolt).</summary>
    public bool Bolt => Kind == SensorKind.Battery && Value is not null && DeviceCharge.TileBolt(Charge);

    /// <summary>What its spot depends on (see <see cref="TrayParts.Spots"/>).</summary>
    public TrayParts.SpotOf Spot => new(Id, Group, Kind, Alone, BothSpeeds, PairNext);

    /// <summary>What decides whether it leads its pair as the ring with its number (see <see cref="TrayParts.RingLeader"/>).</summary>
    public (SensorKind Kind, string Group, TrayLook Shown, bool BothSpeeds) SpotLook => (Kind, Group, StripLook, BothSpeeds);

    /// <summary>Both speeds in one reading (download its number, upload with it).</summary>
    public bool BothSpeeds => Id == TrayParts.NetBoth;

    /// <summary>The reading its look shows: another's when it has one (Together), else its own.</summary>
    public string LookSource => LookId ?? Id;

    /// <summary>The kind its look shows.</summary>
    public SensorKind LookSourceKind => LookKind ?? Kind;

    /// <summary>The value its look shows (how full a ring is, the graph's newest point).</summary>
    public double? LookSourceValue => LookId is null ? Value : LookValue;

    /// <summary>
    /// How it draws on the strip: its look; a filled graph in place of a fill-up look it can't have, both speeds' every look
    /// with both, a battery that reports only a level as blocks, and Each core only with the cores known (see <see cref="TrayParts.LookFor"/>).
    /// </summary>
    public TrayLook StripLook
    {
        get
        {
            var look = TrayParts.LookFor(LookSourceKind, Look, BothSpeeds, Steps is not null);
            return look == TrayLook.Cores && Cores is not { Length: > 0 } ? TrayLook.Blocks : look;
        }
    }

    /// <summary>How it draws on an icon: its number, the icon filling up (Level), or a ring round it (see <see cref="TrayParts.IconLook"/>).</summary>
    public TrayLook IconLook => TrayParts.IconLook(LookSourceKind, Look, Steps is not null);

    /// <summary>How full its look is, 0 to 1 (see <see cref="TrayParts.Fill"/>).</summary>
    public float Fill => TrayParts.Fill(LookSourceKind, LookSourceValue, HeatTop);

    /// <summary>A battery that reports only a level: the steps of it lit (see <see cref="TrayParts.LevelStep"/>); null for any other.</summary>
    public int? Steps => TrayParts.LevelStep(LookSourceKind, LookSourceValue);

    /// <summary>
    /// Its tile's colour (see <see cref="TrayColors.TileAlpha"/>): the one picked, soft; else, on an icon, its name's
    /// colour, fainter; else the strip's faint neutral tile. Grayscale: grey tiles, whatever was picked.
    /// </summary>
    public Color TileOn(bool light, bool gray, bool icon)
    {
        if (!gray && TrayColors.Parse(TileColor) is { } c) return Color.FromArgb(TrayColors.TileAlpha(true, light), Of(c));
        if (icon) return Color.FromArgb(TrayColors.TileAlpha(false, light), NameOn(light, gray));
        return Color.FromArgb(TrayColors.NeutralTileAlpha(light), light ? Color.Black : Color.White);
    }

    /// <summary>Readings with the same group share icons when grouped (see <see cref="TrayParts.GroupOf"/>).</summary>
    public string Group => TrayParts.GroupOf(Part, Id);

    /// <summary>
    /// The number's colour: the one picked (made readable on this taskbar, 4.5:1), else as RigSight colours it (a
    /// temperature by how warm it is, the rest in the taskbar's text colour). Grayscale is grey whatever was picked.
    /// </summary>
    public Color NumberOn(bool light, bool gray) =>
        !gray && TrayColors.Parse(NumberColor) is { } c ? Of(TrayColors.ForTaskbar(c, light, TrayColors.TextContrast)) : WidgetRenderer.TrayColor(Kind, Value, light, gray);

    /// <summary>The name's colour, which its mark and graph take too: the one picked, else its part's.</summary>
    public Color NameOn(bool light, bool gray) =>
        !gray && TrayColors.Parse(NameColor) is { } c ? Of(TrayColors.ForTaskbar(c, light)) : WidgetRenderer.TrayMark(Part, light, gray);

    /// <summary>
    /// The colour its words are written in ("CPU", "Load"): its name's, deep enough to read at 4.5:1 on the bar (a light
    /// taskbar gets a deeper shade of the part's colour, see <see cref="TrayParts.WordColor"/>; a picked one is deepened).
    /// </summary>
    public Color WordOn(bool light, bool gray) =>
        !gray && TrayColors.Parse(NameColor) is { } c ? Of(TrayColors.ForTaskbar(c, light, TrayColors.TextContrast)) : WidgetRenderer.TrayWord(Part, light, gray);

    private static Color Of((byte R, byte G, byte B) c) => Color.FromArgb(c.R, c.G, c.B);
}
