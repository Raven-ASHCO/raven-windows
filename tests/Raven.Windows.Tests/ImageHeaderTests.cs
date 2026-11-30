using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Media;

namespace Raven.Windows.Tests;

/// <summary>
/// The header of an image to send, read before any decoder sees it: case for case as the Linux
/// app's imagehead.rs tests it, then the cases of round W1 (big endian TIFF, the old BMP header,
/// a PNG cut inside its animation chunk, a 64 bit HEIF box, a nest too deep, a fuzz), and those of
/// round W3 (the format each head names).
/// </summary>
[TestClass]
public sealed class ImageHeaderTests
{
    private static byte[] Cat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    private static byte[] B(params int[] values) => values.Select(v => (byte)v).ToArray();

    private static byte[] A(string ascii) => Encoding.ASCII.GetBytes(ascii);

    private static byte[] Be16(int v) => B((v >> 8) & 0xFF, v & 0xFF);

    private static byte[] Be32(uint v) => B((int)(v >> 24), (int)((v >> 16) & 0xFF), (int)((v >> 8) & 0xFF), (int)(v & 0xFF));

    private static byte[] Le16(int v) => B(v & 0xFF, (v >> 8) & 0xFF);

    private static byte[] Le32(uint v) => B((int)(v & 0xFF), (int)((v >> 8) & 0xFF), (int)((v >> 16) & 0xFF), (int)(v >> 24));

    private static byte[] Le32(int v) => Le32(unchecked((uint)v));

    private static ImageHead Read(byte[] bytes) => ImageHeader.Read(bytes) ?? throw new AssertFailedException("no head was read");

    private static byte[] PngHead(uint w, uint h)
        => Cat(B(0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A), B(0, 0, 0, 0x0D), A("IHDR"), Be32(w), Be32(h), B(8, 2, 0, 0, 0, 0, 0, 0, 0));

    /// <summary>A PNG of 1,000 by 1,000 that says it has 120 frames.</summary>
    private static byte[] Apng()
        => Cat(PngHead(1_000, 1_000), B(0, 0, 0, 8), A("acTL"), B(0, 0, 0, 0x78, 0, 0, 0, 0, 0, 0, 0, 0), B(0, 0, 0, 0), A("IDAT"), B(0, 0, 0, 0));

    private static byte[] Riff(string chunk, byte[] data) => Cat(A("RIFF"), B(0, 0, 0, 0), A("WEBP"), A(chunk), Le32((uint)data.Length), data);

    /// <summary>A little endian TIFF page with its two sides as longs, and where the next page is.</summary>
    private static byte[] Page(uint w, uint h, uint next)
        => Cat(Le16(2), Le16(256), Le16(4), Le32(1u), Le32(w), Le16(257), Le16(4), Le32(1u), Le32(h), Le32(next));

    private static byte[] Box(string kind, byte[] body) => Cat(Be32((uint)body.Length + 8), A(kind), body);

    private static byte[] Ispe(uint w, uint h) => Box("ispe", Cat(B(0, 0, 0, 0), Be32(w), Be32(h)));

    private static byte[] Iprp() => Box("iprp", Box("ipco", Cat(Ispe(512, 512), Ispe(8_000, 6_000))));

    private static byte[] MetaBody() => Cat(B(0, 0, 0, 0), Box("hdlr", new byte[20]), Iprp());

    private static byte[] Heic() => Cat(Box("ftyp", A("heic\0\0\0\0mif1heic")), Box("meta", MetaBody()), Box("mdat", new byte[16]));

    [TestMethod]
    public void JpegAndPng()
    {
        byte[] iphone = JpegFixtures.IphonePhoto;
        ImageHead h = Read(iphone);
        Assert.AreEqual((1_200u, 1_600u, 1_920_000UL), (h.Width, h.Height, h.Pixels));
        Assert.IsNotNull(ImageHeader.Read(JpegFixtures.Progressive), "any JPEG frame is read");
        Assert.AreEqual(400_000_000UL, Read(PngHead(20_000, 20_000)).Pixels);
        // An animation counts every frame.
        Assert.AreEqual(120_000_000UL, Read(Apng()).Pixels);
        Assert.IsNull(ImageHeader.Read(PngHead(0, 10)));
        // A JPEG whose data starts before any frame, or that is cut short.
        Assert.IsNull(ImageHeader.Read(B(0xFF, 0xD8, 0xFF, 0xDA, 0, 2)));
        Assert.IsNull(ImageHeader.Read(iphone[..24]));
        // An Exif segment is skipped whole, whatever it holds.
        byte[] exif = Cat(B(0xFF, 0xD8, 0xFF, 0xE1, 0x00, 0x0B), B(0xFF, 0xC0, 0, 8, 0, 1, 0, 1, 3), iphone[2..]);
        Assert.AreEqual(1_200u, Read(exif).Width);
    }

