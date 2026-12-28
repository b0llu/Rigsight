using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Rigsight.Core;
using Rigsight.Core.Data;
using Rigsight.Core.Protocol;
using Rigsight.Core.Reports;
using Rigsight.ViewModels;

namespace Rigsight.Models;

/// <summary>
/// One physical drive on the Storage page (wear and drive details, approved mock-up 2026-11-14): its letters nested under
/// it, its health word, life left and how fast it goes, its temperature and what it wrote this week. A network drive or a
/// letter whose drive gives no reading is a group of its own with only how full it is.
/// </summary>
public sealed partial class DriveGroup : ObservableObject
{
    public DriveGroup(string id, string name, DriveHealthInfo? health, DriveSummary? summary, IReadOnlyList<VolumeRow> letters, string section)
    {
        Id = id;
        Name = name;
        Health = health;
        Summary = summary;
        Letters = letters;
        Section = section;
    }

    /// <summary>The drive's key (or "letter:E" for one with no reading), so a rebuild keeps the drive opened.</summary>
    public string Id { get; }
    public string Name { get; }
    public DriveHealthInfo? Health { get; private set; }
    public DriveSummary? Summary { get; private set; }
    public IReadOnlyList<VolumeRow> Letters { get; private set; }
    /// <summary>"inside" or "other" (USB and network).</summary>
    public string Section { get; }
    /// <summary>What Windows itself says of the drive (its sort, size, connection), for one with no health reading.</summary>
    public DriveFacts Facts { get; init; } = DriveFacts.None;
    /// <summary>The agent reads health (it has admin rights), and has read the other drives' already.</summary>
    public bool AgentReads { get; init; }
    public bool OthersRead { get; init; }

    /// <summary>
    /// The same drive read again (every 10 seconds): the row is kept and given the new readings, so its live bars go on
    /// moving and a hover over it stays (1.24; the rows used to be made anew each time).
    /// </summary>
    public void Take(DriveGroup again)
    {
        Health = again.Health;
        Summary = again.Summary;
        // The letters are the page's own rows, kept while their figures are the same: the list is only given again when one changed.
        if (!Letters.SequenceEqual(again.Letters)) Letters = again.Letters;
        (_wear, _writtenWeek, _last) = (again._wear ?? _wear, again._writtenWeek ?? _writtenWeek, again._last ?? _last);
        OnPropertyChanged(string.Empty);
    }

    /// <summary>Windows' number for the drive (what its reads and writes are counted under); null for a network drive.</summary>
    public int? DiskNumber => Health?.DiskNumber ?? Letters.Select(l => l.Disk).FirstOrDefault(d => d is not null);

    // â”€â”€ Right now (1.24) â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

    private DriveNowRow? _now;
    /// <summary>What it reads and writes this second.</summary>
    public DriveNowRow Now => _now ??= new DriveNowRow(Name, Where, Scale);
    /// <summary>A row made anew for the same drive goes on from its figures.</summary>
    public void KeepNow(DriveGroup was) => _now = was._now;
    /// <summary>A network drive's reads and writes aren't this PC's to count.</summary>
    public bool HasNow => DiskNumber is not null && !IsNetwork;

    /// <summary>A live bar's full length: about the most a drive of this sort does (a figure of its own never comes from it).</summary>
    private double Scale => IsUsb ? 400e6 : Health is { IsNvme: true } || Health is null && Facts.Bus == "NVMe" ? 3500e6 : IsSsd ? 550e6 : 200e6;

    /// <summary>"the C drive", "the C and D drives"; nothing for a drive with no letter.</summary>
    private string Where
    {
        get
        {
            var letters = Letters.OrderBy(l => l.Root, StringComparer.OrdinalIgnoreCase).Select(l => l.Letter.TrimEnd(':')).ToList();
            return letters.Count switch
            {
                0 => "",
                1 => Lang.T($"the {letters[0]} drive"),
                _ => Lang.T($"the {string.Join(", ", letters.Take(letters.Count - 1))} and {letters[^1]} drives"),
            };
        }
    }

