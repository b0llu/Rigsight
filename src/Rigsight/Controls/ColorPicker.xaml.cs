using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;
using Rigsight.Core;

namespace Rigsight.Controls;

/// <summary>
/// The colours of one taskbar reading (Taskbar page), floating next to its Colors button: its number's (by heat, for a
/// temperature, or a colour), its name's, which also colours its graph and its icon's tile, and its tile's (Auto: the
/// usual tile). The quick picks are <see cref="TrayColors.Palette"/>, then the colours made with that row's "+" (picked
/// on a square and a hue bar or typed as a code), in the order made, kept for every reading. Each row shows three lines
/// of tiles and scrolls past them. A pick is used at once (see <see cref="Changed"/>) and the picker stays open for the next.
/// </summary>
public partial class ColorPicker : UserControl
{
    private string? _number, _name, _tile;
    private bool _temperature;
    private string _partHex = "#949494";
    private string? _customFor;            // "number", "name" or "tile": what the custom colour is for, while it's open
    private double _hue = 220, _sat = 0.64, _val = 1;
    private bool _typing;
    private List<string> _numberCustoms = [], _nameCustoms = [], _tileCustoms = [];
    private IReadOnlyList<(string Name, string Hex)> _quick = TrayColors.Palette;
    private bool _one;

    // One of a reading's colours alone (the Taskbar page's swatches, 2026-12-07): "number", "name" or "tile"; null, all three.
    private string? _part;
    private bool _gray, _noTile;

    /// <summary>The number's "Grayscale" picked (true) or left for a colour (false): the reading's own Color or Grayscale.</summary>
    public event Action<bool>? GrayPicked;

    /// <summary>The tile's "No tile" picked: the reading without a tile.</summary>
    public event Action? NoTilePicked;

    /// <summary>
    /// Opens under <paramref name="target"/> for one of a reading's colours (<paramref name="part"/>: "number", "name" or
    /// "tile"), the others' rows hidden: the number's with "Grayscale" first (<paramref name="gray"/>: it's in grayscale
    /// now), the tile's with "No tile" first (<paramref name="noTile"/>: it has none now). A pick comes as before through
    /// <see cref="Changed"/>; Grayscale through <see cref="GrayPicked"/>, No tile through <see cref="NoTilePicked"/>.
    /// </summary>
    public void OpenPart(FrameworkElement target, string part, string heading, bool temperature, string? number, string? name, string? tile, string partHex, string defaultText,
        IReadOnlyList<string> numberCustoms, IReadOnlyList<string> nameCustoms, IReadOnlyList<string> tileCustoms, string? nameCaption, bool gray, bool noTile)
    {
        Open(target, heading, temperature, number, name, tile, partHex, defaultText, numberCustoms, nameCustoms, tileCustoms, part == "name", part == "tile", nameCaption);
        _part = part;
        _gray = gray;
        _noTile = noTile;
        bool numberShows = part == "number";
        NumberCaption.Visibility = NumberScroll.Visibility = numberShows ? Visibility.Visible : Visibility.Collapsed;
        NameCaption.Margin = TileCaption.Margin = new Thickness(0, 12, 0, 8);
        // The usual tile is the tile's own default: its row has Auto, so no Default under it.
        DefaultRow.Visibility = part == "tile" ? Visibility.Collapsed : Visibility.Visible;
        Refresh();
    }

    public ColorPicker() => InitializeComponent();

    /// <summary>A colour picked: the number's, the name's and the tile's now (null: as RigSight colours them).</summary>
    public event Action<string?, string?, string?>? Changed;

    /// <summary>A colour made with "+": for the number ("number"), the name ("name") or the tile ("tile"), and its code, to keep with the others.</summary>
    public event Action<string, string>? CustomMade;

