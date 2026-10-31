namespace WheelConvt.Core.Tools;

/// <summary>An aspect ratio lock for the crop selector, e.g. 16:9.</summary>
public readonly record struct CropAspect(int Width, int Height)
{
    public bool IsValid => Width is >= 1 and <= CropParameters.MaxAspectTerm && Height is >= 1 and <= CropParameters.MaxAspectTerm;
}

/// <summary>
/// The crop selector's rectangle (PHASE2_PLAN.md section 2, T9), always in <b>upright source pixels</b>:
/// what the user sees after EXIF orientation, at the image's real size, not the preview's. Pure state;
/// the window only draws it and turns pointer and key input into these calls. Every operation keeps the
/// rectangle inside the image and at least 1 × 1 pixel, and keeps the aspect lock when one is set.
/// </summary>
public sealed class CropSelection
{
    public CropSelection(int imageWidth, int imageHeight)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(imageWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(imageHeight, 1);
        ImageWidth = imageWidth;
        ImageHeight = imageHeight;
        Width = imageWidth;
        Height = imageHeight;
    }

    public int ImageWidth { get; }

    public int ImageHeight { get; }

    public int X { get; private set; }

    public int Y { get; private set; }

    public int Width { get; private set; }

    public int Height { get; private set; }

    public CropAspect? Aspect { get; private set; }

    /// <summary>True when the rectangle is the whole image (cropping would change nothing).</summary>
    public bool IsWholeImage => X == 0 && Y == 0 && Width == ImageWidth && Height == ImageHeight;

    /// <summary>A preview coordinate (0 … <paramref name="previewSide"/>) in source pixels.</summary>
    public static double FromPreview(double value, int previewSide, int imageSide) =>
        previewSide <= 0 ? 0 : value * imageSide / previewSide;

    /// <summary>A source coordinate in preview pixels.</summary>
    public static double ToPreview(double value, int previewSide, int imageSide) =>
        imageSide <= 0 ? 0 : value * previewSide / imageSide;

    /// <summary>Locks (or with null, unlocks) the aspect ratio: the largest rectangle of that shape that
    /// fits the image, centred where the current one is centred.</summary>
    public void SetAspect(CropAspect? aspect)
    {
        if (aspect is { IsValid: false })
        {
            throw new ArgumentOutOfRangeException(nameof(aspect));
        }

        Aspect = aspect;
        if (aspect is not { } a)
        {
            return;
        }

        var cx = X + (Width / 2.0);
        var cy = Y + (Height / 2.0);
        double w = ImageWidth, h = ImageWidth * (double)a.Height / a.Width;
        if (h > ImageHeight)
        {
            h = ImageHeight;
            w = ImageHeight * (double)a.Width / a.Height;
        }

        Place(cx - (w / 2), cy - (h / 2), w, h);
    }

    /// <summary>
    /// Typed values (the X/Y/W/H boxes), clamped into the image; the value just typed wins. With
    /// <paramref name="keepPosition"/> (a left or top value was typed), the position stays and the size
    /// shrinks to fit; otherwise (a width or height was typed) the size stays and the position moves back.
    /// With an aspect lock, the height follows the width.
    /// </summary>
    public void Set(int x, int y, int width, int height, bool keepPosition = false)
    {
        if (keepPosition)
        {
            x = Math.Clamp(x, 0, ImageWidth - 1);
            y = Math.Clamp(y, 0, ImageHeight - 1);
            width = Math.Min(width, ImageWidth - x);
            height = Math.Min(height, ImageHeight - y);
            if (Aspect is { } lockAspect)
            {
                // Largest size of that shape that still fits from this corner.
                var w = Math.Clamp(width, 1, ImageWidth - x);
                var h = (int)Math.Round(w * (double)lockAspect.Height / lockAspect.Width, MidpointRounding.AwayFromZero);
                if (h > ImageHeight - y)
                {
                    h = ImageHeight - y;
                    w = (int)Math.Round(h * (double)lockAspect.Width / lockAspect.Height, MidpointRounding.AwayFromZero);
                }

                Width = Math.Clamp(w, 1, ImageWidth - x);
                Height = Math.Clamp(h, 1, ImageHeight - y);
                X = x;
                Y = y;
                return;
            }
        }

        width = Math.Clamp(width, 1, ImageWidth);
        if (Aspect is { } a)
        {
            height = (int)Math.Round(width * (double)a.Height / a.Width, MidpointRounding.AwayFromZero);
            if (height > ImageHeight)
            {
                height = ImageHeight;
                width = (int)Math.Round(height * (double)a.Width / a.Height, MidpointRounding.AwayFromZero);
            }
        }

        height = Math.Clamp(height, 1, ImageHeight);
        width = Math.Clamp(width, 1, ImageWidth);
        Width = width;
        Height = height;
        X = Math.Clamp(x, 0, ImageWidth - width);
        Y = Math.Clamp(y, 0, ImageHeight - height);
    }

