using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Rigsight.ViewModels;

namespace Rigsight.Controls;

/// <summary>
/// The top of a page made of tabs (Crashes &amp; Changes, CPU &amp; GPU, On screen): its title, the tab's own buttons on the
/// right (the content, a DockPanel of them) and the tabs under it, as Settings' tabs. Each tab's view has one at its top,
/// so every tab starts at the same place and an opened crash or the widget editor is a page without it. The window says
/// which page's tabs they are (<see cref="TabsProperty"/>); without it (a view on its own) it's a plain title and subtitle.
/// </summary>
public sealed class PageHeader : ContentControl
{
    /// <summary>The page's tabs, set on the tab's view and inherited by its header.</summary>
    public static readonly DependencyProperty TabsProperty = DependencyProperty.RegisterAttached(
        "Tabs", typeof(PageTabsViewModel), typeof(PageHeader), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    public static PageTabsViewModel? GetTabs(DependencyObject d) => (PageTabsViewModel?)d.GetValue(TabsProperty);
    public static void SetTabs(DependencyObject d, PageTabsViewModel? value) => d.SetValue(TabsProperty, value);

    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(PageHeader), new PropertyMetadata(""));
    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(PageHeader), new PropertyMetadata(""));
    public static readonly DependencyProperty KeepSubtitleProperty = DependencyProperty.Register(nameof(KeepSubtitle), typeof(bool), typeof(PageHeader), new PropertyMetadata(false));
    public static readonly DependencyProperty NoteProperty = DependencyProperty.Register(nameof(Note), typeof(string), typeof(PageHeader), new PropertyMetadata(""));

    /// <summary>The tab's own title, for a view shown on its own.</summary>
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }

    /// <summary>The line under the title. With the tabs shown it's on the tab's hover instead, unless <see cref="KeepSubtitle"/>.</summary>
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }

    /// <summary>The line says what this tab shows right now (the CPU's name and cores): it stays under the title.</summary>
    public bool KeepSubtitle { get => (bool)GetValue(KeepSubtitleProperty); set => SetValue(KeepSubtitleProperty, value); }

    /// <summary>A small fact at the right end of the tabs' row (how many changes since when).</summary>
    public string Note { get => (string)GetValue(NoteProperty); set => SetValue(NoteProperty, value); }

    public PageHeader()
    {
        Focusable = false;
        IsTabStop = false;
        Loaded += (_, _) => TakeFocus();
        // A tab picked by the keyboard opens another view: the keyboard goes on from that tab there, not from nowhere.
        AddHandler(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is RadioButton { DataContext: PageTab } && GetTabs(this) is { } tabs)
                tabs.TakeFocus = InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        }), handledEventsToo: true);
    }

    private void TakeFocus()
    {
        if (GetTabs(this) is not { TakeFocus: true } tabs) return;
        tabs.TakeFocus = false;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => Find(this)?.Focus());
    }

    private static RadioButton? Find(DependencyObject from)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is RadioButton { DataContext: PageTab { IsSelected: true } } tab) return tab;
            if (Find(child) is { } deeper) return deeper;
        }
        return null;
    }
}
