using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;

namespace WheelConvt.Core.Tests;

public class OutputNamerTests
{
    private static readonly string Dir = Path.Combine(Path.GetTempPath(), "out");

    [Fact]
    public void First_candidates_are_plain_then_numbered()
    {
        var c = OutputNamer.Candidates(Path.Combine(Dir, "photo.jpg"), Dir, ImageFormat.Png).Take(3).ToList();
        Assert.Equal([Path.Combine(Dir, "photo.png"), Path.Combine(Dir, "photo (1).png"), Path.Combine(Dir, "photo (2).png")], c);
    }

    [Fact]
    public void Keeps_inner_dots_and_replaces_only_the_last_extension() =>
        Assert.Equal(Path.Combine(Dir, "my.holiday.v2.webp"),
            OutputNamer.Candidates(Path.Combine(Dir, "my.holiday.v2.png"), Dir, ImageFormat.WebP).First());

    [Fact]
    public void Never_yields_the_input_path_case_insensitive()
    {
        var input = Path.Combine(Dir, "Photo.JPG");
        var c = OutputNamer.Candidates(input, Dir, ImageFormat.Jpeg).Take(2).ToList();
        Assert.Equal([Path.Combine(Dir, "Photo (1).jpg"), Path.Combine(Dir, "Photo (2).jpg")], c);
    }

    [Fact]
    public void Other_output_folder()
    {
        var other = Path.Combine(Path.GetTempPath(), "elsewhere");
        Assert.Equal(Path.Combine(other, "a.tiff"), OutputNamer.Candidates(Path.Combine(Dir, "a.bmp"), other, ImageFormat.Tiff).First());
    }

    [Fact]
    public void Nameless_file_gets_a_fallback_name() =>
        Assert.Equal(Path.Combine(Dir, "image.png"), OutputNamer.Candidates(Path.Combine(Dir, ".jpg"), Dir, ImageFormat.Png).First());

    [Fact]
    public void Very_long_names_are_trimmed_to_one_path_component()
    {
        var input = Path.Combine(Dir, new string('a', 250) + ".jpg");
        foreach (var c in OutputNamer.Candidates(input, Dir, ImageFormat.Avif).Take(20))
        {
            Assert.True(Path.GetFileName(c).Length <= 255);
            Assert.EndsWith(".avif", c, StringComparison.Ordinal);
        }

        Assert.EndsWith(" (19).avif", OutputNamer.Candidates(input, Dir, ImageFormat.Avif).ElementAt(19), StringComparison.Ordinal);
    }

    [Fact]
    public void Trimming_does_not_split_surrogate_pairs()
    {
        var name = new string('a', 250) + "😀😀😀"; // emoji are surrogate pairs
        var first = Path.GetFileName(OutputNamer.Candidates(Path.Combine(Dir, name + ".jpg"), Dir, ImageFormat.Avif).First());
        Assert.False(char.IsHighSurrogate(first[first.Length - 6]));
    }

    [Fact]
    public void Candidate_count_is_bounded() =>
        Assert.Equal(OutputNamer.MaxAttempts, OutputNamer.Candidates(Path.Combine(Dir, "a.jpg"), Dir, ImageFormat.Png).Count());
}

public class UserMessagesTests
{
    [Fact]
    public void Every_error_note_message_and_skip_reason_has_text()
    {
        foreach (var c in Enum.GetValues<WheelConvt.Core.Conversion.ConversionErrorCode>())
        {
            Assert.False(string.IsNullOrWhiteSpace(UserMessages.For(c)), c.ToString());
        }

        foreach (var n in Enum.GetValues<WheelConvt.Core.Conversion.ConversionNote>())
        {
            Assert.False(string.IsNullOrWhiteSpace(UserMessages.For(n)), n.ToString());
        }

        foreach (var r in Enum.GetValues<WheelConvt.Core.Wheel.SkipReason>())
        {
            Assert.False(string.IsNullOrWhiteSpace(UserMessages.For(r)), r.ToString());
        }

        foreach (var t in Enum.GetValues<WheelConvt.Core.Conversion.ToolSkip>())
        {
            Assert.False(string.IsNullOrWhiteSpace(UserMessages.For(t)), t.ToString());
        }

        foreach (var m in Enum.GetValues<WheelConvt.Core.Wheel.WheelMessage>().Where(m => m != WheelConvt.Core.Wheel.WheelMessage.None))
        {
            Assert.False(string.IsNullOrWhiteSpace(UserMessages.For(m)), m.ToString());
        }
    }

    [Fact]
    public void Web_drag_message_matches_decision() =>
        Assert.Equal("Save the file first, then drag it.", UserMessages.For(WheelConvt.Core.Wheel.WheelMessage.NoFilesInDrag));
}
