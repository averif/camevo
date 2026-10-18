using WheelConvt.Core.Conversion;
using WheelConvt.Core.Formats;
using WheelConvt.Core.Wheel;

namespace WheelConvt.Core.Tests;

public class WheelSessionTests
{
    private static WheelModel Model(params ImageFormat[] targets) =>
        new([.. targets.Select(t => new WheelItem(t, [0], []))], WheelMessage.None, []);

    [Fact]
    public void Starts_loading_and_accepts_nothing()
    {
        var s = new WheelSession();
        Assert.Equal(WheelSessionState.Loading, s.State);
        Assert.False(s.AcceptsDrop);
        Assert.Null(s.Apply(0));
    }

    [Fact]
    public void Arrows_wrap_in_both_directions()
    {
        var s = new WheelSession();
        s.SetModel(Model(ImageFormat.Jpeg, ImageFormat.WebP, ImageFormat.Pdf));
        s.Navigate(+1);
        Assert.Equal(0, s.Highlighted);
        s.Navigate(+1);
        s.Navigate(+1);
        s.Navigate(+1);
        Assert.Equal(0, s.Highlighted);
        s.Navigate(-1);
        Assert.Equal(2, s.Highlighted);

        var t = new WheelSession();
        t.SetModel(Model(ImageFormat.Jpeg, ImageFormat.WebP));
        t.Navigate(-1);
        Assert.Equal(1, t.Highlighted);
    }

    [Fact]
    public void Enter_applies_the_highlighted_item_once()
    {
        var s = new WheelSession();
        s.SetModel(Model(ImageFormat.Jpeg, ImageFormat.WebP));
        s.Navigate(+1);
        s.Navigate(+1);
        Assert.Equal(ImageFormat.WebP, s.Apply()!.Target);
        Assert.Equal(WheelSessionState.Applied, s.State);
        Assert.Null(s.Apply()); // a second Enter or the drop after it does nothing
        s.Navigate(+1);
        Assert.Equal(1, s.Highlighted);
    }

    [Fact]
    public void Enter_with_nothing_highlighted_does_nothing()
    {
        var s = new WheelSession();
        s.SetModel(Model(ImageFormat.Jpeg));
        Assert.Null(s.Apply());
        Assert.Equal(WheelSessionState.Ready, s.State);
    }

    [Fact]
    public void Drop_on_a_segment_applies_that_segment_and_hub_does_nothing()
    {
        var s = new WheelSession();
        s.SetModel(Model(ImageFormat.Jpeg, ImageFormat.Png));
        Assert.Null(s.Apply(droppedOn: -1));
        Assert.Equal(ImageFormat.Png, s.Apply(droppedOn: 1)!.Target);
    }

    [Fact]
    public void Message_only_model_accepts_no_drop()
    {
        var s = new WheelSession();
        s.SetModel(new WheelModel([], WheelMessage.NoFilesInDrag, []));
        s.Navigate(+1);
        Assert.Equal(-1, s.Highlighted);
        Assert.False(s.AcceptsDrop);
        Assert.Null(s.Apply(0));
    }

    [Fact]
    public void Closed_session_ignores_everything()
    {
        var s = new WheelSession();
        s.Close();
        s.SetModel(Model(ImageFormat.Jpeg));
        Assert.Equal(WheelSessionState.Closed, s.State);
        Assert.Null(s.Apply(0));
    }

    [Fact]
    public void Hover_out_of_range_clears_the_highlight()
    {
        var s = new WheelSession();
        s.SetModel(Model(ImageFormat.Jpeg));
        s.Hover(0);
        s.Hover(5);
        Assert.Equal(-1, s.Highlighted);
    }
}
