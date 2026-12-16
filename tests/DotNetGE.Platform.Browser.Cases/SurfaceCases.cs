using DotNetGE.Hosting;
using DotNetGE.Platform.Browser;
using DotNetGE.Testing.Cases;

namespace DotNetGE.Platform.Browser.Cases;

/// <summary>
/// The Surface the browser Platform Layer reports (ADR 0016, ADR 0021, ADR 0033): the page's canvas is its window, so the Graphics Service knows there is something to
/// present to, and the page's size and pixel ratio are the Surface's. The layer is plain managed code, so these run on every runtime.
/// </summary>
public static class SurfaceCases
{
    private static readonly SurfaceWindow PageCanvas = new(SurfaceWindowKind.Canvas, 0, 1);

    [Case]
    public static void The_browser_layers_Surface_names_the_pages_canvas_as_its_window_before_any_message_arrives()
    {
        var layer = new BrowserPlatformLayer();

        Assert.Equal(PageCanvas, layer.Surface.Window);
        Assert.False(layer.Surface.Window.IsNone, "a canvas window is a window the Graphics Service can present to");
    }

    [Case]
    public static void A_Surface_message_sets_the_size_and_pixel_ratio_raises_the_generation_and_keeps_the_canvas_window()
    {
        var layer = new BrowserPlatformLayer();
        var before = layer.Surface.Generation;

        var accepted = layer.Post(ShimMessageCodec.EncodeSurface(1920, 1080, 2f));

        Assert.True(accepted, "the message is valid");
        Assert.Equal(1920, layer.Surface.Width);
        Assert.Equal(1080, layer.Surface.Height);
        Assert.Equal(2f, layer.Surface.DisplayScale);
        Assert.Equal(before + 1, layer.Surface.Generation);
        Assert.Equal(PageCanvas, layer.Surface.Window);
    }

    [Case]
    public static void A_zero_size_Surface_message_is_a_new_generation_with_no_pixels_and_the_window_still_named()
    {
        var layer = new BrowserPlatformLayer();
        layer.Post(ShimMessageCodec.EncodeSurface(640, 360, 1f));
        var before = layer.Surface.Generation;

        layer.Post(ShimMessageCodec.EncodeSurface(0, 0, 1f));

        Assert.Equal(0, layer.Surface.Width);
        Assert.Equal(0, layer.Surface.Height);
        Assert.Equal(before + 1, layer.Surface.Generation);
        Assert.Equal(PageCanvas, layer.Surface.Window);
    }
}
