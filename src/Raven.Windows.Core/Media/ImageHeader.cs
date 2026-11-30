using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Raven.Windows.Core.Media;

/// <summary>The format whose header was read: the decoder of that format, and no other, reads the image.</summary>
public enum ImageKind
{
    /// <summary>No format named: no decoder reads it.</summary>
    None,
    Jpeg,
    Png,
    Gif,
    WebP,
    Bmp,
    Tiff,
    Heif,
    /// <summary>HEIF with AV1 inside (a brand avif or avis).</summary>
    Avif,
}

/// <summary>What the header of an image to send says.</summary>
public readonly record struct ImageHead(uint Width, uint Height, uint Side, ulong Pixels)
{
    /// <summary>One image of these sides; null when a side is 0.</summary>
    public static ImageHead? One(uint width, uint height)
        => width > 0 && height > 0 ? new ImageHead(width, height, Math.Max(width, height), (ulong)width * height) : null;

    /// <summary>The format whose header was read (ImageHeader.Read names it).</summary>
    public ImageKind Kind { get; init; }

    /// <summary>
    /// The decoder reports these sides: no more pixels and no longer a side than the header said
    /// (either way round, for a photo turned by its own metadata).
    /// </summary>
    public bool Matches(int width, int height)
    {
        if (width <= 0 || height <= 0) return false;
        ulong w = (ulong)width, h = (ulong)height;
        return w * h <= Pixels && Math.Max(w, h) <= Side;
    }
}

/// <summary>
/// The sides of an image to send (a photo chosen, dropped or pasted), read from its header before
/// any decoder sees it: the Linux app's imagehead.rs, case for case (the Linux review's M3: an
/// image bomb declares sides no decoder should be asked for). For the formats a photo comes in
/// (JPEG, PNG, GIF, WebP, BMP, TIFF, HEIF and AVIF); any other format is no photo Raven makes
/// ready. Where a file holds several images (frames of a GIF or a WebP, pages of a TIFF, the
/// tiles and thumbnails of a HEIF), the count is of all of them, so no image inside can be larger
/// than the count says. Nothing here trusts a length or reads past the end of the bytes it was
/// given. UI free.
/// </summary>
public static class ImageHeader
{
    /// <summary>
    /// The sides in the header of an image to send, and its format (<see cref="ImageHead.Kind"/>);
    /// null for a format not read here, or a header that does not hold together.
    /// </summary>
    public static ImageHead? Read(ReadOnlySpan<byte> b)
    {
        if (b.StartsWith(JpegStart)) return Of(ImageKind.Jpeg, Jpeg(b));
        if (b.StartsWith(PngStart)) return Of(ImageKind.Png, Png(b));
        if (b.StartsWith("GIF87a"u8) || b.StartsWith("GIF89a"u8)) return Of(ImageKind.Gif, Gif(b));
        if (b.Length >= 12 && b.Slice(0, 4).SequenceEqual("RIFF"u8) && b.Slice(8, 4).SequenceEqual("WEBP"u8)) return Of(ImageKind.WebP, WebP(b));
        if (b.StartsWith("BM"u8)) return Of(ImageKind.Bmp, Bmp(b));
        if (b.StartsWith("II*\0"u8) || b.StartsWith("MM\0*"u8)) return Of(ImageKind.Tiff, Tiff(b));
        if (b.Length >= 8 && b.Slice(4, 4).SequenceEqual("ftyp"u8)) return Heif(b);
        return null;
    }

    /// <summary>The head, named as of <paramref name="kind"/>.</summary>
    private static ImageHead? Of(ImageKind kind, ImageHead? head) => head is ImageHead h ? h with { Kind = kind } : null;

    private static readonly byte[] JpegStart = { 0xFF, 0xD8, 0xFF };
    private static readonly byte[] PngStart = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    // ---------------------------------------------------------------- reading, never past the end

    private static int? Byte(ReadOnlySpan<byte> b, long at) => at >= 0 && at < b.Length ? b[(int)at] : null;

    private static uint? U16BE(ReadOnlySpan<byte> b, long at)
        => at >= 0 && at + 2 <= b.Length ? (uint)((b[(int)at] << 8) | b[(int)at + 1]) : null;

    private static uint? U16LE(ReadOnlySpan<byte> b, long at)
        => at >= 0 && at + 2 <= b.Length ? (uint)(b[(int)at] | (b[(int)at + 1] << 8)) : null;

    private static uint? U32BE(ReadOnlySpan<byte> b, long at)
        => at >= 0 && at + 4 <= b.Length
            ? ((uint)b[(int)at] << 24) | ((uint)b[(int)at + 1] << 16) | ((uint)b[(int)at + 2] << 8) | b[(int)at + 3]
            : null;

