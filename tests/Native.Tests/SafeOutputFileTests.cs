using System.Diagnostics;
using System.Security.Cryptography;
using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Output;
using WheelConvt.Native.Files;

namespace WheelConvt.Native.Tests;

public sealed class TempDir : IDisposable
{
    public TempDir()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "wcvt-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string[] AllFiles() =>
        new DirectoryInfo(Path).GetFiles("*", new EnumerationOptions { AttributesToSkip = 0, RecurseSubdirectories = true })
            .Select(f => f.Name).Order().ToArray();

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // A killed child may still hold a handle for a moment; leftovers live in %TEMP% only.
        }
    }
}

public class SafeOutputFileTests
{
    private static readonly IOutputFileFactory Factory = new SafeOutputFileFactory();

    private static string Write(TempDir dir, string input, string content)
    {
        using var f = Factory.Create(dir.Path);
        f.Stream.Write(System.Text.Encoding.UTF8.GetBytes(content));
        return f.Commit(OutputNamer.Candidates(input, dir.Path, ImageFormat.Png));
    }

    [Fact]
    public void Commit_creates_named_visible_file_with_content_and_no_temp_left()
    {
        using var dir = new TempDir();
        var input = Path.Combine(dir.Path, "photo.jpg");
        var path = Write(dir, input, "hello");

        Assert.Equal(Path.Combine(dir.Path, "photo.png"), path);
        Assert.Equal("hello", File.ReadAllText(path));
        Assert.False(File.GetAttributes(path).HasFlag(FileAttributes.Hidden));
        Assert.Equal(["photo.png"], dir.AllFiles());
    }

    [Fact]
    public void Collisions_get_numbered_names_and_never_overwrite()
    {
        using var dir = new TempDir();
        var input = Path.Combine(dir.Path, "photo.jpg");
        File.WriteAllText(Path.Combine(dir.Path, "photo.png"), "existing");

        var first = Write(dir, input, "one");
        var second = Write(dir, input, "two");

        Assert.Equal(Path.Combine(dir.Path, "photo (1).png"), first);
        Assert.Equal(Path.Combine(dir.Path, "photo (2).png"), second);
        Assert.Equal("existing", File.ReadAllText(Path.Combine(dir.Path, "photo.png")));
        Assert.Equal("one", File.ReadAllText(first));
    }

    [Fact]
    public void Dispose_without_commit_leaves_nothing()
    {
        using var dir = new TempDir();
        using (var f = Factory.Create(dir.Path))
        {
            f.Stream.Write(new byte[1000]);
            Assert.Single(dir.AllFiles()); // the hidden temp exists while open
        }

        Assert.Empty(dir.AllFiles());
    }

    [Fact]
    public void Exception_mid_write_leaves_nothing()
    {
        using var dir = new TempDir();
        Action failingWrite = () =>
        {
            using var f = Factory.Create(dir.Path);
            f.Stream.Write(new byte[1000]);
            throw new InvalidOperationException("encoder failed");
        };
        Assert.Throws<InvalidOperationException>(failingWrite);
        Assert.Empty(dir.AllFiles());
    }