    [TestMethod]
    public void GifCountsEveryFrame()
    {
        byte[] g = Cat(A("GIF89a"), B(0x10, 0, 0x10, 0, 0, 0, 0)); // 16 x 16, no table
        for (int i = 0; i < 3; i++)
            g = Cat(g, B(0x21, 0xF9, 4, 0, 0, 0, 0, 0), B(0x2C, 0, 0, 0, 0, 0xE8, 0x03, 0xE8, 0x03, 0), B(2, 1, 0, 0));
        g = Cat(g, B(0x3B));
        ImageHead h = Read(g);
        Assert.AreEqual((1_000u, 1_000u), (h.Width, h.Height));
        Assert.AreEqual(3_000_000UL, h.Pixels);
        Assert.IsNull(ImageHeader.Read(g[..^3]), "cut short");
        // Small frames on a large screen count at the screen's size, and a frame placed past the
        // screen at its far corner.
        byte[] s = Cat(A("GIF89a"), B(0x88, 0x13, 0x88, 0x13, 0, 0, 0)); // 5,000 x 5,000
        foreach (int left in new[] { 0, 0, 9_000 })
            s = Cat(s, B(0x2C), Le16(left), B(0, 0, 1, 0, 1, 0, 0, 2, 1, 0, 0));
        s = Cat(s, B(0x3B));
        h = Read(s);
        Assert.AreEqual(2UL * 25_000_000 + 9_001UL * 5_000, h.Pixels);
        Assert.AreEqual(9_001u, h.Side);
    }

    [TestMethod]
    public void WebPBmpTiff()
    {
        Assert.AreEqual(640UL * 480, Read(Riff("VP8 ", B(0, 0, 0, 0x9D, 0x01, 0x2A, 0x80, 0x02, 0xE0, 0x01))).Pixels);
        uint v = 799u | (599u << 14);
        Assert.AreEqual(800UL * 600, Read(Riff("VP8L", Cat(B(0x2F), Le32(v)))).Pixels);
        byte[] x = Riff("VP8X", B(0, 0, 0, 0, 0x0F, 0x27, 0, 0x0F, 0x27, 0));
        for (int i = 0; i < 2; i++) x = Cat(x, A("ANMF"), B(0x02, 0, 0, 0, 0, 0));
        ImageHead h = Read(x);
        Assert.AreEqual((10_000u, 200_000_000UL), (h.Width, h.Pixels));

        byte[] bmp = Cat(A("BM"), new byte[12], Le32(40u), Le32(3_000), Le32(-2_000));
        Assert.AreEqual(6_000_000UL, Read(bmp).Pixels);

        // Two pages: the second is the larger.
        byte[] t = Cat(A("II*\0"), B(0x08, 0, 0, 0), Page(10, 10, 38), Page(30_000, 20_000, 0));
        h = Read(t);
        Assert.AreEqual((30_000u, 20_000u), (h.Width, h.Height));
        // A chain that loops is refused.
        Assert.IsNull(ImageHeader.Read(Cat(A("II*\0"), B(0x08, 0, 0, 0), Page(10, 10, 8))));
    }

    [TestMethod]
    public void HeifCountsEveryItem()
    {
        byte[] file = Heic();
        ImageHead h = Read(file);
        Assert.AreEqual((8_000u, 6_000u), (h.Width, h.Height));
        Assert.AreEqual(48_000_000UL + 262_144UL, h.Pixels);
        // A box longer than the file is refused.
        byte[] bad = (byte[])file.Clone();
        int at = bad.Length - 24;
        Be32(1_000).CopyTo(bad, at);
        Assert.IsNull(ImageHeader.Read(bad));
        // Another brand is no photo here.
        Assert.IsNull(ImageHeader.Read(Cat(Box("ftyp", A("isom\0\0\0\0isom")), Box("meta", MetaBody()))));
    }