    /// <summary>Opens under <paramref name="target"/> for a reading: its name, whether it's a temperature, its colours and its part's.</summary>
    /// <summary>
    /// The name's and tile's rows show only for colours the reading draws (a big number has no name; a reading off a tile
    /// has none); the name's row is headed as what it colours (<paramref name="nameCaption"/>: an icon's ring or fill).
    /// </summary>
    public void Open(FrameworkElement target, string heading, bool temperature, string? number, string? name, string? tile, string partHex, string defaultText,
        IReadOnlyList<string> numberCustoms, IReadOnlyList<string> nameCustoms, IReadOnlyList<string> tileCustoms,
        bool showName = true, bool showTile = true, string? nameCaption = null)
    {
        _quick = TrayColors.Palette;
        _one = false;
        _part = null;
        _gray = _noTile = false;
        NumberCaption.Visibility = NumberScroll.Visibility = DefaultRow.Visibility = Visibility.Visible;
        NameCaption.Margin = TileCaption.Margin = new Thickness(0, 6, 0, 8);
        NumberScroll.Margin = new Thickness(0);
        var nameShows = showName ? Visibility.Visible : Visibility.Collapsed;
        NameCaption.Visibility = NameScroll.Visibility = nameShows;
        NameCaption.Text = nameCaption ?? Lang.T("NAME");
        TileCaption.Visibility = TileScroll.Visibility = showTile ? Visibility.Visible : Visibility.Collapsed;
        _numberCustoms = [.. numberCustoms];
        _nameCustoms = [.. nameCustoms];
        _tileCustoms = [.. tileCustoms];
        _temperature = temperature;
        _number = number;
        _name = name;
        _tile = tile;
        _partHex = partHex;
        _customFor = null;
        Heading.Text = heading;
        DefaultText.Text = defaultText;
        Pop.PlacementTarget = target;
        Refresh();
        NumberScroll.ScrollToTop();
        NameScroll.ScrollToTop();
        TileScroll.ScrollToTop();
        Pop.IsOpen = true;
    }

    /// <summary>
    /// Opens under <paramref name="target"/> for one colour (a widget's background): <paramref name="quick"/> as the quick
    /// colours, then those made with "+" and "+" itself, as the Taskbar page's picker has them. A pick comes as the
    /// number's colour in <see cref="Changed"/>; one made with "+" as the number's in <see cref="CustomMade"/>.
    /// </summary>
    public void OpenOne(FrameworkElement target, string heading, string? selected, IReadOnlyList<(string Name, string Hex)> quick, IReadOnlyList<string> customs)
    {
        Open(target, heading, false, selected, null, null, "#949494", "", customs, [], [], showName: false, showTile: false);
        _quick = quick;
        _one = true;
        NumberCaption.Visibility = DefaultRow.Visibility = Visibility.Collapsed;
        NumberScroll.Margin = new Thickness(0, 12, 0, 0);
        Refresh();
    }

    public void Close() => Pop.IsOpen = false;

    /// <summary>The number's colour in use (by heat when nothing was picked for a temperature).</summary>
    private string? NumberShown => _number ?? (_temperature ? TrayColors.Heat : null);

    /// <summary>The name's colour in use: picked, else its part's.</summary>
    private string NameShown => _name ?? _partHex;

    private void Refresh()
    {
        bool numberShows = _part is null or "number";
        HeatButton.Visibility = _temperature && numberShows ? Visibility.Visible : Visibility.Collapsed;
        HeatButton.Tag = !_gray && NumberShown == TrayColors.Heat ? "on" : null;
        GrayButton.Visibility = _part == "number" ? Visibility.Visible : Visibility.Collapsed;
        GrayButton.Tag = _gray ? "on" : null;
        // In grayscale none of its colours is in use: Grayscale is ticked instead.
        Fill(NumberTiles, _gray ? null : NumberShown, "number");
        Fill(NameTiles, NameShown, "name");
        Fill(TileTiles, _noTile ? null : _tile, "tile");
        Custom.Visibility = _customFor is null ? Visibility.Collapsed : Visibility.Visible;
        CustomHeading.Text = _one ? Lang.T("Custom color") : _customFor switch
        {
            "name" => Lang.T("Custom color for the name"),
            "tile" => Lang.T("Custom color for the tile"),
            _ => Lang.T("Custom color for the number"),
        };
    }

    private List<string> CustomsOf(string kind) => kind switch { "number" => _numberCustoms, "tile" => _tileCustoms, _ => _nameCustoms };

