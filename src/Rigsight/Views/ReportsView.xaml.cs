using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Rigsight.ViewModels;

namespace Rigsight.Views;

public partial class ReportsView : UserControl
{
    /// <summary>The "Apps you used" box: about eight rows, then it scrolls.</summary>
    public const double AppsMaxHeight = 430;

    public ReportsView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is INotifyPropertyChanged old) old.PropertyChanged -= OnChanged;
            if (e.NewValue is INotifyPropertyChanged now) now.PropertyChanged += OnChanged;
        };
        // The hour pointed at in either graph lights the sessions that ran in it (1.24.0).
        ActiveBars.HoveredChanged += LightSessions;
        TempBars.HoveredChanged += LightSessions;
        DataArea.SizeChanged += (_, _) => PlaceRing();
        // A test copy showing every loader (RIGSIGHT_SHOW_LOADERS=1) shows the cover too, to judge it at leisure.
        if (Controls.Spinner.ShowAll) Loaded += (_, _) => ShowCover(true);
    }

    /// <summary>The period picker beside the title while the whole header fits on one line, else on a row of its own.</summary>
    private void Head_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        double whole = 0;
        foreach (var part in new FrameworkElement[] { HeadTitle, HeadAsk, HeadPeriod, HeadExport })
        {
            part.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            whole += part.DesiredSize.Width;
        }
        // Measured with the margin it has now: none beside the title, 14 above it on its own row, so the width is the same.
        bool below = whole + 12 > Head.ActualWidth;
        Grid.SetRow(HeadPeriod, below ? 2 : 0);
        Grid.SetColumn(HeadPeriod, below ? 0 : 2);
        Grid.SetColumnSpan(HeadPeriod, below ? 4 : 1);
        HeadPeriod.HorizontalAlignment = below ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        HeadPeriod.Margin = new Thickness(0, below ? 14 : 0, 0, 0);
    }

    /// <summary>"What stands out" fits its lines to its card: "+2 more" goes under the last one shown, and says how many weren't.</summary>
    private void Insights_Loaded(object sender, RoutedEventArgs e)
    {
        var rows = (Controls.FitRows)sender;
        rows.Fitted -= PlaceMore;
        rows.Fitted += PlaceMore;
        _standsOut = rows;
        ShowAllWhenStacked();
        PlaceMore(rows);
    }

    private Controls.FitRows? _standsOut;

    private void TopPair_SizeChanged(object sender, SizeChangedEventArgs e) => ShowAllWhenStacked();

    /// <summary>Under Where the time went (a narrow page) there is no card beside it to end with, so it lists everything.</summary>
    private void ShowAllWhenStacked()
    {
        if (_standsOut is not { } rows) return;
        int least = TopPair.Stacks(TopPair.ActualWidth) ? int.MaxValue - 1 : LeastBeside;
        if (rows.Least == least) return;
        rows.Least = least;
        rows.InvalidateMeasure();
    }

    /// <summary>The fewest lines of What stands out beside Where the time went, whatever that card's height.</summary>
    private const int LeastBeside = 5;

    private void PlaceMore(Controls.FitRows rows)
    {
        // Beside the rows' text (past their icons), in the room kept for it: moved, not laid out, so it never asks for height.
        MoreInsights.RenderTransform = new System.Windows.Media.TranslateTransform(44, Math.Round(Insights.Margin.Top + rows.Bottom + 8));
        if (DataContext is ReportsViewModel vm) vm.InsightsFit = rows.Shown;
    }

    /// <summary>Which of the longest sessions ran in the column pointed at (none: no column).</summary>
    private void LightSessions()
    {
        int at = ActiveBars.Hovered >= 0 ? ActiveBars.Hovered : TempBars.Hovered;
        var days = ActiveBars.Days;
        (DateTime From, DateTime To)? lit = days is { Count: > 1 } && at >= 0 && at < days.Count ? (days[at].Day, at + 1 < days.Count ? days[at + 1].Day : days[at].Day + (days[1].Day - days[0].Day)) : null;
        for (int i = 0; i < Sessions.Items.Count; i++)
        {
            if (Sessions.ItemContainerGenerator.ContainerFromIndex(i) is not ContentPresenter { ContentTemplate: { } template } row || template.FindName("Lit", row) is not UIElement border) continue;
            bool on = lit is { } span && Sessions.Items[i] is Core.Reports.SessionInfo s && s.Start < span.To && s.End > span.From;
            border.Visibility = on ? Visibility.Visible : Visibility.Hidden;
        }
    }

    /// <summary>How dark the cover goes over the figures while another period is read.</summary>
    internal const double CoverOpacity = 0.72;

    /// <summary>
    /// Another period is being read (past a moment, see <see cref="ReportsViewModel.Covered"/>): the figures go under a
    /// dark cover, fading in quickly, with the big ring over them; when it's read, both go at once and the new figures
    /// move in under where they were.
    /// </summary>
    private void ShowCover(bool on)
    {
        Cover.Visibility = RingLayer.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        Cover.BeginAnimation(OpacityProperty, on && SystemParameters.ClientAreaAnimation
            ? new DoubleAnimation(0, CoverOpacity, TimeSpan.FromMilliseconds(150)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } }
            : null);
        Cover.Opacity = on ? CoverOpacity : 0;
        if (on) PlaceRing();
    }

    /// <summary>The ring in the middle of what's in view of the figures, wherever the page is scrolled to.</summary>
    private void PlaceRing()
    {
        if (RingLayer.Visibility != Visibility.Visible || DataArea.ActualHeight <= 0) return;
        double top = DataArea.TranslatePoint(new Point(0, 0), PageScroll).Y;
        double visibleFrom = Math.Max(0, -top), visibleTo = Math.Min(DataArea.ActualHeight, PageScroll.ViewportHeight - top);
        double mid = visibleTo > visibleFrom ? (visibleFrom + visibleTo) / 2 : DataArea.ActualHeight / 2;
        Canvas.SetLeft(PageRing, (DataArea.ActualWidth - Controls.Spinner.PageSize) / 2);
        Canvas.SetTop(PageRing, Math.Clamp(mid, 40, Math.Max(40, DataArea.ActualHeight - 40)) - Controls.Spinner.PageSize / 2);
    }

    private void PageScroll_ScrollChanged(object sender, ScrollChangedEventArgs e) => PlaceRing();

    // Opened from Home's "hotter than usual": once the week's card is there, it's brought into view (laid out first).
    private void OnChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ReportsViewModel.Covered) && sender is ReportsViewModel covered)
        {
            if (!Controls.Spinner.ShowAll) ShowCover(covered.Covered);
            return;
        }
        if (e.PropertyName != nameof(ReportsViewModel.UsualRows) || sender is not ReportsViewModel { WantUsual: true } vm) return;
        // A period with no card: nothing to bring into view, and nothing to jump to later.
        if (!vm.HasUsual)
        {
            if (!vm.IsLoading) vm.WantUsual = false;
            return;
        }
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            if (!vm.WantUsual) return;
            vm.WantUsual = false;
            UsualCard.BringIntoView(new Rect(0, 0, UsualCard.ActualWidth, Math.Min(UsualCard.ActualHeight + 40, 600)));
        });
    }
}
