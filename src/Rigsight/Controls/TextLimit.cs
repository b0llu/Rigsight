using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Rigsight.Controls;

/// <summary>
/// A text box that stops at so many characters as a person counts them (an emoji is one, which TextBox.MaxLength counts as
/// two or more): what would go over isn't typed, and a paste is cut to what fits. Set <c>ctl:TextLimit.Characters</c>.
/// </summary>
public static class TextLimit
{
    public static readonly DependencyProperty CharactersProperty = DependencyProperty.RegisterAttached(
        "Characters", typeof(int), typeof(TextLimit), new PropertyMetadata(0, (d, e) =>
        {
            if (d is not TextBox box || (int)e.OldValue > 0 == (int)e.NewValue > 0) return;
            if ((int)e.NewValue > 0)
            {
                box.PreviewTextInput += OnTyped;
                DataObject.AddPastingHandler(box, OnPasted);
            }
            else
            {
                box.PreviewTextInput -= OnTyped;
                DataObject.RemovePastingHandler(box, OnPasted);
            }
        }));
    public static int GetCharacters(DependencyObject d) => (int)d.GetValue(CharactersProperty);
    public static void SetCharacters(DependencyObject d, int value) => d.SetValue(CharactersProperty, value);

    /// <summary>As much of <paramref name="added"/> as fits in place of the selection, so the whole text stays within <paramref name="most"/> characters.</summary>
    internal static string Fits(string text, int from, int selected, string added, int most)
    {
        string before = text[..from], after = text[(from + selected)..];
        var parts = new StringInfo(added);
        for (int n = parts.LengthInTextElements; n > 0; n--)
        {
            string some = parts.SubstringByTextElements(0, n);
            if (new StringInfo(before + some + after).LengthInTextElements <= most) return some;
        }
        return "";
    }

    private static void OnTyped(object sender, TextCompositionEventArgs e)
    {
        var box = (TextBox)sender;
        if (e.Text.Length > 0 && Fits(box.Text, box.SelectionStart, box.SelectionLength, e.Text, GetCharacters(box)) != e.Text) e.Handled = true;
    }

    private static void OnPasted(object sender, DataObjectPastingEventArgs e)
    {
        var box = (TextBox)sender;
        if (e.DataObject.GetData(DataFormats.UnicodeText) is not string text) return;
        // A label is one line.
        string some = Fits(box.Text, box.SelectionStart, box.SelectionLength, text.ReplaceLineEndings(" ").Trim(), GetCharacters(box));
        if (some.Length == 0) e.CancelCommand();
        else if (some != text) e.DataObject = new DataObject(DataFormats.UnicodeText, some);
    }
}
