using WheelConvt.Native.Files;

namespace WheelConvt.Native.Tests;

public class FileActionTests
{
    [Fact]
    public async Task Shell_transfers_mixed_files_and_folders_without_overwriting()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var sources = temp.CreateSubdirectory("sources");
            var dir = sources.CreateSubdirectory("folder");
            var input = Path.Combine(sources.FullName, "a & b.txt");
            File.WriteAllText(input, "first");
            File.WriteAllText(Path.Combine(dir.FullName, "inner.txt"), "inside");
            var target = temp.CreateSubdirectory("copy");
            var existing = Path.Combine(target.FullName, Path.GetFileName(input));
            File.WriteAllText(existing, "untouched");
            var shell = new FileTransfer();
            Assert.Equal(TransferResult.Invalid, await shell.RunAsync([dir.FullName], dir.FullName, true));
            Assert.Equal(TransferResult.Completed, await shell.RunAsync([input, dir.FullName], target.FullName, false));
            Assert.Equal("untouched", File.ReadAllText(existing));
            Assert.Equal("first", File.ReadAllText(Assert.Single(target.GetFiles(), f => f.FullName != existing).FullName));
            Assert.Equal("inside", File.ReadAllText(Path.Combine(target.FullName, "folder", "inner.txt")));
            Assert.True(File.Exists(input));
            var move = temp.CreateSubdirectory("move");
            Assert.Equal(TransferResult.Completed, await shell.RunAsync([input, dir.FullName], move.FullName, true));
            Assert.Empty(sources.GetFileSystemInfos());
            Assert.Equal("first", File.ReadAllText(Path.Combine(move.FullName, "a & b.txt")));
            Assert.Equal("inside", File.ReadAllText(Path.Combine(move.FullName, "folder", "inner.txt")));
        }
        finally { temp.Delete(true); }
    }
}