    // â”€â”€ Its row â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€â”€

    /// <summary>The drive's icon: a drive, a USB one, or one on another computer.</summary>
    public string Glyph => IsNetwork ? "\uE8CE" : IsUsb ? "\uE88E" : "\uEDA2";
    /// <summary>The health square's glyph, its colour and its tint: a tick, a warning sign, or a question mark with no reading.</summary>
    public string HealthGlyph => NeedsLook ? "\uE7BA" : HasReading && HasHealth ? "\uE73E" : "\uE9CE";
    public Brush HealthSquare => Brush(Level switch { 2 => "HotSoftBrush", 1 => "WarmSoftBrush", _ => HasReading && HasHealth ? "GoodSoftBrush" : "Surface2Brush" });
    /// <summary>Under the word, only when it needs a look: "12 bad sectors, up from 4 on 2 Nov".</summary>
    public string HealthLine => NeedsLook ? WhatLine : "";
    public bool HasReason => NeedsLook && Reason.Length > 0;

    /// <summary>The drive gives a life figure: it has the thin bar under it. One that doesn't (a hard drive) has "—" and its facts in the hover.</summary>
    public bool HasLife => LifeLeft.HasValue;
    public double LifeBar => Math.Clamp(LifeLeft ?? 0, 0, 100);
    public Brush LifeBarBrush => Brush(LifeLeft is double life && life <= DriveSummary.WornOut ? "HotBrush" : Level > 0 ? "WarmBrush" : "GoodBrush");
    /// <summary>"70%", or "—" for a drive with no life figure.</summary>
    public string LifeShown => LifeLeft is double life ? $"{life:0}%" : "—";
    public string LifeSubShown => HasLife ? LifeSub : "";
    /// <summary>The hover of "—": the bad sectors (and their rise) and the hours on; null with a life figure, or nothing known.</summary>
    public string? LifeTip
    {
        get
        {
            if (HasLife) return null;
            var bits = new List<string>();
            if (Sectors is long s)
                bits.Add(s == 0 ? Lang.T("No bad sectors") : WhatLine);
            if (Health?.PowerOnHours is long hours) bits.Add(Lang.T($"{hours:N0} hours on"));
            return bits.Count > 0 ? string.Join(" · ", bits) : null;
        }
    }

    public bool IsWindows => Letters.Any(l => string.Equals(l.Root, System.IO.Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase));
    public bool IsNetwork => Letters.Count > 0 && Letters.All(l => l.Kind == "network");
    internal static bool UsesUsb(DriveHealthInfo? drive, IReadOnlyList<VolumeRow> letters) =>
        drive?.Bus is "BusTypeUsb" or "Usb" or "USB" || letters.Any(l => l.Kind == "usb");
    public bool IsUsb => UsesUsb(Health, Letters) || Health is null && Facts.Bus == "USB";
    private bool IsSsd => Health is { IsSsd: true } or { IsNvme: true } || Health is null && Facts.Kind == DriveKind.Ssd;
    /// <summary>
    /// A drive the agent found whose SMART read gave nothing back (no attributes, status, wear, hours or temperature):
    /// many USB adapters and some controllers don't pass it on. Only its size and connection are known.
    /// </summary>
    private bool GaveNothing => Health is { Status: "Unknown", Life: null, Temperature: null, PowerOnHours: null, Attributes: null or { Count: 0 } };
    public bool HasReading => Health is not null && !GaveNothing;
    public bool HasLetters => Letters.Count > 0;
    public bool NoLetter => Letters.Count == 0;

    /// <summary>"SATA SSD · 480 GB · Windows", "Hard drive · 2 TB", "USB stick · 64 GB", "Network drive".</summary>
    public string KindText => string.Join(" · ", IsWindows ? [.. Sort, Lang.T("Windows")] : Sort);