    [TestMethod]
    public void OtherFormatsAndNoiseAreNotRead()
    {
        Assert.IsNull(ImageHeader.Read(A("<svg width='99999' height='99999'/>")));
        Assert.IsNull(ImageHeader.Read(Array.Empty<byte>()));
        Assert.IsNull(ImageHeader.Read(new byte[4]));
        // Every cut of a real header ends in null or a head, never a throw.
        byte[] iphone = JpegFixtures.IphonePhoto;
        for (int n = 0; n < Math.Min(iphone.Length, 700); n++) _ = ImageHeader.Read(iphone[..n]);
    }

    [TestMethod]
    public void OnlyCountedBytesThatFitAreChecked()
    {
        byte[] iphone = JpegFixtures.IphonePhoto;
        Assert.IsNotNull(CheckedImage.From(iphone, 1 << 20, 2_000_000UL));
        CheckedImage? c = CheckedImage.From(iphone, 1 << 20, 1_920_000UL);
        Assert.IsNotNull(c);
        Assert.AreEqual((1_920_000UL, iphone.Length), (c.Head.Pixels, c.Length));
        Assert.IsNull(CheckedImage.From(iphone, 1 << 20, 1_919_999UL));
        Assert.IsNull(CheckedImage.From(iphone, 1_000, 2_000_000UL));
        Assert.IsNull(CheckedImage.From(Array.Empty<byte>(), 1 << 20, 2_000_000UL));
        Assert.IsNull(CheckedImage.From(PngHead(20_000, 20_000), 1 << 20, 120_000_000UL));
        // A photo to send: up to 120,000,000 pixels, not one more frame.
        Assert.IsNotNull(CheckedImage.ForSending(Apng()));
        Assert.IsNull(CheckedImage.ForSending(PngHead(20_000, 20_000)));
    }

    [TestMethod]
    public void ACheckedImageKeepsItsOwnCopy()
    {
        byte[] iphone = JpegFixtures.IphonePhoto;
        CheckedImage c = CheckedImage.ForSending(iphone) ?? throw new AssertFailedException("the photo was refused");
        Array.Clear(iphone);
        using Stream read = c.OpenRead();
        Assert.IsFalse(read.CanWrite, "the decoder gets bytes it cannot change");
        using var copy = new MemoryStream();
        read.CopyTo(copy);
        CollectionAssert.AreEqual(JpegFixtures.IphonePhoto, copy.ToArray());
    }

    [TestMethod]
    public async Task APickedFileIsReadWholeThenCounted()
    {
        using (var photo = new MemoryStream(JpegFixtures.IphonePhoto))
        {
            CheckedImage? c = await CheckedImage.ReadAsync(photo);
            Assert.IsNotNull(c);
            Assert.AreEqual(1_920_000UL, c.Head.Pixels);
        }
        using (var bomb = new MemoryStream(PngHead(20_000, 20_000)))
            Assert.IsNull(await CheckedImage.ReadAsync(bomb));
        using (var empty = new MemoryStream())
            Assert.IsNull(await CheckedImage.ReadAsync(empty));
    }

    [TestMethod]
    public void WhatTheDecoderReportsMustFitTheHead()
    {
        ImageHead h = ImageHead.One(4_000, 3_000) ?? throw new AssertFailedException("no head");
        Assert.IsTrue(h.Matches(4_000, 3_000));
        Assert.IsTrue(h.Matches(3_000, 4_000), "turned by its metadata");
        Assert.IsFalse(h.Matches(4_001, 3_000));
        Assert.IsFalse(h.Matches(0, 3_000));
        Assert.IsFalse(h.Matches(20_000, 20_000));
        Assert.IsNull(ImageHead.One(0, 1));
    }

    // ---------------------------------------------------------------- round W1

    [TestMethod]
    public void BigEndianTiff_TheOldBmpHeader_AndABmpOfNoHeight()
    {
        // One page, its width a short, its height a long.
        byte[] page = Cat(Be16(2), Be16(256), Be16(3), Be32(1), Be16(640), B(0, 0), Be16(257), Be16(4), Be32(1), Be32(480), Be32(0));
        ImageHead h = Read(Cat(A("MM\0*"), B(0, 0, 0, 0x08), page));
        Assert.AreEqual((640u, 480u), (h.Width, h.Height));
        Assert.AreEqual(60_000UL, Read(Cat(A("BM"), new byte[12], Le32(12u), Le16(300), Le16(200))).Pixels);
        Assert.IsNull(ImageHeader.Read(Cat(A("BM"), new byte[12], Le32(40u), Le32(30), Le32(0))));
    }

