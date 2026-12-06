using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Eizo.PlaybackSupport;

internal sealed record SubtitleTextStyle(
    string? FontFamily = null,
    double? FontSize = null,
    uint? ForegroundArgb = null,
    bool? Bold = null,
    bool? Italic = null,
    bool? Underline = null,
    bool? Strikeout = null,
    bool ScaleFontSizeWithScriptResolution = false);

internal sealed record SubtitleTextRun(
    string Text,
    SubtitleTextStyle? Style);

internal enum SubtitleTextAlignment
{
    Left,
    Center,
    Right
}

internal sealed record SubtitleCue(
    TimeSpan Start,
    TimeSpan End,
    string Text,
    IReadOnlyList<SubtitleTextRun> Runs,
    SubtitleTextAlignment Alignment = SubtitleTextAlignment.Center);

internal sealed class SubtitleDocument
{
    private readonly SubtitleCue[] _cues;
    private readonly TimeSpan _maximumDuration;

    internal SubtitleDocument(
        IEnumerable<SubtitleCue> cues,
        double? playResY = null)
    {
        _cues = cues
            .Where(static cue =>
                cue.End > cue.Start &&
                !string.IsNullOrWhiteSpace(cue.Text))
            .OrderBy(static cue => cue.Start)
            .ThenBy(static cue => cue.End)
            .ToArray();

        _maximumDuration = _cues.Length == 0
            ? TimeSpan.Zero
            : _cues.Max(static cue => cue.End - cue.Start);
        PlayResY = playResY is > 0d ? playResY : null;
    }

    internal IReadOnlyList<SubtitleCue> Cues => _cues;

    internal double? PlayResY { get; }

    internal IReadOnlyList<SubtitleCue> GetCues(TimeSpan position)
    {
        if (_cues.Length == 0 || position < TimeSpan.Zero)
            return Array.Empty<SubtitleCue>();

        var low = 0;
        var high = _cues.Length - 1;
        var lastStarted = -1;

        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            if (_cues[middle].Start <= position)
            {
                lastStarted = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        if (lastStarted < 0)
            return Array.Empty<SubtitleCue>();

        var matches = new List<SubtitleCue>();
        for (var index = lastStarted; index >= 0; index--)
        {
            var cue = _cues[index];
            if (_maximumDuration > TimeSpan.Zero &&
                position - cue.Start > _maximumDuration)
            {
                break;
            }

            if (cue.Start <= position && cue.End > position)
                matches.Add(cue);
        }

        matches.Reverse();
        return matches;
    }

    internal string? GetText(TimeSpan position)
    {
        var matches = GetCues(position);
        return matches.Count == 0
            ? null
            : string.Join(
                Environment.NewLine,
                matches.Select(static cue => cue.Text));
    }
}

internal static partial class SubtitleTextParser
{
    private static readonly string[] DefaultAssEventFormat =
    [
        "Layer",
        "Start",
        "End",
        "Style",
        "Name",
        "MarginL",
        "MarginR",
        "MarginV",
        "Effect",
        "Text"
    ];

    private static readonly string[] DefaultAssV4PlusStyleFormat =
    [
        "Name",
        "Fontname",
        "Fontsize",
        "PrimaryColour",
        "SecondaryColour",
        "OutlineColour",
        "BackColour",
        "Bold",
        "Italic",
        "Underline",
        "StrikeOut",
        "ScaleX",
        "ScaleY",
        "Spacing",
        "Angle",
        "BorderStyle",
        "Outline",
        "Shadow",
        "Alignment",
        "MarginL",
        "MarginR",
        "MarginV",
        "Encoding"
    ];

    private static readonly string[] DefaultAssV4StyleFormat =
    [
        "Name",
        "Fontname",
        "Fontsize",
        "PrimaryColour",
        "SecondaryColour",
        "TertiaryColour",
        "BackColour",
        "Bold",
        "Italic",
        "BorderStyle",
        "Outline",
        "Shadow",
        "Alignment",
        "MarginL",
        "MarginR",
        "MarginV",
        "AlphaLevel",
        "Encoding"
    ];