    /// <summary>
    /// The quick picks, the colours made with "+" (and one in use that isn't among them), then "+"; the tile's row starts
    /// with Auto (the usual tile), ticked while none is picked.
    /// </summary>
    private void Fill(WrapPanel tiles, string? selected, string kind)
    {
        tiles.Children.Clear();
        if (kind == "tile" && _part == "tile")
        {
            // No tile: the reading straight on the taskbar (its own background, before 2026-12-07 a row of its own).
            var none = new Button
            {
                Style = (Style)Resources["Swatch"], Background = Brushes.Transparent, Tag = _noTile ? "on" : null, ToolTip = Lang.T("No tile"),
                Content = new TextBlock { Text = Lang.T("None"), FontSize = TextSize.MiniPlus, Foreground = (Brush)FindResource("TextBrush") },
            };
            if (!_noTile) none.SetResourceReference(BorderBrushProperty, "StrokeBrush");
            AutomationProperties.SetName(none, Lang.T("No tile"));
            none.Click += (_, _) =>
            {
                _noTile = true;
                Refresh();
                NoTilePicked?.Invoke();
            };
            tiles.Children.Add(none);
        }
        if (kind == "tile")
        {
            var auto = new Button
            {
                Style = (Style)Resources["Swatch"], Background = (Brush)FindResource("Surface2Brush"), Tag = selected is null && !_noTile ? "on" : null,
                ToolTip = Lang.T("The usual tile"),
                Content = new TextBlock { Text = Lang.T("Auto"), FontSize = TextSize.MiniPlus, Foreground = (Brush)FindResource("TextBrush") },
            };
            AutomationProperties.SetName(auto, Lang.T("The usual tile"));
            auto.Click += (_, _) => Pick("tile", null);
            tiles.Children.Add(auto);
        }
        foreach (var (name, hex) in _quick) tiles.Children.Add(Tile(Lang.T(name), hex, selected, kind));
        var made = CustomsOf(kind).Where(c => _quick.All(p => !Same(p.Hex, c))).ToList();
        if (selected is not null && selected != TrayColors.Heat && _quick.All(p => !Same(p.Hex, selected)) && made.All(c => !Same(c, selected)))
            made.Add(selected);
        foreach (var hex in made) tiles.Children.Add(Tile($"{Lang.T("Custom color")} {hex}", hex, selected, kind));
        var add = new Button { Style = (Style)Resources["AddSwatch"], Tag = _customFor == kind ? "on" : null, ToolTip = Lang.T("Custom color") };
        AutomationProperties.SetName(add, Lang.T("Custom color"));
        add.Click += (_, _) =>
        {
            if (_customFor == kind) _customFor = null;
            else
            {
                _customFor = kind;
                string from = (kind switch { "number" => NumberShown, "tile" => _tile, _ => NameShown }) is { } h && h != TrayColors.Heat ? h : "#5B8CFF";
                SetFrom(from);
            }
            Refresh();
        };
        tiles.Children.Add(add);
    }

    private Button Tile(string name, string hex, string? selected, string kind)
    {
        var c = ColorOf(hex);
        bool on = selected is not null && Same(hex, selected);
        var tile = new Button
        {
            Style = (Style)Resources["Swatch"],
            Background = new SolidColorBrush(c),
            Tag = on ? "on" : null,
            ToolTip = name,
            Content = on ? new TextBlock
            {
                Text = "", Style = (Style)FindResource("Icon"), FontSize = IconSize.S13,
                Foreground = Dark(c) ? Brushes.White : Brushes.Black,
            } : null,
        };
        // A background's dark and light colours are edged, so the one like the picker's own still shows (the mock-up's swatches).
        if (_one && !on) tile.SetResourceReference(BorderBrushProperty, "StrokeBrush");
        AutomationProperties.SetName(tile, name);
        tile.Click += (_, _) => Pick(kind, hex);
        return tile;
    }

    private void Pick(string kind, string? value)
    {
        if (kind == "number") _number = value;
        else if (kind == "tile") _tile = value;
        else _name = value;
        // A colour picked is in use at once: out of grayscale (the number's or name's), onto a tile (the tile's).
        if (kind == "tile") _noTile = false;
        else _gray = false;
        Refresh();
        Changed?.Invoke(_number, _name, _tile);
    }

    private void Heat_Click(object sender, RoutedEventArgs e) => Pick("number", TrayColors.Heat);

    /// <summary>The number's Grayscale: picked, the reading in gray; picked again, back in its colours.</summary>
    private void Gray_Click(object sender, RoutedEventArgs e)
    {
        _gray = !_gray;
        Refresh();
        GrayPicked?.Invoke(_gray);
    }

    private void Default_Click(object sender, RoutedEventArgs e)
    {
        // One colour alone: only its own back to RigSight's, grayscale left as it is (tester 2026-12-07).
        if (_part is "number" or "name")
        {
            if (_part == "number") _number = null;
            else _name = null;
            _customFor = null;
            Refresh();
            Changed?.Invoke(_number, _name, _tile);
            return;
        }
        _number = null;
        _name = null;
        _tile = null;
        _customFor = null;
        Refresh();
        Changed?.Invoke(null, null, null);
    }

