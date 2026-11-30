using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Raven.Windows.Core.Media;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Raven.Windows.Helpers;

/// <summary>
/// The pixels of the photo screens (Windows.Graphics.Imaging, WIC). A friend's photo, a preview or
/// a picture reaches a decoder only as a <see cref="CheckedJpeg"/> (the strict check passed), and
/// only the JPEG decoder sees it, at the size it is shown; the decoder must read the sides the check
/// read, or nothing is shown. What a screen shows is a copy of the pixels in a WriteableBitmap, kept
/// only in memory (MediaKeeper).
/// </summary>
internal static class Pixels
{
    /// <summary>A decoded image as a screen shows it, and its sides in pixels (what it costs in memory).</summary>
    public sealed record Shown(ImageSource Source, int Width, int Height)
    {
        public long Cost => PhotoRules.PixelBytes(Width, Height);
    }

    /// <summary>A checked JPEG decoded at <paramref name="width"/> by <paramref name="height"/> px, for the screen (UI thread); null when it could not be.</summary>
    public static async Task<Shown?> JpegAsync(CheckedJpeg jpeg, int width, int height)
    {
        SoftwareBitmap? bitmap = await DecodeJpegAsync(jpeg, width, height);
        if (bitmap is null) return null;
        using (bitmap)
        {
            return Show(bitmap);
        }
    }

    /// <summary>
    /// A checked JPEG decoded by the JPEG decoder only (never another one), scaled to
    /// <paramref name="width"/> by <paramref name="height"/> px (never larger than its own pixels):
    /// null when the decoder reads other sides than the check did (CheckedJpeg.DecodedMatches), or fails.
    /// </summary>
    public static async Task<SoftwareBitmap?> DecodeJpegAsync(CheckedJpeg jpeg, int width, int height)
    {
        try
        {
            using Stream bytes = jpeg.OpenRead();
            using IRandomAccessStream stream = bytes.AsRandomAccessStream();
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(BitmapDecoder.JpegDecoderId, stream);
            if (!jpeg.DecodedMatches((int)decoder.PixelWidth, (int)decoder.PixelHeight)) return null;
            var transform = new BitmapTransform
            {
                ScaledWidth = (uint)Math.Clamp(width, 1, jpeg.Shape.Width),
                ScaledHeight = (uint)Math.Clamp(height, 1, jpeg.Shape.Height),
                InterpolationMode = BitmapInterpolationMode.Fant,
            };
            return await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Raven: a photo could not be decoded: " + ex.Message);
            return null;
        }
    }

    /// <summary>The pixels copied into an image the screen shows (UI thread); the bitmap may go afterwards.</summary>
    public static Shown Show(SoftwareBitmap bitmap)
    {
        var shown = new WriteableBitmap(bitmap.PixelWidth, bitmap.PixelHeight);
        bitmap.CopyToBuffer(shown.PixelBuffer);
        shown.Invalidate();
        return new Shown(shown, bitmap.PixelWidth, bitmap.PixelHeight);
    }

    /// <summary>Pixels a point on this screen, 1 to 3 (DecodeSize clamps it too).</summary>
    public static int Scale(Microsoft.UI.Xaml.XamlRoot? root)
        => Math.Clamp((int)Math.Ceiling(root?.RasterizationScale ?? 1.0), 1, 3);
}