    internal static SubtitleDocument Parse(
        string extension,
        string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        var normalizedExtension = extension
            .Trim()
            .ToLowerInvariant();

        if (!normalizedExtension.StartsWith('.'))
            normalizedExtension = "." + normalizedExtension;

        return normalizedExtension switch
        {
            ".srt" => ParseTimedText(text, isWebVtt: false),
            ".vtt" => ParseTimedText(text, isWebVtt: true),
            ".ass" or ".ssa" => ParseAss(text),
            _ => new SubtitleDocument([]),
        };
    }

    private static SubtitleDocument ParseTimedText(
        string text,
        bool isWebVtt)
    {
        var normalized = NormalizeLines(text);
        if (isWebVtt && normalized.StartsWith(
                "WEBVTT",
                StringComparison.OrdinalIgnoreCase))
        {
            var firstNewLine = normalized.IndexOf('\n');
            normalized = firstNewLine >= 0
                ? normalized[(firstNewLine + 1)..]
                : string.Empty;
        }

        var blocks = BlankLineRegex()
            .Split(normalized)
            .Where(static block => !string.IsNullOrWhiteSpace(block));

        var cues = new List<SubtitleCue>();

        foreach (var block in blocks)
        {
            var lines = block
                .Split('\n')
                .Select(static line => line.TrimEnd())
                .ToArray();

            var timingIndex = Array.FindIndex(
                lines,
                static line => line.Contains("-->", StringComparison.Ordinal));

            if (timingIndex < 0)
                continue;

            var timing = lines[timingIndex].Split(
                "-->",
                2,
                StringSplitOptions.TrimEntries);

            if (timing.Length != 2 ||
                !TryParseTimestamp(timing[0], out var start))
            {
                continue;
            }

            var endToken = timing[1]
                .Split(
                    ' ',
                    StringSplitOptions.RemoveEmptyEntries |
                    StringSplitOptions.TrimEntries)
                .FirstOrDefault();

            if (endToken is null ||
                !TryParseTimestamp(endToken, out var end) ||
                end <= start)
            {
                continue;
            }

            var body = string.Join(
                Environment.NewLine,
                lines
                    .Skip(timingIndex + 1)
                    .Where(static line => !string.IsNullOrWhiteSpace(line)));

            var runs = ParseTimedTextRuns(body);
            var cueText = BuildText(runs);
            if (!string.IsNullOrWhiteSpace(cueText))
            {
                cues.Add(new SubtitleCue(
                    start,
                    end,
                    cueText,
                    runs));
            }
        }

        return new SubtitleDocument(cues);
    }