    private static uint? U32LE(ReadOnlySpan<byte> b, long at)
        => at >= 0 && at + 4 <= b.Length
            ? b[(int)at] | ((uint)b[(int)at + 1] << 8) | ((uint)b[(int)at + 2] << 16) | ((uint)b[(int)at + 3] << 24)
            : null;

    private static uint? U24LE(ReadOnlySpan<byte> b, long at)
        => at >= 0 && at + 3 <= b.Length ? b[(int)at] | ((uint)b[(int)at + 1] << 8) | ((uint)b[(int)at + 2] << 16) : null;

    /// <summary>The four bytes at <paramref name="at"/> are <paramref name="kind"/>.</summary>
    private static bool Is(ReadOnlySpan<byte> b, long at, ReadOnlySpan<byte> kind)
        => at >= 0 && at + kind.Length <= b.Length && b.Slice((int)at, kind.Length).SequenceEqual(kind);

    /// <summary>The largest of several images, and all their pixels.</summary>
    private sealed class Tally
    {
        private uint _width, _height, _side;
        private ulong _pixels;

        public uint Count { get; private set; }

        /// <summary>False for an image with a side of 0 (the header does not hold together).</summary>
        public bool Add(uint width, uint height)
        {
            if (width == 0 || height == 0) return false;
            ulong area = (ulong)width * height;
            if (area > (ulong)_width * _height)
            {
                _width = width;
                _height = height;
            }
            _side = Math.Max(_side, Math.Max(width, height));
            _pixels = SaturatingAdd(_pixels, area);
            Count++;
            return true;
        }

        public ImageHead? Head() => Count > 0 ? new ImageHead(_width, _height, _side, _pixels) : null;
    }

    private static ulong SaturatingAdd(ulong a, ulong b) => ulong.MaxValue - a < b ? ulong.MaxValue : a + b;

    private static ulong SaturatingMul(ulong a, ulong b) => a != 0 && b > ulong.MaxValue / a ? ulong.MaxValue : a * b;

    // ---------------------------------------------------------------- the formats

    /// <summary>The first frame header of the main image (an Exif thumbnail sits inside an APP1 segment, which is skipped whole).</summary>
    private static ImageHead? Jpeg(ReadOnlySpan<byte> b)
    {
        long at = 2;
        while (true)
        {
            // Fill bytes before a marker.
            while (Byte(b, at) == 0xFF && Byte(b, at + 1) == 0xFF) at++;
            if (Byte(b, at) is not int first || first != 0xFF) return null;
            if (Byte(b, at + 1) is not int marker) return null;
            // Markers without a length.
            if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
            {
                at += 2;
                continue;
            }
            // The image ended, or its data began, before any frame.
            if (marker >= 0xD8 && marker <= 0xDA) return null;
            if (U16BE(b, at + 2) is not uint length || length < 2) return null;
            bool frame = marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC;
            if (frame)
            {
                if (U16BE(b, at + 5) is not uint height || U16BE(b, at + 7) is not uint width) return null;
                return ImageHead.One(width, height);
            }
            at += 2 + length;
        }
    }

    /// <summary>IHDR is the first chunk; an animation (acTL, before the image data) counts each of its frames at that size.</summary>
    private static ImageHead? Png(ReadOnlySpan<byte> b)
    {
        if (U32BE(b, 8) != 13 || !Is(b, 12, "IHDR"u8)) return null;
        if (U32BE(b, 16) is not uint width || U32BE(b, 20) is not uint height) return null;
        if (ImageHead.One(width, height) is not ImageHead head) return null;
        long at = 33;
        while (at + 8 <= b.Length)
        {
            if (U32BE(b, at) is not uint length) return null;
            if (Is(b, at + 4, "acTL"u8))
            {
                if (U32BE(b, at + 8) is not uint frames) return null;
                head = head with { Pixels = SaturatingMul(head.Pixels, Math.Max(frames, 1u)) };
                break;
            }
            if (Is(b, at + 4, "IDAT"u8) || Is(b, at + 4, "IEND"u8)) break;
            at += 12L + length;
        }
        return head;
    }

    /// <summary>The end of a run of GIF data blocks that starts at <paramref name="at"/>; null when it is cut short.</summary>
    private static long? SkipBlocks(ReadOnlySpan<byte> b, long at)
    {
        while (true)
        {
            if (Byte(b, at) is not int n) return null;
            at += 1;
            if (n == 0) return at;
            at += n;
        }
    }