    /// <summary>Under its name in the table: "SATA SSD · 480 GB · holds C: and D:, with Windows".</summary>
    public string HoldsText
    {
        get
        {
            if (IsNetwork || NoLetter) return KindText;
            string letters = Wording.JoinAnd(Letters.OrderBy(l => l.Root, StringComparer.OrdinalIgnoreCase).Select(l => l.Letter));
            return string.Join(" · ", [.. Sort, IsWindows ? Lang.T($"holds {letters}, with Windows") : Lang.T($"holds {letters}")]);
        }
    }

    /// <summary>What sort of drive and how big.</summary>
    private List<string> Sort
    {
        get
        {
            if (IsNetwork) return [Lang.T("Network drive")];
            var bits = new List<string>();
            if (Health is { } h)
            {
                bits.Add(IsUsb ? IsSsd ? Lang.T("USB SSD") : Lang.T("USB drive")
                    : h.IsNvme ? Lang.T("NVMe SSD") : h.IsSsd ? Lang.T("SATA SSD") : Lang.T("Hard drive"));
                if (h.SizeBytes > 0) bits.Add(Units.DiskBytes((long)h.SizeBytes));
            }
            else
            {
                if (DriveFacts.KindText(Facts.Kind, Facts.Bus) is { } kind) bits.Add(kind);
                else if (IsUsb) bits.Add(Lang.T("USB drive"));
                if (DriveFacts.SizeText(Facts.Bytes) is { } size) bits.Add(size);
            }
            return bits;
        }
    }

    // ── Health ──────────────────────────────────────────────────────────

    private double? LifeLeft => Health?.Life ?? Summary?.Life?.Value;
    private bool HasHealth => LifeLeft.HasValue || Health?.Status is "Good" or "Caution" or "Bad";
    /// <summary>0 for no warning, 1 for early warning, 2 for failing.</summary>
    public int Level => DriveSummary.HealthLevel(Health?.Status, LifeLeft);
    public bool NeedsLook => HasReading && Level > 0;
    public bool IsFailing => Level == 2;
    public string HealthWord => Level switch { 2 => Lang.T("Failing"), 1 => Lang.T("Early warning"), _ => HasHealth ? Lang.T("Healthy") : Lang.T("No reading") };
    public Brush HealthBrush => Brush(Level switch { 2 => "HotBrush", 1 => "WarmBrush", _ => HasHealth ? "GoodBrush" : "FaintBrush" });
    /// <summary>The word itself is only coloured when it needs a look (a healthy drive's word is plain, its dot green).</summary>
    public Brush HealthTextBrush => NeedsLook ? HealthBrush : !HasHealth ? Brush("MutedBrush") : Brush("TextBrush");

    private long? Sectors => Health is { } h && (h.ReallocatedSectors, h.PendingSectors, h.UncorrectableSectors) is not (null, null, null)
        ? (h.ReallocatedSectors ?? 0) + (h.PendingSectors ?? 0) + (h.UncorrectableSectors ?? 0) : null;

    /// <summary>The "Life left" column: an SSD's life, a hard drive's bad sectors.</summary>
    public string LifeText
    {
        get
        {
            if (LifeLeft is double life) return $"{life:0}%";
            return Sectors is long s ? s == 0 ? Lang.T("No bad sectors") : s == 1 ? Lang.T("1 bad sector") : Lang.T($"{s:N0} bad sectors") : "";
        }
    }

    public Brush LifeBrush => Health?.Life is double life && life <= DriveSummary.WornOut || Sectors > 0 ? HealthBrush : Brush("TextBrush");

    /// <summary>Under it: the pace of wear ("8% a year"), a hard drive's hours, or the bad sectors' rise.</summary>
    public string LifeSub => _wear is { } w && Health?.Life is not null
        ? w.LifePerYear is double perYear ? perYear < 0.5 ? Lang.T("Under 1% a year") : Lang.T($"{perYear:0}% a year") : ""
        : _wear is { SectorsThen: long then, SectorsNow: long now } && now > then && w2().ThenDate is DateTime t ? Lang.T($"Up from {then:N0} on {t:d MMM}")
        : Health?.PowerOnHours is long hours && Health.Life is null ? Lang.T($"{hours:N0} hours on") : "";

