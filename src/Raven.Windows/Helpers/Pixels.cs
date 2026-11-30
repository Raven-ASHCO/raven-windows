using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Raven.Windows.Core.Media;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace Raven.Windows.Helpers;

/// <summary>
/// The pixels of the photo screens (Windows.Graphics.Imaging, WIC). A friend's photo, a preview or
/// a picture reaches a decoder only as a <see cref="CheckedJpeg"/> (the strict check passed), and
/// only the JPEG decoder sees it, at the size it is shown; the decoder must read the sides the check
/// read, or nothing is shown. What a screen shows is a copy of the pixels in a WriteableBitmap, kept
/// only in memory (MediaKeeper). A picture of this computer to send (chosen, dropped or pasted) is
/// counted from its header first (CheckedImage) and decoded by the decoder of its kind only when
/// that decoder reads no more than the header said; what goes is a JPEG drawn anew from its pixels.
/// A photo chosen for your picture is read the same way, then stands upright under Move and zoom's
/// round window (<see cref="CropPhoto"/>), and your picture is drawn anew from the square cut from it.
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

    /// <summary>
    /// Pixels written as a new JPEG at <paramref name="quality"/> (1 to 100) by the JPEG encoder,
    /// in memory only, no thumbnail: what Save writes and what a photo to send is made of. Null
    /// when it could not be encoded. The caller makes it bare (JpegCheck) before it goes anywhere.
    /// </summary>
    public static async Task<byte[]?> EncodeJpegAsync(SoftwareBitmap bitmap, int quality, int width = 0, int height = 0,
        BitmapRotation rotation = BitmapRotation.None, BitmapFlip flip = BitmapFlip.None)
    {
        try
        {
            using var stream = new InMemoryRandomAccessStream();
            var options = new BitmapPropertySet
            {
                { "ImageQuality", new BitmapTypedValue((float)(Math.Clamp(quality, 1, 100) / 100.0), PropertyType.Single) },
            };
            BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, stream, options);
            encoder.SetSoftwareBitmap(bitmap);
            // Scaled, then mirrored, then turned (the order of a WIC transform).
            if (width > 0 && height > 0 && (width != bitmap.PixelWidth || height != bitmap.PixelHeight))
            {
                encoder.BitmapTransform.ScaledWidth = (uint)width;
                encoder.BitmapTransform.ScaledHeight = (uint)height;
                encoder.BitmapTransform.InterpolationMode = BitmapInterpolationMode.Fant;
            }
            encoder.BitmapTransform.Flip = flip;
            encoder.BitmapTransform.Rotation = rotation;
            encoder.IsThumbnailGenerated = false;
            await encoder.FlushAsync();
            if (stream.Size == 0 || stream.Size > int.MaxValue) return null;
            uint size = (uint)stream.Size;
            using var reader = new DataReader(stream.GetInputStreamAt(0));
            if (await reader.LoadAsync(size) != size) return null;
            var bytes = new byte[size];
            reader.ReadBytes(bytes);
            return bytes;
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Raven: a photo could not be encoded: " + ex.Message);
            return null;
        }
    }

    /// <summary>
    /// A picture to send (chosen, dropped or pasted), counted first (CheckedImage: the sides in its
    /// header, within 120,000,000 pixels and 100 MiB): decoded by the decoder of its kind (the
    /// format whose header was read, <see cref="DecoderOf"/>; never one Windows picks from the
    /// bytes) only when that decoder reads no more than the header said (ImageHead.Matches), its
    /// first frame, at most <paramref name="longSide"/> px on its long side, in sRGB, its clear
    /// parts on white (a JPEG has none). Null when it could not be. Memory only; nothing of its file
    /// (its name, its metadata) goes further than its pixels and how it stands upright.
    /// </summary>
    public static async Task<Upright?> UprightAsync(CheckedImage image, int longSide)
    {
        if (DecoderOf(image.Head.Kind) is not Guid decoderId) return null;
        try
        {
            using Stream bytes = image.OpenRead();
            using IRandomAccessStream stream = bytes.AsRandomAccessStream();
            BitmapDecoder decoder = await BitmapDecoder.CreateAsync(decoderId, stream);
            int width = (int)decoder.PixelWidth;
            int height = (int)decoder.PixelHeight;
            if (!image.Head.Matches(width, height)) return null;
            (int w, int h) = PhotoRules.FitLongSide(width, height, longSide);
            var transform = new BitmapTransform
            {
                ScaledWidth = (uint)w,
                ScaledHeight = (uint)h,
                InterpolationMode = BitmapInterpolationMode.Fant,
            };
            SoftwareBitmap decoded = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
                ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.ColorManageToSRgb);
            (int degrees, bool mirror) = PhotoRules.Orientation(await OrientationAsync(decoder));
            SoftwareBitmap flat = OnWhite(decoded);
            if (!ReferenceEquals(flat, decoded)) decoded.Dispose();
            return new Upright(flat, degrees, mirror);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Raven: a picture to send could not be read: " + ex.Message);
            return null;
        }
    }

    /// <summary>
    /// The decoder of the format whose header was read (ImageHeader): a camera's raw file that
    /// starts as a TIFF goes to the TIFF decoder, never to a raw codec. AVIF is HEIF with AV1
    /// inside, read by Windows' HEIF decoder where the AV1 extension is installed; where it is not,
    /// the decoder fails and the picture is not readable. Null for no format.
    /// </summary>
    private static Guid? DecoderOf(ImageKind kind) => kind switch
    {
        ImageKind.Jpeg => BitmapDecoder.JpegDecoderId,
        ImageKind.Png => BitmapDecoder.PngDecoderId,
        ImageKind.Gif => BitmapDecoder.GifDecoderId,
        ImageKind.WebP => BitmapDecoder.WebpDecoderId,
        ImageKind.Bmp => BitmapDecoder.BmpDecoderId,
        ImageKind.Tiff => BitmapDecoder.TiffDecoderId,
        ImageKind.Heif or ImageKind.Avif => BitmapDecoder.HeifDecoderId,
        _ => null,
    };

    /// <summary>The picture's EXIF orientation, 1 when its kind of file or the file has none.</summary>
    private static async Task<int> OrientationAsync(BitmapDecoder decoder)
    {
        const string Key = "System.Photo.Orientation";
        try
        {
            BitmapPropertySet found = await decoder.BitmapProperties.GetPropertiesAsync(new[] { Key });
            if (found.TryGetValue(Key, out BitmapTypedValue? value) && value?.Value is object v)
                return Convert.ToInt32(v, CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
            // No metadata of this kind in this kind of file.
        }
        return 1;
    }

    /// <summary>The pixels over white: a clear or half clear pixel takes white behind it, as a JPEG shows it. The same bitmap when every pixel is solid.</summary>
    private static SoftwareBitmap OnWhite(SoftwareBitmap bitmap)
    {
        int width = bitmap.PixelWidth;
        int height = bitmap.PixelHeight;
        var pixels = new byte[4L * width * height];
        bitmap.CopyToBuffer(pixels.AsBuffer());
        bool clear = false;
        for (int i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] == 255) continue;
            clear = true;
            // Premultiplied: over white, each colour gains what the pixel lacks of solid.
            int lack = 255 - pixels[i];
            pixels[i - 3] = (byte)Math.Min(255, pixels[i - 3] + lack);
            pixels[i - 2] = (byte)Math.Min(255, pixels[i - 2] + lack);
            pixels[i - 1] = (byte)Math.Min(255, pixels[i - 1] + lack);
            pixels[i] = 255;
        }
        return clear
            ? SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied)
            : bitmap;
    }

    /// <summary>
    /// A picture to send, decoded once (<see cref="UprightAsync"/>), and how it stands upright: each
    /// step of PhotoSender draws it from here, upright, at its side and quality. Memory only; it
    /// goes when the photo is made.
    /// </summary>
    public sealed class Upright : IDisposable
    {
        private readonly SoftwareBitmap _bitmap;
        private readonly int _degrees;
        private readonly bool _mirror;

        /// <param name="degrees">Turned this far clockwise (0, 90, 180 or 270) after the mirror, to stand upright (PhotoRules.Orientation).</param>
        internal Upright(SoftwareBitmap bitmap, int degrees, bool mirror)
        {
            _bitmap = bitmap;
            _degrees = degrees;
            _mirror = mirror;
        }

        /// <summary>PhotoSender.Encode: upright, its long side at most <paramref name="side"/> px, at <paramref name="quality"/>.</summary>
        public Task<byte[]?> EncodeAsync(int side, int quality, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            (int w, int h) = PhotoRules.FitLongSide(_bitmap.PixelWidth, _bitmap.PixelHeight, side);
            BitmapRotation rotation = _degrees switch
            {
                90 => BitmapRotation.Clockwise90Degrees,
                180 => BitmapRotation.Clockwise180Degrees,
                270 => BitmapRotation.Clockwise270Degrees,
                _ => BitmapRotation.None,
            };
            return EncodeJpegAsync(_bitmap, quality, w, h, rotation, _mirror ? BitmapFlip.Horizontal : BitmapFlip.None);
        }

        /// <summary>
        /// Its pixels stood upright (PhotoRules.StandUpright: the mirror, then the turn, off the UI
        /// thread), as Move and zoom shows and cuts them. UI thread: the window's image is made here.
        /// </summary>
        public async Task<CropPhoto> StandAsync()
        {
            int width = _bitmap.PixelWidth;
            int height = _bitmap.PixelHeight;
            var stored = new byte[4 * width * height];
            _bitmap.CopyToBuffer(stored.AsBuffer());
            int degrees = _degrees;
            bool mirror = _mirror;
            (byte[] Pixels, int Width, int Height) upright = await Task.Run(() =>
            {
                uint[] stood = PhotoRules.StandUpright<uint>(MemoryMarshal.Cast<byte, uint>(stored.AsSpan()), width, height, degrees, mirror,
                    out int w, out int h);
                return (MemoryMarshal.AsBytes(stood.AsSpan()).ToArray(), w, h);
            });
            return new CropPhoto(upright.Pixels, upright.Width, upright.Height);
        }

        public void Dispose() => _bitmap.Dispose();
    }

    /// <summary>
    /// The photo chosen for your picture, upright, as it stands under Move and zoom's round window:
    /// its pixels (BGRA, solid, at most 2,048 px on the long side) and the image the window shows,
    /// in memory only and outside the keeper's count (one at a time, while Move and zoom is open).
    /// Disposed when the window closes: both go.
    /// </summary>
    public sealed class CropPhoto : IDisposable
    {
        private byte[]? _pixels;

        internal CropPhoto(byte[] pixels, int width, int height)
        {
            _pixels = pixels;
            Width = width;
            Height = height;
            using SoftwareBitmap bitmap = SoftwareBitmap.CreateCopyFromBuffer(pixels.AsBuffer(), BitmapPixelFormat.Bgra8, width, height,
                BitmapAlphaMode.Premultiplied);
            Source = Show(bitmap).Source;
        }

        public int Width { get; }

        public int Height { get; }

        /// <summary>What the round window shows; null once the photo went.</summary>
        public ImageSource? Source { get; private set; }

        /// <summary>The square under the round window (PictureCrop.Cut) as pixels of its own; null for a square outside the photo, or once it went.</summary>
        public SoftwareBitmap? Cut((int X, int Y, int Side) square)
        {
            (int x, int y, int side) = square;
            if (_pixels is null || side < 1 || x < 0 || y < 0 || x + side > Width || y + side > Height) return null;
            var cut = new byte[4 * side * side];
            for (int row = 0; row < side; row++)
                // System's Buffer, not Windows.Storage.Streams.Buffer.
                System.Buffer.BlockCopy(_pixels, ((y + row) * Width + x) * 4, cut, row * side * 4, side * 4);
            return SoftwareBitmap.CreateCopyFromBuffer(cut.AsBuffer(), BitmapPixelFormat.Bgra8, side, side, BitmapAlphaMode.Premultiplied);
        }

        public void Dispose()
        {
            _pixels = null;
            Source = null;
        }
    }

    /// <summary>
    /// Your picture from the square cut under the round window (PhotoSender.MakePictureAsync draws
    /// it at each of the iPhone's steps, square, and its preview): null when it could not be.
    /// </summary>
    public static async Task<(CheckedJpeg Picture, CheckedJpeg Preview)?> PictureAsync(CropPhoto photo, (int X, int Y, int Side) square)
    {
        if (photo.Cut(square) is not { } cut) return null;
        using (cut)
        {
            return await PhotoSender.MakePictureAsync((side, quality, ct) =>
            {
                ct.ThrowIfCancellationRequested();
                return EncodeJpegAsync(cut, quality, side, side);
            });
        }
    }

    /// <summary>A picture file of this computer, read whole (at most 100 MiB) and counted from its header; null when it is no photo Raven makes ready.</summary>
    public static async Task<CheckedImage?> ReadFileAsync(string path)
    {
        try
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81_920, useAsync: true);
            return await CheckedImage.ReadAsync(stream);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Raven: a picture file could not be read: " + ex.Message);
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