    /// <summary>A drag from an anchor point to the pointer (source pixels; either may lie outside the
    /// image). With an aspect lock, the rectangle grows from the anchor towards the pointer and shrinks
    /// to fit the room on that side.</summary>
    public void Draw(double anchorX, double anchorY, double pointerX, double pointerY)
    {
        var ax = Math.Clamp(anchorX, 0, ImageWidth);
        var ay = Math.Clamp(anchorY, 0, ImageHeight);
        var px = Math.Clamp(pointerX, 0, ImageWidth);
        var py = Math.Clamp(pointerY, 0, ImageHeight);
        var right = px >= ax;
        var down = py >= ay;
        double w = Math.Abs(px - ax), h = Math.Abs(py - ay);
        if (Aspect is { } a)
        {
            var hFromW = w * a.Height / a.Width;
            if (hFromW >= h)
            {
                h = hFromW;
            }
            else
            {
                w = h * a.Width / a.Height;
            }

            var roomW = right ? ImageWidth - ax : ax;
            var roomH = down ? ImageHeight - ay : ay;
            var k = Math.Min(1, Math.Min(w > 0 ? roomW / w : 1, h > 0 ? roomH / h : 1));
            w *= k;
            h *= k;
        }

        Place(right ? ax : ax - w, down ? ay : ay - h, w, h);
    }

    /// <summary>Moves the rectangle (arrow keys, or dragging inside it), stopping at the image edges.</summary>
    public void MoveBy(int dx, int dy)
    {
        X = Math.Clamp(X + dx, 0, ImageWidth - Width);
        Y = Math.Clamp(Y + dy, 0, ImageHeight - Height);
    }

    /// <summary>Grows or shrinks from the top-left corner (Shift+arrow keys). With an aspect lock the
    /// height follows the width; a change that wouldn't fit is ignored.</summary>
    public void ResizeBy(int dw, int dh)
    {
        int w = Width + dw, h = Height + dh;
        if (Aspect is { } a)
        {
            if (dw == 0)
            {
                w = (int)Math.Round((Height + dh) * (double)a.Width / a.Height, MidpointRounding.AwayFromZero);
            }

            h = (int)Math.Round(w * (double)a.Height / a.Width, MidpointRounding.AwayFromZero);
        }

        if (w < 1 || h < 1 || X + w > ImageWidth || Y + h > ImageHeight)
        {
            return;
        }

        Width = w;
        Height = h;
    }

    public CropParameters ToParameters() => CropParameters.Rectangle(X, Y, Width, Height);

    private void Place(double x, double y, double w, double h)
    {
        var width = Math.Clamp((int)Math.Round(w, MidpointRounding.AwayFromZero), 1, ImageWidth);
        var height = Math.Clamp((int)Math.Round(h, MidpointRounding.AwayFromZero), 1, ImageHeight);
        Width = width;
        Height = height;
        X = Math.Clamp((int)Math.Round(x, MidpointRounding.AwayFromZero), 0, ImageWidth - width);
        Y = Math.Clamp((int)Math.Round(y, MidpointRounding.AwayFromZero), 0, ImageHeight - height);
    }
}