    /// <summary>Every frame, each at least the size of the screen: a decoder lays each frame on the whole screen and keeps them all.</summary>
    private static ImageHead? Gif(ReadOnlySpan<byte> b)
    {
        var t = new Tally();
        if (U16LE(b, 6) is not uint sw || U16LE(b, 8) is not uint sh || sw == 0 || sh == 0) return null;
        if (Byte(b, 10) is not int flags) return null;
        long at = 13;
        if ((flags & 0x80) != 0) at += 3L << ((flags & 7) + 1);
        while (true)
        {
            if (Byte(b, at) is not int block) return null;
            if (block == 0x3B) break;
            if (block == 0x21)
            {
                if (SkipBlocks(b, at + 2) is not long next) return null;
                at = next;
            }
            else if (block == 0x2C)
            {
                // A frame placed past the screen makes the screen larger.
                if (U16LE(b, at + 1) is not uint left || U16LE(b, at + 5) is not uint width
                    || U16LE(b, at + 3) is not uint top || U16LE(b, at + 7) is not uint height)
                    return null;
                if (!t.Add(Math.Max(left + width, sw), Math.Max(top + height, sh))) return null;
                if (Byte(b, at + 9) is not int frameFlags) return null;
                at += 10;
                if ((frameFlags & 0x80) != 0) at += 3L << ((frameFlags & 7) + 1);
                // LZW code size, then the image's data blocks.
                if (SkipBlocks(b, at + 1) is not long next) return null;
                at = next;
            }
            else
            {
                return null;
            }
            if (t.Count > 100_000) return null;
        }
        return t.Head();
    }

    /// <summary>A lossy or lossless still, or the canvas of an extended one (each frame of an animation counted at the canvas's size).</summary>
    private static ImageHead? WebP(ReadOnlySpan<byte> b)
    {
        const long data = 20;
        if (b.Length < 16) return null;
        if (Is(b, 12, "VP8 "u8))
        {
            if (Byte(b, data + 3) != 0x9D || Byte(b, data + 4) != 0x01 || Byte(b, data + 5) != 0x2A) return null;
            if (U16LE(b, data + 6) is not uint w || U16LE(b, data + 8) is not uint h) return null;
            return ImageHead.One(w & 0x3FFF, h & 0x3FFF);
        }
        if (Is(b, 12, "VP8L"u8))
        {
            if (Byte(b, data) is not int signature || signature != 0x2F) return null;
            if (U32LE(b, data + 1) is not uint v) return null;
            return ImageHead.One((v & 0x3FFF) + 1, ((v >> 14) & 0x3FFF) + 1);
        }
        if (Is(b, 12, "VP8X"u8))
        {
            if (U24LE(b, data + 4) is not uint w || U24LE(b, data + 7) is not uint h) return null;
            ulong frames = 0;
            long at = 12;
            while (at + 8 <= b.Length)
            {
                if (U32LE(b, at + 4) is not uint size) return null;
                if (Is(b, at, "ANMF"u8)) frames++;
                at += 8L + size + (size & 1);
            }
            if (ImageHead.One(w + 1, h + 1) is not ImageHead head) return null;
            return head with { Pixels = SaturatingMul(head.Pixels, Math.Max(frames, 1UL)) };
        }
        return null;
    }

    private static ImageHead? Bmp(ReadOnlySpan<byte> b)
    {
        if (U32LE(b, 14) is not uint dib) return null;
        if (dib == 12)
        {
            if (U16LE(b, 18) is not uint w12 || U16LE(b, 20) is not uint h12) return null;
            return ImageHead.One(w12, h12);
        }
        if (dib < 40) return null;
        if (U32LE(b, 18) is not uint wRaw || U32LE(b, 22) is not uint hRaw) return null;
        int w = unchecked((int)wRaw);
        int h = unchecked((int)hRaw);
        if (w <= 0 || h == int.MinValue) return null;
        return ImageHead.One((uint)w, (uint)Math.Abs(h));
    }