    private WearRow w2() => _wear!;

    private WearRow? _wear;
    /// <summary>The drive's wear against its earlier weeks (read from its daily rows): its pace and its sectors' rise.</summary>
    public WearRow? Wear
    {
        get => _wear;
        set { _wear = value; OnPropertyChanged(string.Empty); }
    }

    public string TempText => Health?.Temperature is double t ? Units.TempShort(t) : "";
    public bool IsHot => Health is { Temperature: double t, TemperatureWarning: double warn } && warn > 0 && t >= warn;
    public Brush TempBrush => IsHot ? Brush("WarmBrush") : Brush("TextBrush");
    public string TempSub => IsHot && Health?.TemperatureWarning is double warn ? Lang.T($"Warns at {Units.TempShort(warn)}") : "";

    private double? _writtenWeek;
    /// <summary>What it wrote in the last 7 days (in the drive's own GB, see <see cref="Core.Storage.DriveGb"/>), from its lifetime count then and now; null until it has a week's rows.</summary>
    public double? WrittenWeek
    {
        get => _writtenWeek;
        set { _writtenWeek = value; OnPropertyChanged(); OnPropertyChanged(nameof(WrittenText)); }
    }
    /// <summary>What it wrote in the last 7 days; under a week of its daily record, too soon; a drive that doesn't count its writes, no reading.</summary>
    public string WrittenText => WrittenWeek is double gb ? Core.Storage.DriveGb.Text(gb) : !HasReading ? ""
        : Health?.WrittenGb is null ? Wording.NoReading : Lang.T("Too soon to say");

    /// <summary>A row with no reading says why, across the health columns.</summary>
    public string Note => IsNetwork ? Lang.T("Only how full it is, since it's on another computer")
        : IsUsb ? Lang.T("Only how full it is, through this USB adapter")
        : GaveNothing ? Lang.T("Only how full it is, since this drive gives no health readings")
        : AgentReads ? OthersRead ? Lang.T("Only how full it is, since this drive gives no health readings") : Lang.T("Its health hasn't been read yet")
        : Lang.T("Drive health needs admin rights on this PC.");

    // ── Needs a look card ───────────────────────────────────────────────

    /// <summary>What happened, in the card's colour: "12 bad sectors, up from 4 on 2 Nov", "8% life left, about 9% used a year".</summary>
    public string WhatLine
    {
        get
        {
            if (Sectors is long s && s > 0)
            {
                string count = s == 1 ? Lang.T("1 bad sector") : Lang.T($"{s:N0} bad sectors");
                return _wear is { SectorsThen: long then, ThenDate: DateTime t } && then < s ? Lang.T($"{count}, up from {then:N0} on {t:d MMM}") : count;
            }
            if (Health?.Life is double life)
                return _wear?.LifePerYear is double perYear && perYear >= 0.5 ? Lang.T($"{life:0}% life left, about {perYear:0}% used a year") : Lang.T($"{life:0}% life left");
            return Summary?.StateWord ?? "";
        }
    }

    /// <summary>Why, in grey under it: the drive health card's own sentence.</summary>
    public string Reason => Summary?.HealthReason ?? "";

    // ── The opened drive's tiles ────────────────────────────────────────

    /// <summary>"the C and D drives · Windows" style line under an opened drive's name.</summary>
    public string OpenedSub
    {
        get
        {
            string where = Where is { Length: > 0 } w ? w : Lang.T("No drive letter");
            return KindText.Length > 0 ? $"{KindText} · {where}" : where;
        }
    }

    // What it said on the last day it was read, for a drive that gives no reading now (RigSight without admin rights).

    private DriveHealthDay? _last;
    public DriveHealthDay? Last
    {
        get => _last;
        set { _last = value; OnPropertyChanged(string.Empty); }
    }
    public bool HasLast => !HasReading && Last is not null;
    public bool HasTiles => HasReading || HasLast;
    /// <summary>Neither read now nor before: why, in place of the tiles.</summary>
    public bool HasNoTiles => !HasTiles;
    /// <summary>Under the last day's figures: why they aren't read now.</summary>
    public string LastNote => HasLast && !AgentReads ? Lang.T("Reading these again needs admin rights on this PC.") : "";