    private void Use_Click(object sender, RoutedEventArgs e)
    {
        if (_customFor is not { } kind) return;
        string hex = HexOf(_hue, _sat, _val);
        // Kept with the others made for this row, the newest last (one made before stays where it is).
        var customs = CustomsOf(kind);
        if (customs.All(c => !Same(c, hex)) && _quick.All(p => !Same(p.Hex, hex)))
        {
            customs.Add(hex);
            CustomMade?.Invoke(kind, hex);
        }
        Pick(kind, hex);
    }

    // ── The custom colour: a square for saturation (across) and brightness (down), a bar for the hue ──

    private void Square_Down(object sender, MouseButtonEventArgs e)
    {
        ((UIElement)sender).CaptureMouse();
        SquareAt(e.GetPosition(Square));
    }

    private void Square_Move(object sender, MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && ((UIElement)sender).IsMouseCaptured) SquareAt(e.GetPosition(Square));
    }

    private void Hue_Down(object sender, MouseButtonEventArgs e)
    {
        ((UIElement)sender).CaptureMouse();
        HueAt(e.GetPosition(HueBar));
    }

    private void Hue_Move(object sender, MouseEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed && ((UIElement)sender).IsMouseCaptured) HueAt(e.GetPosition(HueBar));
    }

    private void Drag_Up(object sender, MouseButtonEventArgs e) => ((UIElement)sender).ReleaseMouseCapture();

    private void SquareAt(Point p)
    {
        _sat = Math.Clamp(p.X / Math.Max(1, Square.ActualWidth), 0, 1);
        _val = 1 - Math.Clamp(p.Y / Math.Max(1, Square.ActualHeight), 0, 1);
        ShowCustom();
    }

    private void HueAt(Point p)
    {
        _hue = Math.Clamp(p.X / Math.Max(1, HueBar.ActualWidth), 0, 0.9999) * 360;
        ShowCustom();
    }

    private void SetFrom(string hex)
    {
        var c = ColorOf(hex);
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = d == 0 ? 0 : max == r ? 60 * (((g - b) / d) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        _hue = (h + 360) % 360;
        _sat = max == 0 ? 0 : d / max;
        _val = max;
        ShowCustom();
    }

    /// <summary>The square, knobs, preview and code for the colour being made (the code left alone while it's typed in).</summary>
    private void ShowCustom()
    {
        SquareHue.Fill = new SolidColorBrush(ColorOf(HexOf(_hue, 1, 1)));
        // Laid out only once the panel shows: placed again then.
        if (Square.ActualWidth <= 0)
        {
            Dispatcher.BeginInvoke(new Action(ShowCustom), System.Windows.Threading.DispatcherPriority.Loaded);
            return;
        }
        Canvas.SetLeft(SquareKnob, _sat * Square.ActualWidth - 7);
        Canvas.SetTop(SquareKnob, (1 - _val) * Square.ActualHeight - 7);
        Canvas.SetLeft(HueKnob, _hue / 360 * HueBar.ActualWidth - 7);
        string hex = HexOf(_hue, _sat, _val);
        Preview.Background = new SolidColorBrush(ColorOf(hex));
        if (!_typing)
        {
            Code.Text = hex;
            CodeBox.BorderBrush = Brushes.Transparent;
        }
    }

    private void Code_Changed(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || _customFor is null) return;
        bool ok = TrayColors.Parse(Code.Text) is not null;
        CodeBox.BorderBrush = ok || Code.Text.Trim().Length <= 1 ? Brushes.Transparent : (Brush)FindResource("HotBrush");
        if (!ok) return;
        _typing = true;
        SetFrom(Code.Text.Trim().StartsWith('#') ? Code.Text.Trim() : "#" + Code.Text.Trim());
        _typing = false;
    }

    private void Code_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && TrayColors.Parse(Code.Text) is not null) Use_Click(sender, e);
    }

    // ── Colours ──

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    internal static Color ColorOf(string hex) => TrayColors.Parse(hex) is { } c ? Color.FromRgb(c.R, c.G, c.B) : Colors.Gray;

    private static bool Dark(Color c) => (c.R * 299 + c.G * 587 + c.B * 114) / 1000 < 140;

    private static string HexOf(double h, double s, double v)
    {
        double F(double n)
        {
            double k = (n + h / 60) % 6;
            return v - v * s * Math.Max(0, Math.Min(k, Math.Min(4 - k, 1)));
        }
        return TrayColors.Hex((byte)Math.Round(F(5) * 255), (byte)Math.Round(F(3) * 255), (byte)Math.Round(F(1) * 255));
    }
}