    [TestMethod]
    public void APngCutInsideItsAnimationChunkIsRefused()
        => Assert.IsNull(ImageHeader.Read(Cat(PngHead(10, 10), B(0, 0, 0, 8), A("acTL"), B(0, 0))));

    [TestMethod]
    public void AHeifBoxWithA64BitSizeIsRead_AndANestTooDeepIsRefused()
    {
        byte[] iprp = Iprp();
        byte[] meta = Cat(Be32(1), A("meta"), Be32(0), Be32((uint)(16 + 4 + iprp.Length)), B(0, 0, 0, 0), iprp);
        ImageHead h = Read(Cat(Box("ftyp", A("avif\0\0\0\0")), meta));
        Assert.AreEqual((8_000u, 6_000u), (h.Width, h.Height));

        byte[] deep = Ispe(100, 100);
        for (int i = 0; i < 6; i++) deep = Box("ipco", deep);
        Assert.IsNull(ImageHeader.Read(Cat(Box("ftyp", A("heic\0\0\0\0")), Box("meta", Cat(B(0, 0, 0, 0), deep)))));
    }

    // ---------------------------------------------------------------- round W3

    /// <summary>The head names the format whose header was read: the decoder of that format, and no other, reads the image.</summary>
    [TestMethod]
    public void TheHeadNamesItsFormat()
    {
        Assert.AreEqual(ImageKind.Jpeg, Read(JpegFixtures.IphonePhoto).Kind);
        Assert.AreEqual(ImageKind.Png, Read(PngHead(100, 100)).Kind);
        Assert.AreEqual(ImageKind.Png, Read(Apng()).Kind, "an animation is a PNG too");
        byte[] gif = Cat(A("GIF87a"), B(0x10, 0, 0x10, 0, 0, 0, 0), B(0x2C, 0, 0, 0, 0, 0x10, 0, 0x10, 0, 0), B(2, 1, 0, 0), B(0x3B));
        Assert.AreEqual(ImageKind.Gif, Read(gif).Kind);
        Assert.AreEqual(ImageKind.WebP, Read(Riff("VP8 ", B(0, 0, 0, 0x9D, 0x01, 0x2A, 0x80, 0x02, 0xE0, 0x01))).Kind);
        Assert.AreEqual(ImageKind.WebP, Read(Riff("VP8L", Cat(B(0x2F), Le32(799u | (599u << 14))))).Kind);
        Assert.AreEqual(ImageKind.WebP, Read(Riff("VP8X", B(0, 0, 0, 0, 0x0F, 0x27, 0, 0x0F, 0x27, 0))).Kind);
        Assert.AreEqual(ImageKind.Bmp, Read(Cat(A("BM"), new byte[12], Le32(40u), Le32(3_000), Le32(-2_000))).Kind);
        Assert.AreEqual(ImageKind.Bmp, Read(Cat(A("BM"), new byte[12], Le32(12u), Le16(300), Le16(200))).Kind);
        Assert.AreEqual(ImageKind.Tiff, Read(Cat(A("II*\0"), B(0x08, 0, 0, 0), Page(10, 10, 0))).Kind);
        byte[] page = Cat(Be16(2), Be16(256), Be16(4), Be32(1), Be32(640), Be16(257), Be16(4), Be32(1), Be32(480), Be32(0));
        Assert.AreEqual(ImageKind.Tiff, Read(Cat(A("MM\0*"), B(0, 0, 0, 0x08), page)).Kind);
        // HEIF, and AVIF by its brand: the major one or a compatible one.
        Assert.AreEqual(ImageKind.Heif, Read(Heic()).Kind);
        Assert.AreEqual(ImageKind.Heif, Read(Cat(Box("ftyp", A("mif1\0\0\0\0mif1heic")), Box("meta", MetaBody()))).Kind);
        Assert.AreEqual(ImageKind.Avif, Read(Cat(Box("ftyp", A("avif\0\0\0\0avifmif1miaf")), Box("meta", MetaBody()))).Kind);
        Assert.AreEqual(ImageKind.Avif, Read(Cat(Box("ftyp", A("mif1\0\0\0\0mif1avifmiaf")), Box("meta", MetaBody()))).Kind);
        Assert.AreEqual(ImageKind.Avif, Read(Cat(Box("ftyp", A("avis\0\0\0\0msf1")), Box("meta", MetaBody()))).Kind);
        // A head made elsewhere names none, and the checked bytes keep the one read.
        ImageHead one = ImageHead.One(10, 10) ?? throw new AssertFailedException("no head");
        Assert.AreEqual(ImageKind.None, one.Kind);
        CheckedImage c = CheckedImage.ForSending(JpegFixtures.IphonePhoto) ?? throw new AssertFailedException("the photo was refused");
        Assert.AreEqual(ImageKind.Jpeg, c.Head.Kind);
    }

