using Eizo.PlaybackSupport;

namespace Eizo.Subtitle.Tests;

public sealed class SubtitleTextParserTests
{
    [Fact]
    public void SrtParsesAndFindsCueAtPlaybackPosition()
    {
        const string text = """
            1
            00:00:01,000 --> 00:00:03,250
            第一行
            第二行

            2
            00:00:04,000 --> 00:00:05,000
            Next
            """;

        var document = SubtitleTextParser.Parse(".srt", text);

        Assert.Equal(2, document.Cues.Count);
        Assert.Equal(
            "第一行" + Environment.NewLine + "第二行",
            document.GetText(TimeSpan.FromSeconds(2)));
        Assert.Null(document.GetText(TimeSpan.FromSeconds(3.5)));
    }

    [Fact]
    public void VttParsesSettingsAndStripsCueMarkup()
    {
        const string text = """
            WEBVTT

            cue-1
            00:01.000 --> 00:03.000 align:start position:10%
            <b>Hello</b> <i>world</i>
            """;

        var document = SubtitleTextParser.Parse(".vtt", text);

        Assert.Single(document.Cues);
        Assert.Equal(
            "Hello world",
            document.GetText(TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public void AssUsesDeclaredFormatAndRemovesOverrideTags()
    {
        const string text = """
            [Script Info]
            Title: sample

            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
            Dialogue: 0,0:00:01.20,0:00:04.50,Default,,0,0,0,,{\an8}上段\NSecond line
            """;

        var document = SubtitleTextParser.Parse(".ass", text);

        Assert.Single(document.Cues);
        Assert.Equal(
            "上段" + Environment.NewLine + "Second line",
            document.GetText(TimeSpan.FromSeconds(2)));
    }


    [Fact]
    public void SrtPreservesInlineHtmlFormatting()
    {
        const string text = """
            1
            00:00:01,000 --> 00:00:03,000
            <b>Bold</b> <i>Italic</i> <u>underlined</u> <font color="#ff0000">red</font>
            """;

        var document = SubtitleTextParser.Parse(".srt", text);
        var cue = Assert.Single(document.GetCues(TimeSpan.FromSeconds(2)));

        Assert.Equal("Bold Italic underlined red", cue.Text);
        Assert.True(cue.Runs.Single(run => run.Text == "Bold").Style?.Bold == true);
        Assert.True(cue.Runs.Single(run => run.Text == "Italic").Style?.Italic == true);
        Assert.True(cue.Runs.Single(run => run.Text == "underlined").Style?.Underline == true);
        Assert.Equal(
            0xFFFF0000u,
            cue.Runs.Single(run => run.Text == "red").Style!.ForegroundArgb!.Value);
    }

    [Fact]
    public void AssPreservesDeclaredStyleAndInlineOverrides()
    {
        const string text = """
            [Script Info]
            PlayResY: 1080

            [V4+ Styles]
            Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
            Style: Default,Arial,40,&H0000FFFF,&H000000FF,&H00000000,&H80000000,-1,0,0,0,100,100,0,0,1,2,1,2,10,10,20,1

            [Events]
            Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
            Dialogue: 0,0:00:01.00,0:00:04.00,Default,,0,0,0,,Base {\i1}italic{\i0} {\c&H0000FF&}red{\c&H0000FFFF&} {\an3}right
            """;

        var document = SubtitleTextParser.Parse(".ass", text);
        var cue = Assert.Single(document.GetCues(TimeSpan.FromSeconds(2)));

        Assert.Equal(1080d, document.PlayResY!.Value);
        Assert.Equal("Base italic red right", cue.Text);
        Assert.Equal(SubtitleTextAlignment.Right, cue.Alignment);
        Assert.Equal("Arial", cue.Runs[0].Style!.FontFamily);
        Assert.Equal(40d, cue.Runs[0].Style!.FontSize!.Value);
        Assert.True(cue.Runs[0].Style?.Bold == true);
        Assert.Equal(0xFFFFFF00u, cue.Runs[0].Style!.ForegroundArgb!.Value);
        Assert.True(cue.Runs.Single(run => run.Text == "italic").Style?.Italic == true);
        Assert.Equal(
            0xFFFF0000u,
            cue.Runs.Single(run => run.Text == "red").Style!.ForegroundArgb!.Value);
    }

    [Fact]
    public void OverlappingCuesAreCombinedInTimelineOrder()
    {
        const string text = """
            1
            00:00:01,000 --> 00:00:06,000
            A

            2
            00:00:02,000 --> 00:00:04,000
            B
            """;

        var document = SubtitleTextParser.Parse(".srt", text);

        Assert.Equal(
            "A" + Environment.NewLine + "B",
            document.GetText(TimeSpan.FromSeconds(3)));
    }
}