    /// <summary>0 for no warning, 1 for early warning, 2 for failing: now, or on the last day it was read.</summary>
    private int OpenedLevel => HasLast ? DriveSummary.HealthLevel(Last!.Status, Last.Life) : Level;
    /// <summary>Beside its name: "Healthy", or without a reading now "Last read today" and "Early warning, last read on 3 Nov".</summary>
    public string OpenedWord
    {
        get
        {
            if (!HasLast) return HealthWord;
            var day = TimeUtil.FromUnix(Last!.Day).Date;
            string read = day == DateTime.Today ? Lang.T("last read today") : day == DateTime.Today.AddDays(-1) ? Lang.T("last read yesterday") : Lang.T($"last read on {day:d MMM}");
            return OpenedLevel switch { 2 => $"{Lang.T("Failing")}, {read}", 1 => $"{Lang.T("Early warning")}, {read}", _ => Wording.Capital(read) };
        }
    }
    /// <summary>The dot before it: not where the word only says when it was read.</summary>
    public bool HasOpenedDot => !HasLast || OpenedLevel > 0;
    public Brush OpenedBrush => HasLast ? Brush(OpenedLevel switch { 2 => "HotBrush", 1 => "WarmBrush", _ => "MutedBrush" }) : HealthBrush;
    public Brush OpenedTextBrush => HasLast ? OpenedBrush : HealthTextBrush;
    public FontWeight OpenedWeight => OpenedLevel > 0 && HasTiles ? FontWeights.SemiBold : FontWeights.Normal;

    private double? TileLife => HasLast ? Last!.Life : LifeLeft;
    private long? TileSectors => !HasLast ? Sectors : (Last!.Reallocated, Last.Pending, Last.Uncorrectable) is (null, null, null) ? null
        : (Last.Reallocated ?? 0) + (Last.Pending ?? 0) + (Last.Uncorrectable ?? 0);
    public string TileLifeLabel => TileLife.HasValue || (IsSsd && TileSectors is null) ? Lang.T("LIFE LEFT") : Lang.T("BAD SECTORS");
    public string TileLifeValue => TileLife is double l ? $"{l:0}%" : TileSectors is long s ? s == 0 ? Lang.T("None") : $"{s:N0}" : Lang.T("No reading");
    public string TileLifeSub => HasLast ? "" : LifeSub;
    public string TileWritten => (HasLast ? Last!.WrittenGb : Health?.WrittenGb) is double w ? Core.Storage.DriveGb.Text(w) : Lang.T("No reading");
    public string TileWrittenSub => WrittenWeek is double gb ? Lang.T($"{Core.Storage.DriveGb.Text(gb)} in the last 7 days") : "";
    public string TileHours => (HasLast ? Last!.Hours : Health?.PowerOnHours) is long h ? h == 1 ? Lang.T("1 hour") : Lang.T($"{h:N0} hours") : Lang.T("No reading");
    public string TileHoursSub => !HasLast && Health?.PowerOnCount is long n ? n == 1 ? Lang.T("Switched on once") : Lang.T($"Switched on {n:N0} times") : "";
    /// <summary>The temperature now; without a reading, the highest on the last day it was read.</summary>
    public string TileTempLabel => HasLast ? Lang.T("HIGHEST TEMPERATURE") : Lang.T("TEMPERATURE");
    public string TileTemp => HasLast ? Last!.TempMax is double max ? Units.TempShort(max) : Lang.T("No reading") : TempText.Length > 0 ? TempText : Lang.T("No reading");
    public string TileTempSub => !HasLast && Health?.TemperatureWarning is double warn && warn > 0 ? Lang.T($"Warns at {Units.TempShort(warn)}") : "";