    /// <summary>
    /// A stream that knows its length is read from where it stands into one buffer of that length,
    /// and refused before a byte is read when it says more than 100 MiB; one that does not know it
    /// is read piece by piece, within the same limit.
    /// </summary>
    [TestMethod]
    public async Task AStreamIsReadOnce_AndOneTooLongIsRefusedBeforeItIsRead()
    {
        byte[] iphone = JpegFixtures.IphonePhoto;
        using (var placed = new MemoryStream(Cat(new byte[3], iphone)))
        {
            placed.Position = 3;
            CheckedImage c = await CheckedImage.ReadAsync(placed) ?? throw new AssertFailedException("the photo was refused");
            Assert.AreEqual((iphone.Length, 1_920_000UL, ImageKind.Jpeg), (c.Length, c.Head.Pixels, c.Head.Kind));
        }
        using (var flowing = new Flowing(iphone))
        {
            CheckedImage c = await CheckedImage.ReadAsync(flowing) ?? throw new AssertFailedException("the photo was refused");
            Assert.AreEqual(iphone.Length, c.Length);
        }
        using (var bomb = new Flowing(PngHead(20_000, 20_000)))
            Assert.IsNull(await CheckedImage.ReadAsync(bomb));
        using var tooLong = new TooLong();
        Assert.IsNull(await CheckedImage.ReadAsync(tooLong));
        Assert.AreEqual(0, tooLong.Reads, "refused from its length, not read");
    }

    /// <summary>A stream that cannot seek and so does not know its length (as a pipe), over these bytes.</summary>
    private sealed class Flowing : Stream
    {
        private readonly MemoryStream _bytes;

        public Flowing(byte[] bytes) => _bytes = new MemoryStream(bytes);

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => _bytes.Read(buffer, offset, count);

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) _bytes.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>A stream that says it is one byte longer than a photo to send may be, and counts how often it is read.</summary>
    private sealed class TooLong : Stream
    {
        public int Reads { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => PhotoRules.SendMaxFile + 1;

        public override long Position { get; set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Reads++;
            return 0;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>Changed and cut headers of every kind: the reader answers, and never reads outside the bytes it was given.</summary>
    [TestMethod]
    public void NoChangedOrCutHeaderMakesTheReaderThrow()
    {
        byte[] gif = Cat(A("GIF89a"), B(0x10, 0, 0x10, 0, 0, 0, 0), B(0x2C, 0, 0, 0, 0, 0xE8, 0x03, 0xE8, 0x03, 0), B(2, 1, 0, 0), B(0x3B));
        byte[][] samples =
        {
            JpegFixtures.IphonePhoto[..2_000], PngHead(100, 100), Apng(), gif,
            Riff("VP8X", B(0, 0, 0, 0, 0x0F, 0x27, 0, 0x0F, 0x27, 0)),
            Cat(A("BM"), new byte[12], Le32(40u), Le32(3_000), Le32(-2_000)),
            Cat(A("II*\0"), B(0x08, 0, 0, 0), Page(10, 10, 38), Page(30_000, 20_000, 0)),
            Heic(),
        };
        var random = new Random(7);
        foreach (byte[] sample in samples)
        {
            for (int i = 0; i < 3_000; i++)
            {
                byte[] m = (byte[])sample.Clone();
                int changes = random.Next(1, 5);
                for (int k = 0; k < changes; k++) m[random.Next(m.Length)] = (byte)random.Next(256);
                _ = ImageHeader.Read(m.AsSpan(0, random.Next(m.Length + 1)));
            }
        }
    }
}
