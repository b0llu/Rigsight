using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Rigsight.Core.Settings;
using Rigsight.ViewModels;

namespace Rigsight.Views;

public partial class CloseUpsView : UserControl
{
    public CloseUpsView()
    {
        InitializeComponent();
        // Changing a shortcut: the next keys pressed on the page are it (Esc cancels), as the Ask shortcut in Settings.
        PreviewKeyDown += (_, e) =>
        {
            if (Listening() is not { } row) return;
            e.Handled = true;
            // With Alt held, WPF reports the key as "System".
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { row.Cancel(); return; }
            if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.None) return;
            var mods = HotkeyModifiers.None;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) mods |= HotkeyModifiers.Ctrl;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) mods |= HotkeyModifiers.Alt;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) mods |= HotkeyModifiers.Shift;
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) mods |= HotkeyModifiers.Win;
            row.Record(KeyInterop.VirtualKeyFromKey(key), mods);
        };
        // Clicking elsewhere (or leaving the window) stops listening, leaving the shortcut as it was.
        IsKeyboardFocusWithinChanged += (_, e) =>
        {
            if (e.NewValue is false) Listening()?.Cancel();
        };
    }

    private CloseUpShortcut? Listening() => DataContext is CloseUpsViewModel vm
        ? vm.StartShortcut.IsListening ? vm.StartShortcut : vm.MarkShortcut.IsListening ? vm.MarkShortcut : null
        : null;

    /// <summary>Keys are read by the page while listening: the Change button holds the focus meanwhile, and the other row stops listening.</summary>
    private void ShortcutChange_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button change) return;
        if (DataContext is CloseUpsViewModel vm && change.DataContext is CloseUpShortcut row)
            (row == vm.StartShortcut ? vm.MarkShortcut : vm.StartShortcut).Cancel();
        change.Focusable = true;
        change.FocusVisualStyle = null;
        change.Focus();
    }
}