    /// <summary>The page's own question for the AI about this drive.</summary>
    public Services.AiQuestion Ask => new(Lang.T($"Is my drive {Name} okay?"), Core.Ai.AiPages.Storage);

    /// <summary>The letter the card's bar shows: the drive's fullest.</summary>
    public VolumeRow? MainLetter => Letters.OrderByDescending(l => l.UsedPercent).FirstOrDefault();

    private static Brush Brush(string key) => (Brush)Application.Current.FindResource(key);
}

/// <summary>
/// One app's reads and writes on the drives over a period (see ReportService.DiskUseAsync); <see cref="MainDisk"/> is the
/// drive it used most, <see cref="Drives"/> each drive it used, busiest first (built in Core, <see cref="Core.Storage.AppDrives"/>).
/// </summary>
public sealed record DiskUseLine(string Name, bool IsWindows, string? MainDisk, long Read, long Write, string? Path = null)
{
    public long Total => Read + Write;
    public IReadOnlyList<Core.Storage.DriveShare> Drives { get; init; } = [];
    /// <summary>A game's reads for each hour open and again in the same play; null for any other app.</summary>
    public Core.Storage.GameReading? Game { get; init; }
}

/// <summary>
/// A line of "What reads and writes" (1.23.0 mock-up, Storage): the app's icon and name with its drives under it, busiest
/// first ("E:, C: and F:"), its read and written as one bar in two tones sized against the line with the most, and its
/// total, read and written. A line on more than one drive opens in place to a line per drive (<see cref="Split"/>); on an
/// opened drive's list there are no drives under the name and nothing opens.
/// </summary>
public sealed partial class DiskUseRow(string name, bool isWindows, string? path, double readShare, double writeShare, long readBytes, long writeBytes,
    string caption, IReadOnlyList<DiskDriveRow> split, GameReadLines? game = null) : ObservableObject
{
    public string Name { get; } = name;
    public bool IsWindows { get; } = isWindows;
    public string? Path { get; } = path;
    /// <summary>The lines the list shows before it's scrolled, a little over: their icons are read with the list.</summary>
    public const int InView = 12;

    private bool _iconAsked;
    /// <summary>
    /// Its icon: at once when it has been read already, else read off the window's thread when its line first comes into
    /// view and shown as it arrives. Windows' plain program icon for a program with none.
    /// </summary>
    public ImageSource? Icon
    {
        get
        {
            if (string.IsNullOrEmpty(Path)) return Services.IconCache.Program;
            if (Services.IconCache.Has(Path)) return Services.IconCache.Get(Path) ?? Services.IconCache.Program;
            if (!_iconAsked)
            {
                _iconAsked = true;
                _ = ReadIconAsync();
            }
            return null;
        }
    }

    private async Task ReadIconAsync()
    {
        await Task.Run(() => Services.IconCache.Get(Path));
        OnPropertyChanged(nameof(Icon));
    }

    public double ReadShare { get; } = readShare;
    public double WriteShare { get; } = writeShare;
    public long ReadBytes { get; } = readBytes;
    public long WriteBytes { get; } = writeBytes;
    public long TotalBytes => ReadBytes + WriteBytes;
    public string Total => Core.Units.DiskBytes(TotalBytes);
    public string Read => Core.Units.DiskBytes(ReadBytes);
    public string Written => Core.Units.DiskBytes(WriteBytes);
    /// <summary>Its drives under its name, busiest first ("C: and E:"); empty on an opened drive's list.</summary>
    public string Caption { get; } = caption;
    public bool HasCaption => Caption.Length > 0;
    /// <summary>A line per drive, when it used more than one (none otherwise: there is nothing to split).</summary>
    public IReadOnlyList<DiskDriveRow> Split { get; } = split;
    public bool HasSplit => Split.Count > 1;
    /// <summary>A game's reads for each hour it was open, and how much was read again in the same play (1.31); null for any other app.</summary>
    public GameReadLines? Game { get; } = game;
    public bool HasGame => Game is not null;
    /// <summary>It used more than one drive, or is a game with something to say: it has the chevron, and a click opens or closes it.</summary>
    public bool CanOpen => HasSplit || HasGame;
    /// <summary>On an opened drive's list: when, and everything read and written on it, which the line's hover sets it against.</summary>
    public (string When, long Reads, long Writes)? OnDrive { get; init; }
    /// <summary>The room for the chevron.</summary>
    public GridLength Lead { get; init; } = new(18);

    /// <summary>The hover of a line on an opened drive's list: what it read and wrote, and how much of all reads and writes on the drive that is.</summary>
    public Controls.RichTip? Tip() => OnDrive is not { } on ? null : new(Name)
    {
        Sub = on.When,
        Facts =
        [
            new(Lang.T("READ"), Read), new(Lang.T("WRITTEN"), Written),
            new(Lang.T("OF ALL READS"), Share(ReadBytes, on.Reads)), new(Lang.T("OF ALL WRITES"), Share(WriteBytes, on.Writes)),
        ],
    };

    private static string Share(long part, long all) => part == 0 || all <= 0 ? "0%" : 100.0 * part / all < 1 ? Lang.T("Under 1%") : $"{100.0 * part / all:0}%";

    /// <summary>Opened to its split by drive (kept through a sort, a search, another period or the drives named again).</summary>
    [ObservableProperty] private bool _isOpen;
}