    private static SubtitleDocument ParseAss(string text)
    {
        var lines = NormalizeLines(text).Split('\n');
        var section = string.Empty;
        var eventFormat = DefaultAssEventFormat;
        var styleFormat = DefaultAssV4PlusStyleFormat;
        var styles = new Dictionary<string, AssStyle>(
            StringComparer.OrdinalIgnoreCase);
        var cues = new List<SubtitleCue>();
        double? playResY = null;

        foreach (var rawLine in lines)
        {
            var line = rawLine.Trim();

            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                section = line[1..^1];
                if (string.Equals(
                        section,
                        "V4 Styles",
                        StringComparison.OrdinalIgnoreCase))
                {
                    styleFormat = DefaultAssV4StyleFormat;
                }
                else if (string.Equals(
                             section,
                             "V4+ Styles",
                             StringComparison.OrdinalIgnoreCase))
                {
                    styleFormat = DefaultAssV4PlusStyleFormat;
                }

                continue;
            }

            if (string.Equals(
                    section,
                    "Script Info",
                    StringComparison.OrdinalIgnoreCase))
            {
                var separator = line.IndexOf(':');
                if (separator > 0 &&
                    string.Equals(
                        line[..separator].Trim(),
                        "PlayResY",
                        StringComparison.OrdinalIgnoreCase) &&
                    double.TryParse(
                        line[(separator + 1)..].Trim(),
                        NumberStyles.Float,
                        CultureInfo.InvariantCulture,
                        out var parsedResolution) &&
                    parsedResolution > 0d)
                {
                    playResY = parsedResolution;
                }

                continue;
            }

            if (string.Equals(
                    section,
                    "V4 Styles",
                    StringComparison.OrdinalIgnoreCase) ||
                string.Equals(
                    section,
                    "V4+ Styles",
                    StringComparison.OrdinalIgnoreCase))
            {
                if (line.StartsWith(
                        "Format:",
                        StringComparison.OrdinalIgnoreCase))
                {
                    styleFormat = line["Format:".Length..]
                        .Split(',')
                        .Select(static value => value.Trim())
                        .ToArray();
                    continue;
                }

                if (line.StartsWith(
                        "Style:",
                        StringComparison.OrdinalIgnoreCase))
                {
                    var payload = line["Style:".Length..].TrimStart();
                    var values = SplitLimited(
                        payload,
                        Math.Max(1, styleFormat.Length));
                    var style = ParseAssStyle(styleFormat, values);
                    if (!string.IsNullOrWhiteSpace(style.Name))
                        styles[style.Name] = style;
                }

                continue;
            }

            if (!string.Equals(
                    section,
                    "Events",
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (line.StartsWith(
                    "Format:",
                    StringComparison.OrdinalIgnoreCase))
            {
                eventFormat = line["Format:".Length..]
                    .Split(',')
                    .Select(static value => value.Trim())
                    .ToArray();
                continue;
            }

            if (!line.StartsWith(
                    "Dialogue:",
                    StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var dialoguePayload = line["Dialogue:".Length..].TrimStart();
            var fields = SplitLimited(
                dialoguePayload,
                Math.Max(1, eventFormat.Length));

            var startValue = GetField(eventFormat, fields, "Start");
            var endValue = GetField(eventFormat, fields, "End");
            var styleName = GetField(eventFormat, fields, "Style");
            var subtitleText = GetField(eventFormat, fields, "Text");

            if (!TryParseTimestamp(startValue, out var start) ||
                !TryParseTimestamp(endValue, out var end) ||
                end <= start ||
                string.IsNullOrWhiteSpace(subtitleText))
            {
                continue;
            }

            var baseStyle = styles.TryGetValue(styleName, out var declaredStyle)
                ? declaredStyle
                : styles.TryGetValue("Default", out var defaultStyle)
                    ? defaultStyle
                    : AssStyle.Default;

            var runs = ParseAssText(
                subtitleText,
                baseStyle,
                styles,
                out var alignment);
            var cueText = BuildText(runs);

            if (!string.IsNullOrWhiteSpace(cueText))
            {
                cues.Add(new SubtitleCue(
                    start,
                    end,
                    cueText,
                    runs,
                    alignment));
            }
        }

        return new SubtitleDocument(cues, playResY);
    }

    private static AssStyle ParseAssStyle(
        string[] format,
        string[] values)
    {
        var name = GetField(format, values, "Name");
        var fontFamily = GetField(format, values, "Fontname");
        var fontSize = TryParseDouble(
            GetField(format, values, "Fontsize"));
        var color = ParseAssColor(
            GetField(format, values, "PrimaryColour"));

        var style = new SubtitleTextStyle(
            FontFamily: string.IsNullOrWhiteSpace(fontFamily)
                ? null
                : fontFamily,
            FontSize: fontSize,
            ForegroundArgb: color,
            Bold: ParseAssBoolean(GetField(format, values, "Bold")),
            Italic: ParseAssBoolean(GetField(format, values, "Italic")),
            Underline: ParseAssBoolean(GetField(format, values, "Underline")),
            Strikeout: ParseAssBoolean(GetField(format, values, "StrikeOut")),
            ScaleFontSizeWithScriptResolution: fontSize is not null);

        return new AssStyle(
            name,
            style,
            ParseAssAlignment(GetField(format, values, "Alignment")));
    }

    private static IReadOnlyList<SubtitleTextRun> ParseAssText(
        string value,
        AssStyle baseStyle,
        IReadOnlyDictionary<string, AssStyle> styles,
        out SubtitleTextAlignment alignment)
    {
        var runs = new List<SubtitleTextRun>();
        var currentStyle = baseStyle.TextStyle;
        alignment = baseStyle.Alignment;
        var cursor = 0;

        while (cursor < value.Length)
        {
            var openingBrace = value.IndexOf('{', cursor);
            if (openingBrace < 0)
            {
                AppendRun(
                    runs,
                    NormalizeAssText(value[cursor..]),
                    currentStyle);
                break;
            }

            if (openingBrace > cursor)
            {
                AppendRun(
                    runs,
                    NormalizeAssText(value[cursor..openingBrace]),
                    currentStyle);
            }

            var closingBrace = value.IndexOf('}', openingBrace + 1);
            if (closingBrace < 0)
            {
                AppendRun(
                    runs,
                    NormalizeAssText(value[openingBrace..]),
                    currentStyle);
                break;
            }

            var overrideBlock = value[(openingBrace + 1)..closingBrace];
            foreach (Match match in AssOverrideRegex().Matches(overrideBlock))
            {
                var name = match.Groups["name"].Value;
                var argument = match.Groups["value"].Value.Trim();

                switch (name.ToLowerInvariant())
                {
                    case "b":
                        if (ParseAssBoolean(argument) is bool bold)
                            currentStyle = currentStyle with { Bold = bold };
                        break;
                    case "i":
                        if (ParseAssBoolean(argument) is bool italic)
                            currentStyle = currentStyle with { Italic = italic };
                        break;
                    case "u":
                        if (ParseAssBoolean(argument) is bool underline)
                            currentStyle = currentStyle with { Underline = underline };
                        break;
                    case "s":
                        if (ParseAssBoolean(argument) is bool strikeout)
                            currentStyle = currentStyle with { Strikeout = strikeout };
                        break;
                    case "fs":
                        if (TryParseDouble(argument) is double fontSize)
                        {
                            currentStyle = currentStyle with
                            {
                                FontSize = fontSize,
                                ScaleFontSizeWithScriptResolution = true
                            };
                        }
                        break;
                    case "fn":
                        currentStyle = currentStyle with
                        {
                            FontFamily = string.IsNullOrWhiteSpace(argument)
                                ? null
                                : argument
                        };
                        break;
                    case "c":
                    case "1c":
                        if (ParseAssColor(argument) is uint color)
                            currentStyle = currentStyle with
                            {
                                ForegroundArgb = color
                            };
                        break;
                    case "an":
                        if (int.TryParse(
                                argument,
                                NumberStyles.Integer,
                                CultureInfo.InvariantCulture,
                                out var alignmentValue))
                        {
                            alignment = ParseAssAlignment(
                                alignmentValue.ToString(
                                    CultureInfo.InvariantCulture));
                        }
                        break;
                    case "r":
                        var resetStyle = !string.IsNullOrWhiteSpace(argument) &&
                                         styles.TryGetValue(argument, out var namedStyle)
                            ? namedStyle
                            : baseStyle;
                        currentStyle = resetStyle.TextStyle;
                        alignment = resetStyle.Alignment;
                        break;
                }
            }

            cursor = closingBrace + 1;
        }

        return runs;
    }

    private static IReadOnlyList<SubtitleTextRun> ParseTimedTextRuns(
        string text)
    {
        var runs = new List<SubtitleTextRun>();
        var stack = new List<(string Tag, SubtitleTextStyle PreviousStyle)>();
        var currentStyle = new SubtitleTextStyle();

        foreach (var token in MarkupTokenRegex().Split(text))
        {
            if (string.IsNullOrEmpty(token))
                continue;

            if (token[0] != '<')
            {
                AppendRun(
                    runs,
                    WebUtility.HtmlDecode(token),
                    currentStyle);
                continue;
            }

            var match = MarkupTagRegex().Match(token);
            if (!match.Success)
            {
                AppendRun(runs, token, currentStyle);
                continue;
            }

            var tagName = match.Groups["name"].Value.ToLowerInvariant();
            var isClosing = match.Groups["closing"].Success;
            var attributes = match.Groups["attributes"].Value;

            if (isClosing)
            {
                for (var index = stack.Count - 1; index >= 0; index--)
                {
                    if (!string.Equals(
                            stack[index].Tag,
                            tagName,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    currentStyle = stack[index].PreviousStyle;
                    stack.RemoveRange(index, stack.Count - index);
                    break;
                }

                continue;
            }

            if (tagName == "br")
            {
                AppendRun(runs, Environment.NewLine, currentStyle);
                continue;
            }

            var previousStyle = currentStyle;
            currentStyle = ApplyMarkupStyle(
                tagName,
                attributes,
                currentStyle);

            if (!token.EndsWith("/>", StringComparison.Ordinal))
                stack.Add((tagName, previousStyle));
        }

        return runs;
    }

    private static SubtitleTextStyle ApplyMarkupStyle(
        string tagName,
        string attributes,
        SubtitleTextStyle currentStyle)
    {
        switch (tagName)
        {
            case "b":
            case "strong":
                return currentStyle with { Bold = true };
            case "i":
            case "em":
                return currentStyle with { Italic = true };
            case "u":
                return currentStyle with { Underline = true };
            case "s":
            case "strike":
            case "del":
                return currentStyle with { Strikeout = true };
            case "font":
            {
                var color = ParseHtmlColor(GetAttribute(attributes, "color"));
                var fontFamily = GetAttribute(attributes, "face");
                var fontSize = ParseHtmlFontSize(GetAttribute(attributes, "size"));

                return currentStyle with
                {
                    ForegroundArgb = color ?? currentStyle.ForegroundArgb,
                    FontFamily = fontFamily ?? currentStyle.FontFamily,
                    FontSize = fontSize ?? currentStyle.FontSize,
                    ScaleFontSizeWithScriptResolution = false
                };
            }
            case "span":
                return ApplyCssStyle(
                    currentStyle,
                    GetAttribute(attributes, "style"));
            case "c":
            {
                var className = attributes
                    .Trim()
                    .TrimStart('.')
                    .Split(
                        ['.', ' '],
                        StringSplitOptions.RemoveEmptyEntries |
                        StringSplitOptions.TrimEntries)
                    .FirstOrDefault();
                var color = ParseNamedColor(className);
                return color is uint parsedColor
                    ? currentStyle with { ForegroundArgb = parsedColor }
                    : currentStyle;
            }
            default:
                return currentStyle;
        }
    }

    private static SubtitleTextStyle ApplyCssStyle(
        SubtitleTextStyle currentStyle,
        string? declarations)
    {
        if (string.IsNullOrWhiteSpace(declarations))
            return currentStyle;

        var style = currentStyle;
        foreach (var declaration in declarations.Split(
                     ';',
                     StringSplitOptions.RemoveEmptyEntries |
                     StringSplitOptions.TrimEntries))
        {
            var separator = declaration.IndexOf(':');
            if (separator <= 0)
                continue;

            var name = declaration[..separator].Trim().ToLowerInvariant();
            var value = declaration[(separator + 1)..].Trim();

            switch (name)
            {
                case "color":
                    if (ParseHtmlColor(value) is uint color)
                        style = style with { ForegroundArgb = color };
                    break;
                case "font-family":
                    style = style with
                    {
                        FontFamily = value.Trim('\'', '"')
                    };
                    break;
                case "font-size":
                    if (ParseCssFontSize(value) is double fontSize)
                    {
                        style = style with
                        {
                            FontSize = fontSize,
                            ScaleFontSizeWithScriptResolution = false
                        };
                    }
                    break;
                case "font-weight":
                    style = style with
                    {
                        Bold = value.Equals(
                                   "bold",
                                   StringComparison.OrdinalIgnoreCase) ||
                               value.Equals(
                                   "bolder",
                                   StringComparison.OrdinalIgnoreCase) ||
                               (int.TryParse(
                                    value,
                                    NumberStyles.Integer,
                                    CultureInfo.InvariantCulture,
                                    out var weight) &&
                                weight >= 600)
                    };
                    break;
                case "font-style":
                    style = style with
                    {
                        Italic = value.Equals(
                            "italic",
                            StringComparison.OrdinalIgnoreCase)
                    };
                    break;
                case "text-decoration":
                    style = style with
                    {
                        Underline = value.Contains(
                            "underline",
                            StringComparison.OrdinalIgnoreCase),
                        Strikeout = value.Contains(
                            "line-through",
                            StringComparison.OrdinalIgnoreCase)
                    };
                    break;
            }
        }

        return style;
    }

    private static void AppendRun(
        List<SubtitleTextRun> runs,
        string text,
        SubtitleTextStyle? style)
    {
        if (string.IsNullOrEmpty(text))
            return;

        if (runs.Count > 0 &&
            Equals(runs[^1].Style, style))
        {
            runs[^1] = runs[^1] with
            {
                Text = runs[^1].Text + text
            };
            return;
        }

        runs.Add(new SubtitleTextRun(text, style));
    }

    private static string BuildText(
        IReadOnlyList<SubtitleTextRun> runs) =>
        string.Concat(runs.Select(static run => run.Text));

    private static string NormalizeAssText(string value) =>
        value
            .Replace("\\N", Environment.NewLine, StringComparison.Ordinal)
            .Replace("\\n", Environment.NewLine, StringComparison.Ordinal)
            .Replace("\\h", " ", StringComparison.Ordinal);

    private static string[] SplitLimited(
        string value,
        int fieldCount)
    {
        if (fieldCount <= 1)
            return [value];

        var result = new string[fieldCount];
        var start = 0;

        for (var index = 0; index < fieldCount - 1; index++)
        {
            var comma = value.IndexOf(',', start);
            if (comma < 0)
            {
                result[index] = value[start..];
                for (var empty = index + 1; empty < fieldCount; empty++)
                    result[empty] = string.Empty;
                return result;
            }

            result[index] = value[start..comma];
            start = comma + 1;
        }

        result[^1] = start <= value.Length
            ? value[start..]
            : string.Empty;
        return result;
    }

    private static string GetField(
        string[] format,
        string[] values,
        string fieldName)
    {
        var index = Array.FindIndex(
            format,
            value => string.Equals(
                value,
                fieldName,
                StringComparison.OrdinalIgnoreCase));

        return index >= 0 && index < values.Length
            ? values[index].Trim()
            : string.Empty;
    }

    private static double? TryParseDouble(string value) =>
        double.TryParse(
            value.Trim(),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var parsed) && parsed > 0d
            ? parsed
            : null;

    private static bool? ParseAssBoolean(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        if (int.TryParse(
                value.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var numeric))
        {
            return numeric != 0;
        }

        return bool.TryParse(value.Trim(), out var parsed)
            ? parsed
            : null;
    }

    private static SubtitleTextAlignment ParseAssAlignment(string value)
    {
        if (!int.TryParse(
                value.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var alignment))
        {
            return SubtitleTextAlignment.Center;
        }

        return alignment switch
        {
            1 or 4 or 7 => SubtitleTextAlignment.Left,
            3 or 6 or 9 => SubtitleTextAlignment.Right,
            _ => SubtitleTextAlignment.Center
        };
    }

    private static uint? ParseAssColor(string value)
    {
        var token = value.Trim().Trim('&');
        if (token.StartsWith('H') || token.StartsWith('h'))
            token = token[1..];

        if (token.Length is 0 or > 8 ||
            !uint.TryParse(
                token,
                NumberStyles.HexNumber,
                CultureInfo.InvariantCulture,
                out var packed))
        {
            return null;
        }

        if (token.Length <= 6)
            packed &= 0x00FFFFFF;

        var transparency = token.Length > 6
            ? (byte)((packed >> 24) & 0xFF)
            : (byte)0;
        var alpha = (byte)(255 - transparency);
        var blue = (byte)((packed >> 16) & 0xFF);
        var green = (byte)((packed >> 8) & 0xFF);
        var red = (byte)(packed & 0xFF);

        return ((uint)alpha << 24) |
               ((uint)red << 16) |
               ((uint)green << 8) |
               blue;
    }

    private static uint? ParseHtmlColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var token = value.Trim();
        if (token.StartsWith('#'))
        {
            var hex = token[1..];
            if (hex.Length == 3 &&
                uint.TryParse(
                    string.Concat(
                        hex[0], hex[0],
                        hex[1], hex[1],
                        hex[2], hex[2]),
                    NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture,
                    out var shortColor))
            {
                return 0xFF000000u | shortColor;
            }

            if (hex.Length == 6 &&
                uint.TryParse(
                    hex,
                    NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture,
                    out var rgb))
            {
                return 0xFF000000u | rgb;
            }

            if (hex.Length == 8 &&
                uint.TryParse(
                    hex,
                    NumberStyles.HexNumber,
                    CultureInfo.InvariantCulture,
                    out var argb))
            {
                return argb;
            }
        }

        return ParseNamedColor(token);
    }

    private static uint? ParseNamedColor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return value.Trim().ToLowerInvariant() switch
        {
            "white" => 0xFFFFFFFF,
            "black" => 0xFF000000,
            "red" => 0xFFFF0000,
            "green" => 0xFF008000,
            "blue" => 0xFF0000FF,
            "yellow" => 0xFFFFFF00,
            "cyan" or "aqua" => 0xFF00FFFF,
            "magenta" or "fuchsia" => 0xFFFF00FF,
            "lime" => 0xFF00FF00,
            "gray" or "grey" => 0xFF808080,
            "orange" => 0xFFFFA500,
            _ => null
        };
    }

    private static double? ParseHtmlFontSize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        if (int.TryParse(
                value.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var htmlSize))
        {
            double[] sizes = [10d, 13d, 16d, 18d, 24d, 32d, 48d];
            if (htmlSize is >= 1 and <= 7)
                return sizes[htmlSize - 1];
        }

        return ParseCssFontSize(value);
    }

    private static double? ParseCssFontSize(string value)
    {
        var token = value.Trim().ToLowerInvariant();
        var multiplier = 1d;

        if (token.EndsWith("pt", StringComparison.Ordinal))
        {
            multiplier = 96d / 72d;
            token = token[..^2];
        }
        else if (token.EndsWith("px", StringComparison.Ordinal))
        {
            token = token[..^2];
        }
        else if (token.EndsWith("em", StringComparison.Ordinal))
        {
            multiplier = 20d;
            token = token[..^2];
        }
        else if (token.EndsWith('%'))
        {
            return null;
        }

        return double.TryParse(
            token,
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var parsed) && parsed > 0d
            ? parsed * multiplier
            : null;
    }

    private static string? GetAttribute(
        string attributes,
        string attributeName)
    {
        var match = AttributeRegex().Match(attributes);
        while (match.Success)
        {
            if (string.Equals(
                    match.Groups["name"].Value,
                    attributeName,
                    StringComparison.OrdinalIgnoreCase))
            {
                return match.Groups["double"].Success
                    ? match.Groups["double"].Value
                    : match.Groups["single"].Success
                        ? match.Groups["single"].Value
                        : match.Groups["bare"].Value;
            }

            match = match.NextMatch();
        }

        return null;
    }

    private static bool TryParseTimestamp(
        string value,
        out TimeSpan timestamp)
    {
        timestamp = TimeSpan.Zero;

        var token = value
            .Trim()
            .Replace(',', '.');

        var parts = token.Split(':');
        if (parts.Length is < 2 or > 3)
            return false;

        if (!double.TryParse(
                parts[^1],
                NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,
                out var seconds) ||
            seconds < 0d)
        {
            return false;
        }

        if (!int.TryParse(
                parts[^2],
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var minutes) ||
            minutes < 0)
        {
            return false;
        }

        var hours = 0;
        if (parts.Length == 3 &&
            (!int.TryParse(
                 parts[0],
                 NumberStyles.None,
                 CultureInfo.InvariantCulture,
                 out hours) ||
             hours < 0))
        {
            return false;
        }

        timestamp =
            TimeSpan.FromHours(hours) +
            TimeSpan.FromMinutes(minutes) +
            TimeSpan.FromSeconds(seconds);
        return true;
    }

    private static string NormalizeLines(string value) =>
        value
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');

    [GeneratedRegex(@"\n\s*\n+", RegexOptions.CultureInvariant)]
    private static partial Regex BlankLineRegex();

    [GeneratedRegex(@"(<[^>]*>)", RegexOptions.CultureInvariant)]
    private static partial Regex MarkupTokenRegex();

    [GeneratedRegex(
        @"^<\s*(?<closing>/)?\s*(?<name>[a-zA-Z0-9]+)(?<attributes>[^>]*)>$",
        RegexOptions.CultureInvariant)]
    private static partial Regex MarkupTagRegex();

    [GeneratedRegex(
        @"(?:^|\s)(?<name>[a-zA-Z-]+)\s*=\s*(?:""(?<double>[^""]*)""|'(?<single>[^']*)'|(?<bare>[^\s>]+))",
        RegexOptions.CultureInvariant)]
    private static partial Regex AttributeRegex();

    [GeneratedRegex(
        @"\\(?<name>1c|c|b|i|u|s|fs|fn|an|r)(?<value>[^\\}]*)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AssOverrideRegex();

    private sealed record AssStyle(
        string Name,
        SubtitleTextStyle TextStyle,
        SubtitleTextAlignment Alignment)
    {
        internal static AssStyle Default { get; } = new(
            "Default",
            new SubtitleTextStyle(),
            SubtitleTextAlignment.Center);
    }
}
