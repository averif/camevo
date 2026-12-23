using System.Drawing;
using WheelConvt.App.Tray;

namespace WheelConvt.App.UITests;

public sealed class BrandTests
{
    [Fact]
    public void TrayIconResolvesFromTheAppAndContainsSmallAndLargeFrames()
    {
        using var tray = new Icon(typeof(TrayIcon), "Camevo.ico");
        Assert.True(tray.Width > 0);
        using var stream = typeof(TrayIcon).Assembly.GetManifestResourceStream(typeof(TrayIcon), "Camevo.ico");
        Assert.NotNull(stream);
        using var reader = new BinaryReader(stream);
        Assert.Equal(0, reader.ReadUInt16());
        Assert.Equal(1, reader.ReadUInt16());
        int count = reader.ReadUInt16();
        var sizes = new List<int>();
        for (int i = 0; i < count; i++)
        {
            stream.Position = 6 + i * 16;
            int size = reader.ReadByte();
            Assert.Equal(size, reader.ReadByte());
            sizes.Add(size == 0 ? 256 : size);
        }
        Assert.Equal(new[] { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 }, sizes);
    }
}