    /// <summary>Every page in the chain of image directories.</summary>
    private static ImageHead? Tiff(ReadOnlySpan<byte> b)
    {
        bool le = b[0] == (byte)'I';
        uint? R16(ReadOnlySpan<byte> s, long at) => le ? U16LE(s, at) : U16BE(s, at);
        uint? R32(ReadOnlySpan<byte> s, long at) => le ? U32LE(s, at) : U32BE(s, at);
        var t = new Tally();
        if (R32(b, 4) is not uint first) return null;
        long ifd = first;
        var seen = new List<long>();
        while (ifd != 0)
        {
            if (seen.Contains(ifd) || seen.Count >= 64) return null;
            seen.Add(ifd);
            if (R16(b, ifd) is not uint n) return null;
            uint w = 0, h = 0;
            for (long i = 0; i < n; i++)
            {
                long e = ifd + 2 + i * 12;
                if (R16(b, e) is not uint tag || R16(b, e + 2) is not uint type) return null;
                uint value;
                if (type == 3)
                {
                    if (R16(b, e + 8) is not uint v16) return null;
                    value = v16;
                }
                else if (type == 4)
                {
                    if (R32(b, e + 8) is not uint v32) return null;
                    value = v32;
                }
                else
                {
                    continue;
                }
                if (tag == 256) w = value;
                else if (tag == 257) h = value;
            }
            if (!t.Add(w, h)) return null;
            if (R32(b, ifd + 2 + n * 12L) is not uint next) return null;
            ifd = next;
        }
        return t.Head();
    }

    /// <summary>One ISO media box: its type's place, where its content starts and where it ends; null when it does not fit in <paramref name="end"/>.</summary>
    private static (long Kind, long Start, long Stop)? Boxed(ReadOnlySpan<byte> b, long at, long end)
    {
        if (U32BE(b, at) is not uint size32) return null;
        if (at + 8 > b.Length) return null;
        long start;
        ulong size;
        if (size32 == 0)
        {
            start = at + 8;
            size = (ulong)(end - at);
        }
        else if (size32 == 1)
        {
            if (U32BE(b, at + 8) is not uint hi || U32BE(b, at + 12) is not uint lo) return null;
            start = at + 16;
            size = ((ulong)hi << 32) | lo;
        }
        else
        {
            start = at + 8;
            size = size32;
        }
        if (size > (ulong)(end - at) || (ulong)(start - at) > size) return null;
        return (at + 4, start, at + (long)size);
    }

    /// <summary>The brands a photo comes in (HEIF and AVIF).</summary>
    private static bool KnownBrand(ReadOnlySpan<byte> c)
        => c.SequenceEqual("heic"u8) || c.SequenceEqual("heix"u8) || c.SequenceEqual("heim"u8) || c.SequenceEqual("heis"u8)
            || c.SequenceEqual("mif1"u8) || c.SequenceEqual("msf1"u8) || c.SequenceEqual("avif"u8) || c.SequenceEqual("avis"u8);

    /// <summary>
    /// The spatial extents of every image item (meta, iprp, ipco, ispe): the primary image, its grid,
    /// tiles and thumbnails. AVIF where a brand says avif or avis, else HEIF.
    /// </summary>
    private static ImageHead? Heif(ReadOnlySpan<byte> b)
    {
        (long Kind, long Start, long Stop)? ftyp = Boxed(b, 0, b.Length);
        if (ftyp is null) return null;
        long start = ftyp.Value.Start;
        long ftypEnd = ftyp.Value.Stop;
        ImageKind kind = ImageKind.None;
        for (long c = start; c < ftypEnd; c += 4)
        {
            ReadOnlySpan<byte> brand = b.Slice((int)c, (int)Math.Min(4, ftypEnd - c));
            if (brand.SequenceEqual("avif"u8) || brand.SequenceEqual("avis"u8))
            {
                kind = ImageKind.Avif;
                break;
            }
            if (KnownBrand(brand)) kind = ImageKind.Heif;
        }
        if (kind == ImageKind.None) return null;
        var t = new Tally();
        long at = ftypEnd;
        int boxes = 0;
        while (at < b.Length)
        {
            (long Kind, long Start, long Stop)? box = Boxed(b, at, b.Length);
            if (box is null) return null;
            boxes++;
            if (boxes > 10_000) return null;
            if (Is(b, box.Value.Kind, "meta"u8))
            {
                // A full box: version and flags, then its children.
                if (!FindIspe(b, box.Value.Start + 4, box.Value.Stop, 0, t)) return null;
            }
            at = box.Value.Stop;
        }
        return Of(kind, t.Head());
    }

    private static bool FindIspe(ReadOnlySpan<byte> b, long at, long end, int depth, Tally t)
    {
        if (depth > 4) return false;
        while (at < end)
        {
            (long Kind, long Start, long Stop)? box = Boxed(b, at, end);
            if (box is null) return false;
            (long kind, long start, long stop) = box.Value;
            if (Is(b, kind, "iprp"u8) || Is(b, kind, "ipco"u8))
            {
                if (!FindIspe(b, start, stop, depth + 1, t)) return false;
            }
            else if (Is(b, kind, "ispe"u8))
            {
                if (U32BE(b, start + 4) is not uint w || U32BE(b, start + 8) is not uint h) return false;
                if (!t.Add(w, h)) return false;
            }
            if (t.Count > 10_000) return false;
            at = stop;
        }
        return true;
    }
}

