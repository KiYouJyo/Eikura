using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.Text;

namespace Eizo.PlaybackSupport;

internal sealed class SubtitleTextBlockRenderer
{
    private SubtitleDocument? _lastDocument;
    private IReadOnlyList<SubtitleCue>? _lastCues;
    private double _lastSurfaceHeight = double.NaN;
    private double _lastBaseFontSize = double.NaN;
    private bool _lastHasSubtitle;

    internal void Invalidate()
    {
        _lastDocument = null;
        _lastCues = null;
        _lastSurfaceHeight = double.NaN;
        _lastBaseFontSize = double.NaN;
        _lastHasSubtitle = false;
    }

    internal bool Render(
        TextBlock textBlock,
        SubtitleDocument? document,
        TimeSpan position,
        double surfaceHeight)
    {
        ArgumentNullException.ThrowIfNull(textBlock);

        var cues = document?.GetCues(position) ?? Array.Empty<SubtitleCue>();
        if (IsSameCueSet(document, cues, surfaceHeight, textBlock.FontSize))
            return _lastHasSubtitle;

        _lastDocument = document;
        _lastCues = cues;
        _lastSurfaceHeight = surfaceHeight;
        _lastBaseFontSize = textBlock.FontSize;

        textBlock.Inlines.Clear();
        if (document is null || cues.Count == 0)
        {
            textBlock.TextAlignment = Microsoft.UI.Xaml.TextAlignment.Center;
            _lastHasSubtitle = false;
            return false;
        }

        textBlock.TextAlignment = cues[0].Alignment switch
        {
            SubtitleTextAlignment.Left => Microsoft.UI.Xaml.TextAlignment.Left,
            SubtitleTextAlignment.Right => Microsoft.UI.Xaml.TextAlignment.Right,
            _ => Microsoft.UI.Xaml.TextAlignment.Center
        };

        for (var cueIndex = 0; cueIndex < cues.Count; cueIndex++)
        {
            if (cueIndex > 0)
                textBlock.Inlines.Add(new LineBreak());

            foreach (var run in cues[cueIndex].Runs)
            {
                AppendRun(
                    textBlock,
                    run,
                    document,
                    surfaceHeight);
            }
        }

        _lastHasSubtitle = textBlock.Inlines.Count > 0;
        return _lastHasSubtitle;
    }

    private bool IsSameCueSet(
        SubtitleDocument? document,
        IReadOnlyList<SubtitleCue> cues,
        double surfaceHeight,
        double baseFontSize)
    {
        if (!ReferenceEquals(_lastDocument, document) ||
            !_lastSurfaceHeight.Equals(surfaceHeight) ||
            !_lastBaseFontSize.Equals(baseFontSize) ||
            _lastCues is null ||
            _lastCues.Count != cues.Count)
        {
            return false;
        }

        for (var index = 0; index < cues.Count; index++)
        {
            if (!ReferenceEquals(_lastCues[index], cues[index]))
                return false;
        }

        return true;
    }

    private static void AppendRun(
        TextBlock textBlock,
        SubtitleTextRun source,
        SubtitleDocument document,
        double surfaceHeight)
    {
        var normalized = source.Text
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');
        var lines = normalized.Split('\n');

        for (var index = 0; index < lines.Length; index++)
        {
            if (index > 0)
                textBlock.Inlines.Add(new LineBreak());

            if (lines[index].Length == 0)
                continue;

            var run = new Run
            {
                Text = lines[index]
            };

            ApplyStyle(
                run,
                source.Style,
                textBlock.FontSize,
                document.PlayResY,
                surfaceHeight);

            textBlock.Inlines.Add(run);
        }
    }

    private static void ApplyStyle(
        Run run,
        SubtitleTextStyle? style,
        double baseFontSize,
        double? playResY,
        double surfaceHeight)
    {
        if (style is null)
            return;

        if (!string.IsNullOrWhiteSpace(style.FontFamily))
        {
            try
            {
                run.FontFamily = new FontFamily(style.FontFamily);
            }
            catch (ArgumentException)
            {
                // A missing font should fall back to the player's default font.
            }
        }

        if (style.FontSize is double fontSize && fontSize > 0d)
        {
            var renderedSize = fontSize;
            if (style.ScaleFontSizeWithScriptResolution)
            {
                renderedSize = playResY is double resolution &&
                               resolution > 0d &&
                               surfaceHeight > 0d
                    ? fontSize * surfaceHeight / resolution
                    : baseFontSize * fontSize / 36d;
            }

            var maximumSize = Math.Max(
                8d,
                Math.Min(96d, surfaceHeight > 0d ? surfaceHeight * 0.18d : 96d));
            if (double.IsFinite(renderedSize))
                run.FontSize = Math.Clamp(renderedSize, 8d, maximumSize);
        }

        if (style.ForegroundArgb is uint argb)
        {
            run.Foreground = new SolidColorBrush(
                Color.FromArgb(
                    (byte)(argb >> 24),
                    (byte)(argb >> 16),
                    (byte)(argb >> 8),
                    (byte)argb));
        }

        if (style.Bold is bool bold)
        {
            run.FontWeight = bold
                ? Microsoft.UI.Text.FontWeights.Bold
                : Microsoft.UI.Text.FontWeights.Normal;
        }

        if (style.Italic is bool italic)
        {
            run.FontStyle = italic
                ? FontStyle.Italic
                : FontStyle.Normal;
        }

        if (style.Underline is not null ||
            style.Strikeout is not null)
        {
            var decorations = TextDecorations.None;
            if (style.Underline == true)
                decorations |= TextDecorations.Underline;
            if (style.Strikeout == true)
                decorations |= TextDecorations.Strikethrough;
            run.TextDecorations = decorations;
        }
    }
}
