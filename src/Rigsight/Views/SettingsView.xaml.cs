using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Rigsight.Core.Settings;
using Rigsight.Controls;
using Rigsight.ViewModels;

namespace Rigsight.Views;

public partial class SettingsView : UserControl
{
    public SettingsView()
    {
        InitializeComponent();
        // Each time Settings is opened (the page is kept between visits), and when something new needs a look while it's
        // open: go straight to that section.
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) ScrollToAttention(); };
        // The key boxes' view model outlives the page (a theme change builds a new one): signed up while the page is
        // shown and off again as it leaves, or every old Settings page stays in memory (MemoryLeakTests).
        AiSettingsViewModel? keys = null;
        Loaded += (_, _) =>
        {
            if (keys is not null) { keys.PasteCleared -= OnPasteCleared; keys.ModelCardWanted -= OnModelCardWanted; }
            keys = (DataContext as SettingsViewModel)?.Ai;
            if (keys is not null) { keys.PasteCleared += OnPasteCleared; keys.ModelCardWanted += OnModelCardWanted; }
        };
        Unloaded += (_, _) =>
        {
            if (keys is not null) { keys.PasteCleared -= OnPasteCleared; keys.ModelCardWanted -= OnModelCardWanted; }
            keys = null;
        };
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is INotifyPropertyChanged old) old.PropertyChanged -= OnViewModelChanged;
            if (e.NewValue is INotifyPropertyChanged now) now.PropertyChanged += OnViewModelChanged;
        };
        // Setting the Ask shortcut: the next keys pressed on the page are it (Esc cancels), as on the Overlay page.
        PreviewKeyDown += (_, e) =>
        {
            if (DataContext is not SettingsViewModel { Ai: { IsRecordingShortcut: true } ai }) return;
            e.Handled = true;
            // With Alt held, WPF reports the key as "System".
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { ai.CancelShortcut(); return; }
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None) return;
            var mods = HotkeyModifiers.None;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= HotkeyModifiers.Ctrl;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= HotkeyModifiers.Alt;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= HotkeyModifiers.Shift;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= HotkeyModifiers.Win;
            ai.RecordShortcut(KeyInterop.VirtualKeyFromKey(key), mods);
        };
        // Clicking elsewhere (or leaving the window) stops listening.
        IsKeyboardFocusWithinChanged += (_, e) =>
        {
            if (e.NewValue is false && DataContext is SettingsViewModel { Ai: { IsRecordingShortcut: true } ai }) ai.CancelShortcut();
        };
    }

    /// <summary>Keys are read by the page while listening for the Ask shortcut: the Set button holds the focus meanwhile.</summary>
    private void ShortcutSet_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button set) return;
        set.Focusable = true;
        set.FocusVisualStyle = null;
        set.Focus();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.AttentionSection) && IsVisible) ScrollToAttention();
    }

    private void ScrollToAttention()
    {
        if (DataContext is not SettingsViewModel { AttentionSection: { } section } vm) return;
        // The section is a tab of its own, or sits on one: show that tab first.
        vm.Tab = section;
        // After layout, so the section's position is known.
        Dispatcher.BeginInvoke(() => Attention.ScrollTo(Scroller, section), DispatcherPriority.Loaded);
    }

    /// <summary>Settings › Ask RigSight → Your API key: what's pasted goes to the view model (a PasswordBox can't be bound).</summary>
    private void ApiKey_Changed(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is ViewModels.SettingsViewModel { Ai: { } ai } && sender is System.Windows.Controls.PasswordBox box && ai.ApiKey != box.Password) ai.ApiKey = box.Password;
    }

    /// <summary>A server's own key, beside its address.</summary>
    private void ServerKey_Changed(object sender, System.Windows.RoutedEventArgs e)
    {
        if (DataContext is ViewModels.SettingsViewModel { Ai: { } ai } && sender is System.Windows.Controls.PasswordBox box) ai.ServerKey = box.Password;
    }

    /// <summary>Show turned off again: the dots get what was typed in the shown box meanwhile.</summary>
    private void PasteShown_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (sender is System.Windows.Controls.TextBox t && Named("PasteBox") is PasswordBox paste && paste.Password != t.Text) paste.Password = t.Text;
    }

    /// <summary>A key saved or the box cancelled: both password boxes empty, as the view model's own text is.</summary>
    private void OnPasteCleared()
    {
        if (Named("PasteBox") is PasswordBox paste) paste.Password = "";
        if (Named("ServerKeyBox") is PasswordBox server) server.Password = "";
    }

    /// <summary>A key just added: the Model card scrolled into view once the page has laid out the new rows.</summary>
    private void OnModelCardWanted() => Dispatcher.BeginInvoke(() => Named("ModelCard")?.BringIntoView(), System.Windows.Threading.DispatcherPriority.Loaded);

    /// <summary>
    /// A named box on a tab. Each tab is built the first time it shows (the page's LazyTab), so its boxes are looked up
    /// in it, not kept as fields: null while that tab hasn't been opened yet.
    /// </summary>
    private FrameworkElement? Named(string name) => Find(Scroller, name);

    private static FrameworkElement? Find(DependencyObject from, string name)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            var child = VisualTreeHelper.GetChild(from, i);
            if (child is FrameworkElement { Name: var n } found && n == name) return found;
            if (Find(child, name) is { } deeper) return deeper;
        }
        return null;
    }
}