/// <summary>
/// The bytes of an image to send whose header was read and whose pixels fit: the only way to the
/// decoder (the window decodes nothing else), so no later code can hand it bytes that were not
/// counted first. The Linux app's imagehead::Checked.
/// </summary>
public sealed class CheckedImage
{
    private readonly byte[] _bytes;

    private CheckedImage(byte[] bytes, ImageHead head)
    {
        _bytes = bytes;
        Head = head;
    }

    public ImageHead Head { get; }

    public int Length => _bytes.Length;

    /// <summary>
    /// Null when the bytes are empty or more than <paramref name="maxBytes"/>, of a format not read
    /// here, or when their header counts more than <paramref name="maxPixels"/>. The bytes are copied:
    /// nothing changes them after the count.
    /// </summary>
    public static CheckedImage? From(ReadOnlySpan<byte> bytes, long maxBytes, ulong maxPixels)
        => Counted(bytes, maxBytes, maxPixels) is ImageHead head ? new CheckedImage(bytes.ToArray(), head) : null;

    /// <summary>The head of bytes that fit; null when they are empty or more than <paramref name="maxBytes"/>, of a format not read here, or count more than <paramref name="maxPixels"/>.</summary>
    private static ImageHead? Counted(ReadOnlySpan<byte> bytes, long maxBytes, ulong maxPixels)
    {
        if (bytes.IsEmpty || bytes.Length > maxBytes) return null;
        return ImageHeader.Read(bytes) is ImageHead head && head.Pixels <= maxPixels ? head : null;
    }

    /// <summary>The same for an array (so async code holds no span).</summary>
    public static CheckedImage? From(byte[] bytes, long maxBytes, ulong maxPixels) => From(bytes.AsSpan(), maxBytes, maxPixels);

    /// <summary>A photo to send: at most 100 MiB and 120,000,000 pixels.</summary>
    public static CheckedImage? ForSending(byte[] bytes) => From(bytes, PhotoRules.SendMaxFile, (ulong)PhotoRules.SendMaxPixels);

    /// <summary>
    /// Reads a picked, dropped or pasted image whole, at most 100 MiB (a longer one is not read
    /// past that), and counts its pixels: null when it is no photo Raven makes ready. A stream that
    /// knows its length (a file, the clipboard's image data) is refused when that is over the limit
    /// before a byte is read, and is read into one buffer of that length, which is kept as it is: the
    /// image is held once. One that does not know it is read piece by piece and copied once.
    /// </summary>
    public static async Task<CheckedImage?> ReadAsync(Stream stream, CancellationToken ct = default)
    {
        if (stream.CanSeek)
        {
            long left = stream.Length - stream.Position;
            if (left <= 0 || left > PhotoRules.SendMaxFile) return null;
            byte[] whole = new byte[(int)left];
            int at = 0;
            while (at < whole.Length)
            {
                int read = await stream.ReadAsync(whole.AsMemory(at), ct).ConfigureAwait(false);
                if (read == 0) return null; // shorter than it said: it changed while it was read
                at += read;
            }
            return Owned(whole);
        }
        using var all = new MemoryStream();
        byte[] piece = new byte[81_920];
        while (true)
        {
            int read = await stream.ReadAsync(piece.AsMemory(0, piece.Length), ct).ConfigureAwait(false);
            if (read == 0) break;
            if (all.Length + read > PhotoRules.SendMaxFile) return null;
            all.Write(piece, 0, read);
        }
        return Copied(all);
    }

    /// <summary>A buffer read here that nothing else holds: counted, and kept without a copy.</summary>
    private static CheckedImage? Owned(byte[] whole)
        => Counted(whole, PhotoRules.SendMaxFile, (ulong)PhotoRules.SendMaxPixels) is ImageHead head ? new CheckedImage(whole, head) : null;

    /// <summary>What was read into <paramref name="all"/>, counted, then copied once from its buffer.</summary>
    private static CheckedImage? Copied(MemoryStream all)
        => From(all.GetBuffer().AsSpan(0, (int)all.Length), PhotoRules.SendMaxFile, (ulong)PhotoRules.SendMaxPixels);

    /// <summary>The bytes for the decoder, as a stream that cannot change them.</summary>
    public Stream OpenRead() => new MemoryStream(_bytes, writable: false);
}