/// <summary>
/// What an opened game says over its drives (approved mock-up 2026-12-13): "Read 527 GB an hour on average, over the 33h
/// 06m it was open", then a bar of what was read the first time and again in the same play, with both figures and, where
/// only part of the period was told apart, since when. The figures are marked for <see cref="Controls.Bolds"/>.
/// </summary>
public sealed class GameReadLines(Core.Storage.GameReading g, bool byHour)
{
    public string Hourly { get; } = g.PerHour is double perHour
        ? Lang.T($"Read **{Core.Units.DiskBytes(perHour)}** an hour on average, over the {Core.Units.Duration(g.OpenSeconds)} it was open") : "";
    public bool HasHourly => Hourly.Length > 0;
    public bool HasSplit { get; } = g.HasSplit;
    private readonly double _all = Math.Max(1, (g.First ?? 0) + (g.Again ?? 0));
    public double FirstShare => (g.First ?? 0) / _all;
    public double AgainShare => (g.Again ?? 0) / _all;
    public string First { get; } = g.First is long f ? Lang.T($"**{Core.Units.DiskBytes(f)}** the first time") : "";
    public string Again { get; } = g.Again is long a ? Lang.T($"**{Core.Units.DiskBytes(a)}** again in the same play") : "";
    public string Since { get; } = g.Since is not long s ? ""
        : byHour ? Lang.T($"Since {TimeUtil.FromUnix(s):h tt}") : Lang.T($"Since {TimeUtil.FromUnix(s):d MMM}");
}

/// <summary>
/// One drive in an opened line of "What reads and writes": its letter in a chip (a drive icon for a drive with none), its
/// name ("Local Disk"), the same bar in two tones sized against the app's own total, and its total, read and written.
/// </summary>
public sealed record DiskDriveRow(string Chip, bool HasLetter, string Name, double ReadShare, double WriteShare, long ReadBytes, long WriteBytes)
{
    public long TotalBytes => ReadBytes + WriteBytes;
    public string Total => Core.Units.DiskBytes(TotalBytes);
    public string Read => Core.Units.DiskBytes(ReadBytes);
    public string Written => Core.Units.DiskBytes(WriteBytes);
}

