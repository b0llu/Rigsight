using System.Windows;
using System.Windows.Controls;
using Rigsight.ViewModels;

namespace Rigsight.Views;

public partial class HomeView : UserControl
{
    public HomeView()
    {
        InitializeComponent();
        // The live line under the date follows the readings only while the page is on screen.
        IsVisibleChanged += (_, _) => Shown();
        DataContextChanged += (_, _) => Shown();
    }

    private void Shown()
    {
        if (DataContext is HomeViewModel home) home.IsShown = IsVisible;
    }

    /// <summary>A part's hover is built as it opens, and moves with the readings while it's up.</summary>
    private void Part_TipOpening(object sender, ToolTipEventArgs e) => Tip((sender as FrameworkElement)?.Tag as string);
    private void Part_TipClosing(object sender, ToolTipEventArgs e) => Tip(null);

    private void Tip(string? part)
    {
        if (DataContext is HomeViewModel home) home.OpenTip(part);
    }

    /// <summary>The pointer or keyboard reached the Your usual link: read it ahead, so the panel opens with its lines.</summary>
    private void UsualLink_Near(object sender, RoutedEventArgs e) => (DataContext as HomeViewModel)?.PrefetchUsual?.Invoke();

    private void OpenRecap_Click(object sender, RoutedEventArgs e)
    {
        if (Window.GetWindow(this)?.DataContext is ShellViewModel shell && DataContext is HomeViewModel home)
            shell.Navigate("reports", home.RecapArg);
    }
}
