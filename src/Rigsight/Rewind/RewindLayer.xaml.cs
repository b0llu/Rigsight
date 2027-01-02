using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Rigsight.Core.Rewind;
using Rigsight.Services;

namespace Rigsight.Rewind;

/// <summary>
/// Rewind over the window: its scenes (<see cref="RewindStage"/>), its cards as the full figures, and Share. Everything
/// is let go when the layer closes, so a closed rewind holds no pictures.
/// </summary>
public partial class RewindLayer : UserControl
{
    private RewindViewModel? _vm;

    public RewindLayer()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (_vm is not null) { _vm.PropertyChanged -= OnChanged; _vm.LookChanged -= DrawShare; }
            _vm = e.NewValue as RewindViewModel;
            if (_vm is not null) { _vm.PropertyChanged += OnChanged; _vm.LookChanged += DrawShare; }
        };
        PreviewKeyDown += OnKey;
        PreviewBox.SizeChanged += (_, _) => DrawPreview();
        Stage.Frame += Stage_Frame;
        // The card's corners: a border's radius doesn't clip the picture inside it.
        RewindPainter.Round(CardHost, 20);
        RewindPainter.Round(PeekPrev, 16);
        RewindPainter.Round(PeekNext, 16);
        RewindPainter.Round(PreviewHost, 10);
    }

    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_vm is null) return;
        switch (e.PropertyName)
        {
            case nameof(RewindViewModel.Show):
                if (_vm.Show is { } show) Stage.Open(show, _vm.Scene); else { Stage.Close(); RewindPosterArt.LetGo(); }
                DrawProgress();
                TakeKeys();
                break;
            case nameof(RewindViewModel.Scene):
                if (_vm.Show is not null) Stage.Go(_vm.Scene);
                DrawProgress();
                break;
            case nameof(RewindViewModel.IsWatching):
                if (!_vm.IsWatching) { CardHost.Child = null; PeekPrev.Child = null; PeekNext.Child = null; Thumbs.Children.Clear(); }
                else DrawCard();
                TakeKeys();
                break;
            case nameof(RewindViewModel.Index):
            case nameof(RewindViewModel.Cards):
            case nameof(RewindViewModel.Watched):
                DrawCard();
                break;
            case nameof(RewindViewModel.IsSharing):
                if (_vm.IsSharing) DrawShare(); else { PreviewHost.Child = null; DrawCard(); }
                break;
            case nameof(RewindViewModel.Previewed):
                DrawPreview();
                break;
        }
    }

    /// <summary>The keys go to the rewind, whatever had them before it opened.</summary>
    private void TakeKeys() => Dispatcher.BeginInvoke(() => Focus(), System.Windows.Threading.DispatcherPriority.Input);

    // ── The scenes ───────────────────────────────────────────────────────

    /// <summary>A press goes on, except in the middle of a race: there it shows the result first.</summary>
    private void GoOn()
    {
        if (_vm is not { IsPlaying: true }) return;
        if (!Stage.FinishFirst()) _vm.NextSceneCommand.Execute(null);
    }

    private void Stage_Click(object sender, MouseButtonEventArgs e)
    {
        if (_vm is { IsRevealing: false }) GoOn();
        Focus();
    }

    private void Next_Click(object sender, RoutedEventArgs e) => GoOn();

    /// <summary>A short line for each scene after the opening, full up to this one.</summary>
    private void DrawProgress()
    {
        Progress.Children.Clear();
        int n = (_vm?.SceneCount ?? 0) - 1;
        if (n < 1) return;
        double wide = Math.Min(80, (1090 - (n - 1) * 6.0) / n);
        for (int i = 0; i < n; i++)
            Progress.Children.Add(new Border { Width = wide, Height = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 0, 6, 0), Background = Ink.Brush(i < _vm!.Scene ? Colors.White : Color.FromArgb(0x38, 255, 255, 255)) });
    }

    /// <summary>The opening's and the ending's buttons come in with their scene's words.</summary>
    private void Stage_Frame()
    {
        double t = Stage.Now;
        OpeningButtons.Opacity = Ink.Out((t - 1900) / 600);
        EndingButtons.Opacity = Ink.Out((t - 1800) / 600);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (_vm is null) return;
        if (_vm.IsSharing)
        {
            if (e.Key == Key.Escape) { _vm.CloseShareCommand.Execute(null); e.Handled = true; }
            return;
        }
        if (_vm.IsWatching)
        {
            if (e.Key is Key.Right or Key.Space) { _vm.NextCommand.Execute(null); e.Handled = true; }
            else if (e.Key == Key.Left) { _vm.PreviousCommand.Execute(null); e.Handled = true; }
            else if (e.Key == Key.Escape) { _vm.CloseFiguresCommand.Execute(null); e.Handled = true; }
        }
        else if (_vm.IsPlaying)
        {
            // Space on a button reached with Tab presses that button.
            if (e.Key == Key.Space && Keyboard.FocusedElement is Button) return;
            if (e.Key is Key.Right or Key.Space) { GoOn(); e.Handled = true; }
            else if (e.Key == Key.Left) { _vm.PreviousSceneCommand.Execute(null); e.Handled = true; }
            else if (e.Key == Key.Escape) { _vm.CloseCommand.Execute(null); e.Handled = true; }
        }
    }

    private RewindLook ViewLook => _vm!.Own;

    /// <summary>The card being watched, as RigSight shows it (wide, the app's look), with the progress and the end's thumbnails.</summary>
    private void DrawCard()
    {
        try { DrawCardNow(); }
        catch (Exception ex) { Core.Log.Error("rewind", ex); } // a card that can't be drawn mustn't leave the screen half drawn unseen
    }

    private void DrawCardNow()
    {
        if (_vm?.Watched is not { } f || !_vm.IsWatching) return;
        var cards = _vm.Cards;
        FrameworkElement Tall(int k, double w, double h) => new Viewbox
        {
            Stretch = Stretch.Fill, Width = w, Height = h,
            Child = RewindPainter.Card(cards[k], f, k, cards.Count, "story", ViewLook, 1080, 1920),
        };
        PeekPrev.Child = _vm.Index > 0 && _vm.Index - 1 < cards.Count ? Tall(_vm.Index - 1, 200, 356) : null;
        PeekNext.Child = _vm.Index + 1 < cards.Count ? Tall(_vm.Index + 1, 200, 356) : null;
        if (_vm.Current is not null)
        {
            var face = RewindPainter.Card(cards[_vm.Index], f, _vm.Index, cards.Count, "story", ViewLook, 1080, 1920);
            // The pieces start hidden and rise in, set before the card is shown: started after it, the whole card
            // flashed in place first (a picture made for Share stays still).
            RewindPainter.Animate(face);
            CardHost.Child = new Viewbox { Stretch = Stretch.Fill, Child = face };
        }
        else
        {
            CardHost.Child = null;
            Thumbs.Children.Clear();
            for (int k = 0; k < cards.Count; k++)
                Thumbs.Children.Add(new Border { Width = 52, Height = 92, CornerRadius = new CornerRadius(6), ClipToBounds = true, Margin = new Thickness(4), Child = Tall(k, 52, 92) });
        }
    }

    private void PeekPrev_Click(object sender, MouseButtonEventArgs e) => _vm?.PreviousCommand.Execute(null);

    private void Card_Click(object sender, MouseButtonEventArgs e) => _vm?.NextCommand.Execute(null);

    private void ShareBackdrop_MouseDown(object sender, MouseButtonEventArgs e) => _vm?.CloseShareCommand.Execute(null);

    // ── Share ────────────────────────────────────────────────────────────

    private void DrawShare()
    {
        if (_vm is null || !_vm.IsSharing) return;
        DrawPreview();
        // The small pictures follow the shape: built again.
        var source = PickList.ItemsSource;
        PickList.ItemsSource = null;
        PickList.ItemsSource = source;
    }

    private void DrawPreview()
    {
        if (_vm is null || !_vm.IsSharing || _vm.Previewed is not { } p || _vm.Watched is not { } f) { PreviewHost.Child = null; return; }
        var (w, h) = RewindPainter.Sizes[_vm.Shape];
        double room = Math.Max(100, PreviewBox.ActualHeight), across = Math.Max(100, PreviewBox.ActualWidth);
        double scale = Math.Min(room / h, across / w);
        PreviewFrame.Width = w * scale;
        PreviewFrame.Height = h * scale;
        PreviewHost.Child = p.Card is { } card
            ? new Viewbox { Stretch = Stretch.Fill, Child = RewindPainter.Card(card, f, p.Index, _vm.Cards.Count, _vm.Shape, _vm.Look, w, h) }
            : Poster(_vm.Shape);
    }

    /// <summary>The ending's picture, drawn at its full size and shown smaller.</summary>
    private Image Poster(string shape)
    {
        var image = new Image { Source = RewindPosterArt.Picture(_vm!.Show!, shape), Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        return image;
    }

    /// <summary>Anywhere on a row but its tick: that picture in the preview.</summary>
    private void PickRow_Click(object sender, MouseButtonEventArgs e)
    {
        for (var d = e.OriginalSource as DependencyObject; d is not null && d != sender; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is CheckBox) return;
        if (sender is FrameworkElement { Tag: SharePick p }) _vm?.PreviewCommand.Execute(p);
    }

    private void PickThumb_Loaded(object sender, RoutedEventArgs e)
    {
        if (_vm?.Watched is not { } f || sender is not Border box || box.Tag is not SharePick p) return;
        box.Child = p.Card is not { } card ? Poster("story") : new Viewbox { Stretch = Stretch.Fill, Child = RewindPainter.Card(card, f, p.Index, _vm.Cards.Count, "story", _vm.Look, 1080, 1920) };
    }
}