/// <summary>
/// One line of Every reading in plain words (approved mock-up 2026-11-14): the reading worked out in Core
/// (<see cref="Core.Storage.DriveReading"/>) with its brushes, and the change column's width (none on a drive's first day).
/// </summary>
public sealed class ReadingLine(Core.Storage.DriveReading r, GridLength sinceWidth, bool isFirst)
{
    /// <summary>The group's first line, which has no line above it (its heading has one under it).</summary>
    public bool IsFirst { get; } = isFirst;
    public string Name => r.Name;
    public string What => r.What;
    public string Now => r.Now;
    public string Usual => r.Usual;
    public bool HasUsual => r.Usual.Length > 0;
    public string Change => r.Change;
    public string Glyph => r.Glyph;
    public string Tip => r.Tip;
    public string MakerLine => r.MakerLine;
    public bool HasMakerLine => r.MakerLine.Length > 0;
    public bool HasDot => r.Dot != Core.Storage.ReadingDot.None;
    public Brush? Dot => DriveReadingBrushes.Dot(r.Dot);
    public Brush IconBrush => DriveReadingBrushes.Get(r.Colour);
    public Brush ValueBrush => DriveReadingBrushes.Get(r.ValueWarm ? "WarmBrush" : "TextBrush");
    /// <summary>Amber only when a watched reading went the wrong way.</summary>
    public Brush ChangeBrush => DriveReadingBrushes.Get(r.ChangeWarm ? "WarmBrush" : "MutedBrush");
    public GridLength SinceWidth { get; } = sinceWidth;
    /// <summary>
    /// The change shows only while its column does: with no earlier day the column is 0 wide, and its text wrapped a letter
    /// a line there, making every line some 300 px tall (the user's test copy, 2026-11-14).
    /// </summary>
    public bool HasChange => SinceWidth.Value > 0 && r.Change.Length > 0;
}

/// <summary>One line of Every reading as the drive reports it (see <see cref="Core.Storage.DriveAttributeLine"/>), its columns' widths set by the drive's kind.</summary>
public sealed class OwnReadingLine(Core.Storage.DriveAttributeLine a, bool nvme)
{
    public string IdText => a.IdText;
    public string Name => a.Name;
    public string Plain => a.Plain;
    public bool HasPlain => a.Plain.Length > 0;
    public string Score => a.Score;
    public string Lowest => a.Lowest;
    public string Limit => a.Limit;
    public string Count => a.Packed ? "" : a.Count;
    public string Tip => a.Tip;
    /// <summary>More than one figure in one number (1.24): the chip and the number as the drive gives it, in hex, with its own hover.</summary>
    public bool Packed => a.Packed;
    public string Hex => a.Hex;
    private Controls.RichTip? _packedTip;
    public Controls.RichTip? PackedTip => !a.Packed ? null : _packedTip ??= new Controls.RichTip(a.Name)
    {
        Sub = a.Plain.Length > 0 ? $"{a.IdText} · {a.Plain}" : a.IdText,
        Big = Lang.T("Packed value"),
        Facts = [new(Lang.T("AS THE DRIVE GIVES IT"), a.Hex, Wide: true), new(Lang.T("AS ONE NUMBER"), a.Count, Wide: true)],
        Mark = null,
        Aside = a.PackedNote,
    };
    public bool Watched => a.Watched;
    public Brush? Dot => DriveReadingBrushes.Dot(a.Dot);
    /// <summary>Score, Lowest and Limit: none on an NVMe drive, which gives counts only.</summary>
    public GridLength ScoreWidth => DriveReadingBrushes.ScoreWidth(nvme);
    public GridLength CountWidth => DriveReadingBrushes.CountWidth(nvme);
}

/// <summary>The palette brushes and column widths Every reading's lines use.</summary>
public static class DriveReadingBrushes
{
    public static Brush Get(string key) => Application.Current?.TryFindResource(key) as Brush ?? Brushes.Gray;

    public static Brush? Dot(Core.Storage.ReadingDot dot) => dot switch
    {
        Core.Storage.ReadingDot.Good => Get("GoodBrush"),
        Core.Storage.ReadingDot.Warm => Get("WarmBrush"),
        _ => null,
    };

    public static GridLength ScoreWidth(bool nvme) => new(nvme ? 0 : 72);
    // A packed reading's chip and hex need the room on a SATA drive's list.
    public static GridLength CountWidth(bool nvme) => new(nvme ? 170 : 210);
}