    [Fact]
    public void Temp_file_is_hidden_while_writing()
    {
        using var dir = new TempDir();
        using var f = Factory.Create(dir.Path);
        var temp = Directory.GetFiles(dir.Path, "*", new EnumerationOptions { AttributesToSkip = 0 }).Single();
        Assert.True(File.GetAttributes(temp).HasFlag(FileAttributes.Hidden));
        Assert.StartsWith(".wcvt-", Path.GetFileName(temp), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Concurrent_writers_claim_distinct_names()
    {
        using var dir = new TempDir();
        var input = Path.Combine(dir.Path, "a.jpg");
        var tasks = Enumerable.Range(0, 16).Select(i => Task.Run(() => Write(dir, input, $"c{i}"))).ToArray();
        var names = await Task.WhenAll(tasks);
        Assert.Equal(16, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(16, dir.AllFiles().Length);
        Assert.Contains(Path.Combine(dir.Path, "a.png"), names);
        Assert.Contains(Path.Combine(dir.Path, "a (15).png"), names);
    }

    [Fact]
    public void Missing_directory_is_a_typed_error()
    {
        using var dir = new TempDir();
        var ex = Assert.Throws<ConversionException>(() => Factory.Create(Path.Combine(dir.Path, "nope")));
        Assert.Equal(ConversionErrorCode.CannotWriteOutput, ex.Code);
    }

    [Fact]
    public void No_free_name_is_a_typed_error_and_leaves_nothing()
    {
        using var dir = new TempDir();
        File.WriteAllText(Path.Combine(dir.Path, "x.png"), "taken");
        using (var f = Factory.Create(dir.Path))
        {
            var ex = Assert.Throws<ConversionException>(() => f.Commit([Path.Combine(dir.Path, "x.png")]));
            Assert.Equal(ConversionErrorCode.CannotWriteOutput, ex.Code);
        }

        Assert.Equal(["x.png"], dir.AllFiles());
    }

    [Theory]
    [InlineData("write-then-hang")]
    [InlineData("write-then-throw")]
    public async Task Process_killed_or_crashing_mid_write_leaves_no_partial_output(string mode)
    {
        using var dir = new TempDir();
        var helper = Path.Combine(AppContext.BaseDirectory, "WheelConvt.Native.TestHelper.exe");
        Assert.True(File.Exists(helper), "test helper not built next to the tests");

        using var p = Process.Start(new ProcessStartInfo(helper)
        {
            ArgumentList = { mode, dir.Path },
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        })!;

        try
        {
            Assert.Equal("READY", await p.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30)));
            Assert.Single(dir.AllFiles()); // 4 MB written to the hidden temp

            if (mode == "write-then-hang")
            {
                p.Kill(entireProcessTree: true);
            }

            await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30));

            // The OS deletes a delete-pending file when its LAST handle closes; a scanner (e.g. Defender)
            // can hold one for a moment, during which the file is listed but cannot be opened. It must be
            // gone shortly after, with nothing left behind.
            for (var i = 0; i < 50 && dir.AllFiles().Length > 0; i++)
            {
                await Task.Delay(100);
            }

            Assert.Empty(dir.AllFiles());
        }
        finally
        {
            // A failed assertion must never leave the helper running: it holds the test
            // runner's inherited output pipe open and would hang check.ps1.
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
            }
        }
    }
}

public class OriginalUntouchedTests
{
    [Fact]
    public async Task Reading_the_source_never_changes_bytes_or_timestamps()
    {
        using var dir = new TempDir();
        var input = Path.Combine(dir.Path, "original.jpg");
        await File.WriteAllBytesAsync(input, RandomNumberGenerator.GetBytes(100_000));
        var created = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        File.SetCreationTimeUtc(input, created);
        File.SetLastWriteTimeUtc(input, created);
        var hash = SHA256.HashData(await File.ReadAllBytesAsync(input));

        await using (var s = SourceFile.OpenRead(input))
        {
            Assert.False(s.CanWrite);
            await s.CopyToAsync(Stream.Null);

            // While we read, nobody (including us) can open it for writing.
            Assert.Throws<IOException>(() => new FileStream(input, FileMode.Open, FileAccess.Write, FileShare.ReadWrite));
        }

        // Write an output next to it, then verify the original is identical.
        using (var f = new SafeOutputFileFactory().Create(dir.Path))
        {
            f.Stream.Write(new byte[10]);
            f.Commit(OutputNamer.Candidates(input, dir.Path, ImageFormat.Png));
        }

        Assert.Equal(hash, SHA256.HashData(await File.ReadAllBytesAsync(input)));
        Assert.Equal(created, File.GetCreationTimeUtc(input));
        Assert.Equal(created, File.GetLastWriteTimeUtc(input));
        Assert.Equal(100_000, new FileInfo(input).Length);
    }

    [Fact]
    public void Wrong_extension_never_produces_the_original_path()
    {
        // "photo.jpg" that is really a PNG, converted to JPG: the plain name would be the original.
        using var dir = new TempDir();
        var input = Path.Combine(dir.Path, "photo.jpg");
        File.WriteAllText(input, "original");

        using var f = new SafeOutputFileFactory().Create(dir.Path);
        f.Stream.Write(new byte[10]);
        var output = f.Commit(OutputNamer.Candidates(input, dir.Path, ImageFormat.Jpeg));

        Assert.Equal(Path.Combine(dir.Path, "photo (1).jpg"), output);
        Assert.Equal("original", File.ReadAllText(input));
    }

    [Fact]
    public void Missing_source_is_a_typed_error()
    {
        var ex = Assert.Throws<ConversionException>(() => SourceFile.OpenRead(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
        Assert.Equal(ConversionErrorCode.SourceUnreadable, ex.Code);
    }
}
