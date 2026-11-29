using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Rigsight.Controls;

/// <summary>
/// A problem in separate parts, so a service's long reply isn't one block (the user, 2026-11-29): RigSight's line, then the
/// service's own words quieter under it, then its error code. The parts are the text's lines; one line shows as one line.
/// </summary>
public sealed class ProblemText : StackPanel
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(ProblemText),
        new PropertyMetadata("", (d, _) => ((ProblemText)d).Build()));
    public string? Text { get => (string?)GetValue(TextProperty); set => SetValue(TextProperty, value); }

    /// <summary>The first line's colour: warm in Settings, plain in a conversation (its triangle is warm already).</summary>
    public static readonly DependencyProperty HeadBrushProperty = DependencyProperty.Register(nameof(HeadBrush), typeof(Brush), typeof(ProblemText),
        new PropertyMetadata(null, (d, _) => ((ProblemText)d).Build()));
    public Brush? HeadBrush { get => (Brush?)GetValue(HeadBrushProperty); set => SetValue(HeadBrushProperty, value); }

    public static readonly DependencyProperty HeadSizeProperty = DependencyProperty.Register(nameof(HeadSize), typeof(double), typeof(ProblemText),
        new PropertyMetadata(TextSize.Body, (d, _) => ((ProblemText)d).Build()));
    public double HeadSize { get => (double)GetValue(HeadSizeProperty); set => SetValue(HeadSizeProperty, value); }

    private void Build()
    {
        Children.Clear();
        string[] lines = (Text ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = 0; i < lines.Length; i++)
        {
            var line = new TextBlock { Text = lines[i], TextWrapping = TextWrapping.Wrap };
            if (i == 0)
            {
                line.FontSize = HeadSize;
                if (HeadBrush is { } head) line.Foreground = head;
            }
            else
            {
                // The words a step under the first line, the code smallest and closer to them.
                line.FontSize = i == 1 ? Math.Min(TextSize.Body, HeadSize) : TextSize.Small;
                line.Margin = new Thickness(0, i == 1 ? 10 : 8, 0, 0);
                line.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            }
            Children.Add(line);
        }
    }
}
