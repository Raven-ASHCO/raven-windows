using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Media;

namespace Raven.Windows.Tests;

/// <summary>
/// The JPEG fixtures, all demo pictures, the same files as the Linux app's tests/fixtures/jpeg:
/// <c>iphone-sender-*</c> are the photo and preview the iPhone and Mac apps send (the Mac app's
/// test fixtures); <c>gdk-pixbuf-sent.jpg</c> is what the Linux app writes at quality 85;
/// <c>imageio-*</c> are written by the Mac's ImageIO: a colour and a grey baseline JPEG, a
/// progressive one, a CMYK one, and one with an Exif segment holding a made up place.
/// Each read gives a fresh array, so a test may change its copy.
/// </summary>
internal static class JpegFixtures
{
    public static byte[] Load(string name)
    {
        using Stream? stream = typeof(JpegFixtures).Assembly.GetManifestResourceStream("Raven.Tests.Jpeg." + name);
        if (stream is null) throw new InvalidOperationException("The test fixture " + name + " is not embedded.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    public static byte[] IphonePhoto => Load("iphone-sender-photo.jpg");
    public static byte[] IphonePreview => Load("iphone-sender-preview.jpg");
    public static byte[] Glycin => Load("gdk-pixbuf-sent.jpg");
    public static byte[] Colour => Load("imageio-colour.jpg");
    public static byte[] Grey => Load("imageio-grey.jpg");
    public static byte[] Progressive => Load("imageio-progressive.jpg");
    public static byte[] Cmyk => Load("imageio-cmyk.jpg");
    public static byte[] ExifGps => Load("imageio-exif-gps.jpg");
}

/// <summary>The strict check, case for case as the Linux app's jpegcheck.rs tests it, and the crafted files of round W1.</summary>
[TestClass]
public sealed class JpegCheckTests
{
    private const int PhotoBytes = 1_048_576;
    private const int PhotoSide = 4_096;
    private const byte SOI = 0xD8;
    private const byte EOI = 0xD9;
    private const byte SOF0 = 0xC0;
    private const byte DHT = 0xC4;
    private const byte DQT = 0xDB;
    private const byte DRI = 0xDD;
    private const byte APP0 = 0xE0;
    private const byte COM = 0xFE;

    private static readonly byte[] PictureParts = { APP0, DQT, SOF0, DHT, 0xDD };

    /// <summary>Null when taken as a photo; else the rule's words, or the problem's name.</summary>
    private static string? Rule(byte[] jpeg) => JpegCheck.Check(jpeg, PhotoBytes, PhotoSide, false, out _)?.ToString();

    /// <summary>Where the first segment with <paramref name="marker"/> begins (its 0xFF), before the scan.</summary>
    private static int? Segment(byte marker, byte[] jpeg)
    {
        var found = JpegCheck.Parts(jpeg);
        if (found is null) return null;
        foreach (JpegSegment s in found.Value.Segments)
        {
            if (s.Marker == marker) return s.Start;
        }
        return null;
    }

    private static (IReadOnlyList<JpegSegment> Segments, int ScanStart) PartsOf(byte[] jpeg)
        => JpegCheck.Parts(jpeg) ?? throw new AssertFailedException("a JPEG header");

    private static int SegmentLength(byte[] jpeg, int start) => (jpeg[start + 2] << 8) | jpeg[start + 3];

    /// <summary><paramref name="jpeg"/> with a segment of <paramref name="marker"/> and <paramref name="body"/> put in right after the JFIF header.</summary>
    private static byte[] Inserting(byte marker, byte[] body, byte[] jpeg)
    {
        int? app0 = Segment(APP0, jpeg);
        int at = app0 is int s ? s + 2 + SegmentLength(jpeg, s) : 2;
        int len = body.Length + 2;
        return Concat(jpeg[..at], new byte[] { 0xFF, marker, (byte)(len >> 8), (byte)(len & 0xFF) }, body, jpeg[at..]);
    }

    /// <summary><paramref name="jpeg"/> with the sides its frame says changed.</summary>
    private static byte[] Declaring(int width, int height, byte[] jpeg)
    {
        byte[] output = (byte[])jpeg.Clone();
        int at = Segment(SOF0, jpeg) ?? throw new AssertFailedException("a baseline frame");
        output[at + 5] = (byte)(height >> 8);
        output[at + 6] = (byte)(height & 0xFF);
        output[at + 7] = (byte)(width >> 8);
        output[at + 8] = (byte)(width & 0xFF);
        return output;
    }

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    private static byte[] Ascii(string text) => text.Select(c => (byte)c).ToArray();

    private static int IndexOf(byte[] data, byte first, byte second)
    {
        for (int i = 0; i + 1 < data.Length; i++)
        {
            if (data[i] == first && data[i + 1] == second) return i;
        }
        return -1;
    }

    // ------------------------------------------------- what every Raven sends

    /// <summary>
    /// A photo and its preview as the iPhone app makes them, what the Linux app writes, and ImageIO's
    /// plain JPEGs in colour and in grey (restart markers in their scans).
    /// </summary>
    [TestMethod]
    public void EveryPhotoARavenSendsIsTaken()
    {
        Assert.IsNull(JpegCheck.Check(JpegFixtures.IphonePhoto, PhotoBytes, PhotoSide, false, out JpegShape photo));
        Assert.AreEqual(new JpegShape(1200, 1600, 3), photo);
        Assert.IsNull(JpegCheck.Check(JpegFixtures.IphonePreview, 1_536, 64, false, out JpegShape preview));
        Assert.AreEqual((24, 32), (preview.Width, preview.Height));
        Assert.IsNull(Rule(JpegFixtures.Glycin));
        Assert.IsNull(Rule(JpegFixtures.Colour));
        Assert.IsNull(JpegCheck.Check(JpegFixtures.Grey, PhotoBytes, PhotoSide, false, out JpegShape grey));
        Assert.AreEqual(1, grey.Components);
        // Bare changes nothing in a file that holds the picture alone; neither does ForSending.
        foreach (byte[] f in new[] { JpegFixtures.IphonePhoto, JpegFixtures.Glycin, JpegFixtures.Colour, JpegFixtures.Grey })
        {
            CollectionAssert.AreEqual(f, JpegCheck.Bare(f));
            CollectionAssert.AreEqual(f, JpegCheck.ForSending(f));
        }
    }

    // ------------------------------------------------- crafted files are refused

    /// <summary>A progressive JPEG (a decoder takes it gladly, keeping every coefficient until its last scan).</summary>
    [TestMethod]
    public void AProgressiveJpegIsRefused()
    {
        byte[] progressive = JpegFixtures.Progressive;
        CollectionAssert.AreEqual(new byte[] { APP0, 0xC2 }, PartsOf(progressive).Segments.Take(2).Select(s => s.Marker).ToArray());
        Assert.AreEqual("not a baseline frame", Rule(progressive));
        // As small as a preview: refused too.
        Assert.AreEqual(JpegProblem.Refused("not a baseline frame"), JpegCheck.Check(progressive, 4_096, 64, false, out _));
    }

    /// <summary>Arithmetic coding: a frame of the arithmetic kind (SOF9) and its conditioning tables (DAC), made from a plain file.</summary>
    [TestMethod]
    public void ArithmeticCodingIsRefused()
    {
        byte[] colour = JpegFixtures.Colour;
        int at = Segment(SOF0, colour) ?? throw new AssertFailedException("a baseline frame");
        byte[] sof9 = (byte[])colour.Clone();
        sof9[at + 1] = 0xC9;
        Assert.AreEqual("not a baseline frame", Rule(sof9));
        byte[] dac = Inserting(0xCC, new byte[] { 0x00, 0x10, 0x10, 0x05 }, colour);
        Assert.AreEqual("not a baseline frame", Rule(dac));
        // Lossless and hierarchical frames, and the rest of 0xC1 to 0xCF.
        foreach (byte marker in new byte[] { 0xC1, 0xC3, 0xC5, 0xCB, 0xCF })
        {
            byte[] other = (byte[])colour.Clone();
            other[at + 1] = marker;
            Assert.AreEqual("not a baseline frame", Rule(other), marker.ToString("X2"));
        }
    }

    /// <summary>CMYK, as ImageIO writes it (Exif, IPTC and Adobe's segment, a frame of four components); without its segments, still refused by its frame.</summary>
    [TestMethod]
    public void ACmykJpegIsRefused()
    {
        byte[] cmyk = JpegFixtures.Cmyk;
        Assert.AreEqual("an application segment", Rule(cmyk));
        byte[]? bared = JpegCheck.Bare(cmyk);
        Assert.IsNotNull(bared);
        Assert.IsTrue(PartsOf(bared).Segments.All(s => PictureParts.Contains(s.Marker)));
        Assert.AreEqual("the number of components", Rule(bared));
    }

    /// <summary>
    /// Segments that hold no pixel: Exif with a place (as a camera writes it), a comment, a colour
    /// profile, Adobe's segment, a JFXX thumbnail, a JFIF header with a thumbnail, and no JFIF header at all.
    /// </summary>
    [TestMethod]
    public void AnExtraSegmentIsRefused()
    {
        byte[] photo = JpegFixtures.Glycin;
        Assert.AreEqual("an application segment", Rule(JpegFixtures.ExifGps));
        Assert.AreEqual("a comment", Rule(Inserting(COM, Ascii("hello"), photo)));
        byte[] exif = Concat(Ascii("Exif\0\0"), Enumerable.Repeat((byte)7, 40).ToArray());
        Assert.AreEqual("an application segment", Rule(Inserting(0xE1, exif, photo)));
        Assert.AreEqual("an application segment", Rule(Inserting(0xE2, Ascii("ICC_PROFILE\0"), photo)));
        Assert.AreEqual("an application segment", Rule(Inserting(0xEE, Concat(Ascii("Adobe\0"), new byte[] { 0x64, 0, 0, 0, 0, 0 }), photo)));
        byte[] jfxx = Concat(Ascii("JFXX\0"), new byte[] { 0x10 }, new byte[30]);
        Assert.AreEqual("an application segment", Rule(Inserting(APP0, jfxx, photo)));
        // A JFIF header with a 1 by 1 thumbnail: a second picture inside the first.
        int at = Segment(APP0, photo) ?? throw new AssertFailedException("a JFIF header");
        byte[] thumbnail = Concat(
            photo[..at],
            new byte[] { 0xFF, 0xE0, 0x00, 0x13 },
            Ascii("JFIF\0"),
            new byte[] { 1, 1, 0, 0, 1, 0, 1, 1, 1, 255, 0, 0 },
            photo[(at + 18)..]);
        Assert.AreEqual("the JFIF header", Rule(thumbnail));
        // No JFIF header.
        byte[] headless = Concat(new byte[] { 0xFF, SOI }, photo[(at + 18)..]);
        Assert.AreEqual("no JFIF header", Rule(headless));
        // What Bare keeps of such files passes again.
        Assert.IsNull(Rule(JpegCheck.Bare(Inserting(COM, Ascii("hello"), photo))!));
        Assert.IsNull(Rule(JpegCheck.Bare(JpegFixtures.ExifGps)!));
    }

    /// <summary>A frame that declares a huge size: refused by what the frame says, before any decoder sees it.</summary>
    [TestMethod]
    public void AHugeDeclaredSizeIsRefused()
    {
        byte[] photo = JpegFixtures.Glycin;
        foreach ((int w, int h) in new[] { (16_000, 16_000), (8_000, 8_000), (4_097, 100), (100, 4_097), (65_535, 65_535) })
        {
            Assert.AreEqual(JpegProblem.TooManyPixels, JpegCheck.Check(Declaring(w, h, photo), PhotoBytes, PhotoSide, false, out _), $"{w}x{h}");
        }
        // A height said later (DNL): no.
        Assert.AreEqual("a side of 0", Rule(Declaring(640, 0, photo)));
        // Sides that do not match the scan: the walk counts the scan against them.
        Assert.IsNotNull(Rule(Declaring(4_096, 4_096, photo)));
        // A profile picture: square, and its own limit.
        Assert.AreEqual(JpegProblem.TooManyBytes, JpegCheck.Check(JpegFixtures.IphonePhoto, 60_000, 512, true, out _), "more bytes than a picture");
        Assert.AreEqual(JpegProblem.NotSquare, JpegCheck.Check(photo, 60_000, 512, true, out _));
        Assert.AreEqual(JpegProblem.NotSquare, JpegCheck.Check(JpegFixtures.Colour, 60_000, 512, true, out _));
        Assert.AreEqual(JpegProblem.TooManyPixels, JpegCheck.Check(JpegFixtures.Colour, PhotoBytes, 64, false, out _));
    }

    /// <summary>Cut short, bytes after the end, a second scan, a marker inside the scan.</summary>
    [TestMethod]
    public void ATruncatedOrLongerFileIsRefused()
    {
        byte[] photo = JpegFixtures.Glycin;
        int n = photo.Length;
        Assert.AreEqual("no end marker", Rule(photo[..(n - 2)]));
        Assert.AreEqual("no end marker", Rule(photo[..(n / 2)]));
        Assert.AreEqual("a segment runs past the end", Rule(photo[..30]));
        string? three = Rule(photo[..3]);
        Assert.IsTrue(three is "a marker is missing" or "cut short", three);
        Assert.AreEqual("bytes after the end marker", Rule(Concat(photo, new byte[] { 0, 1, 2, 3 })));
        Assert.AreEqual("bytes after the end marker", Rule(Concat(photo, photo)));
        // A second scan header where the end was.
        int scan = PartsOf(photo).ScanStart;
        int len = SegmentLength(photo, scan);
        byte[] second = Concat(photo[..(n - 2)], photo[scan..(scan + 2 + len)], new byte[] { 0, 0, 0xFF, EOI });
        Assert.AreEqual("a marker inside the scan", Rule(second));
        // A comment inside the scan.
        byte[] comment = Concat(photo[..(n - 2)], new byte[] { 0xFF, COM, 0, 4, 1, 2, 0xFF, EOI });
        Assert.AreEqual("a marker inside the scan", Rule(comment));
        // Restart markers out of their order (ImageIO writes them).
        byte[] colour = JpegFixtures.Colour;
        int rst = IndexOf(colour, 0xFF, 0xD0);
        Assert.IsTrue(rst > 0, "a restart marker");
        byte[] skipped = (byte[])colour.Clone();
        skipped[rst + 1] = 0xD1;
        Assert.AreEqual("a restart marker out of its order", Rule(skipped));
        // Not a JPEG.
        Assert.AreEqual("no start marker", Rule(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A }));
        Assert.IsNotNull(Rule(Concat(new byte[] { 0xFF, SOI, 0xFF, 0xE0 }, new byte[400])));
    }

    /// <summary>A second start marker: right after the first, among the segments, inside the scan, and a second whole picture after the end.</summary>
    [TestMethod]
    public void ASecondStartMarkerIsRefused()
    {
        byte[] photo = JpegFixtures.Glycin;
        int n = photo.Length;
        // FF D8 FF D8 FF E0: the second start marker is read as a segment whose length is the next two bytes.
        Assert.AreEqual("a segment runs past the end", Rule(Concat(new byte[] { 0xFF, SOI }, photo)));
        Assert.AreEqual("a marker this picture may not have", Rule(Inserting(SOI, new byte[] { 0, 0 }, photo)));
        Assert.AreEqual("a marker inside the scan", Rule(Concat(photo[..(n - 2)], new byte[] { 0xFF, SOI, 0xFF, EOI })));
        Assert.AreEqual("bytes after the end marker", Rule(Concat(photo, JpegFixtures.IphonePreview)));
    }

    /// <summary>Tables a baseline JPEG does not have: 16 bit quantization, a third Huffman table of a class, 12 bit samples, a frame of four components.</summary>
    [TestMethod]
    public void TablesAndFramesOfOtherKindsAreRefused()
    {
        byte[] photo = JpegFixtures.Glycin;
        int dqt = Segment(DQT, photo) ?? throw new AssertFailedException("a quantization table");
        byte[] wide = (byte[])photo.Clone();
        wide[dqt + 4] = 0x10;
        Assert.AreEqual("a quantization table's kind", Rule(wide));
        int dht = Segment(DHT, photo) ?? throw new AssertFailedException("a Huffman table");
        byte[] third = (byte[])photo.Clone();
        third[dht + 4] = 0x02;
        Assert.AreEqual("a Huffman table's kind", Rule(third));
        int sof = Segment(SOF0, photo) ?? throw new AssertFailedException("a baseline frame");
        byte[] twelve = (byte[])photo.Clone();
        twelve[sof + 4] = 12;
        Assert.AreEqual("samples that are not 8 bit", Rule(twelve));
        byte[] four = (byte[])photo.Clone();
        four[sof + 9] = 4;
        Assert.AreEqual("the number of components", Rule(four));
    }

    // ------------------------------------------------- one case for each rule (review W1, L4)

    /// <summary>
    /// One crafted file for each rule of the walk, each refused by that rule's own words, so taking
    /// any guard out of the walk makes this test fail (checked with a Python mirror of the walk,
    /// every guard taken out in turn). Built from the fixtures: Glycin (4:4:4, two quantization and
    /// four Huffman tables, no restart interval), Colour (4:2:0, a restart interval of 6 and three
    /// restart markers) and Grey (one component, one table of each kind).
    /// </summary>
    [TestMethod]
    public void EveryRuleOfTheWalkHasItsOwnCase()
    {
        List<(string Name, string Rule, byte[] Jpeg)> cases = EveryRuleCases();
        Assert.AreEqual(41, cases.Count);
        foreach ((string name, string rule, byte[] jpeg) in cases)
        {
            Assert.AreEqual(JpegProblem.Refused(rule), JpegCheck.Check(jpeg, PhotoBytes, PhotoSide, false, out _), name);
        }
    }

    private static List<(string Name, string Rule, byte[] Jpeg)> EveryRuleCases()
    {
        byte[] glycin = JpegFixtures.Glycin;
        byte[] colour = JpegFixtures.Colour;
        byte[] grey = JpegFixtures.Grey;
        int sof = At(SOF0, glycin);
        int dqt = At(DQT, glycin);
        int sos = PartsOf(glycin).ScanStart;
        int scanEnd = sos + 2 + SegmentLength(glycin, sos);
        int dri = At(DRI, colour);
        int greySos = PartsOf(grey).ScanStart;
        int n = colour.Length;
        int lastRestart = colour.Length - 2;
        while (!(colour[lastRestart] == 0xFF && colour[lastRestart + 1] >= 0xD0 && colour[lastRestart + 1] <= 0xD7)) lastRestart--;
        byte[] frame = BodyOf(SOF0, glycin);
        byte[] plainJfif = Concat(Ascii("JFIF\0"), new byte[] { 1, 1, 0, 0, 1, 0, 1, 0, 0 });

        return new List<(string Name, string Rule, byte[] Jpeg)>
        {
            // The segments.
            ("a length of 1", "a segment's length", Setting(Setting(glycin, dqt + 2, 0), dqt + 3, 1)),
            ("a byte where a marker should be", "a marker is missing", Setting(glycin, sof, 0x00)),
            ("a second JFIF header", "the order of the segments", Inserting(APP0, plainJfif, glycin)),
            ("two frames", "two frames", Inserting(SOF0, frame, glycin)),
            ("tables before the JFIF header", "no JFIF header", MovedFirst(DQT, glycin)),
            ("the frame before the JFIF header", "no JFIF header", MovedFirst(SOF0, glycin)),
            ("a Huffman table before the JFIF header", "no JFIF header", MovedFirst(DHT, glycin)),
            ("the restart interval before the JFIF header", "no JFIF header", MovedFirst(DRI, colour)),
            ("no frame", "a scan before its frame", Without(SOF0, glycin)),
            // The restart interval and its markers.
            ("two restart intervals", "two restart intervals", Inserting(DRI, BodyOf(DRI, colour), colour)),
            ("a restart interval of three bytes", "the restart interval's length", Replacing(DRI, new byte[] { 0, 6, 0 }, colour)),
            ("a restart interval of 0", "a restart interval of 0", Setting(Setting(colour, dri + 4, 0), dri + 5, 0)),
            ("one restart marker more", "too many restart markers", Concat(colour[..(n - 2)], new byte[] { 0xFF, 0xD3 }, colour[(n - 2)..])),
            ("the last restart marker gone", "too few restart markers", Concat(colour[..lastRestart], colour[(lastRestart + 2)..])),
            // Quantization tables.
            ("a quantization table of 66 bytes", "a quantization table's length", Inserting(DQT, Concat(new byte[] { 2 }, Enumerable.Repeat((byte)1, 65).ToArray()), glycin)),
            ("an empty quantization segment", "a quantization table's length", Inserting(DQT, Array.Empty<byte>(), glycin)),
            ("a quantization table twice", "a quantization table twice", Inserting(DQT, BodyOf(DQT, glycin), glycin)),
            ("a quantization value of 0", "a quantization value of 0", Setting(glycin, dqt + 4 + 1 + 10, 0)),
            ("a quantization table that is not there", "a quantization table is missing", Setting(glycin, sof + 12, 3)),
            ("a quantization table number 4", "a quantization table's number", Setting(glycin, sof + 12, 4)),
            // The frame.
            ("a frame of five bytes", "the frame's length", Replacing(SOF0, frame[..5], glycin)),
            ("a frame with a byte more", "the frame's length", Replacing(SOF0, Concat(frame, new byte[] { 0 }), glycin)),
            ("a sampling of 0", "a sampling factor", Setting(glycin, sof + 11, 0x00)),
            ("a sampling of 3", "a sampling factor", Setting(glycin, sof + 11, 0x31)),
            ("a second component sampled finely", "a sampling factor", Setting(glycin, sof + 14, 0x21)),
            ("a component twice", "a component twice", Setting(Setting(glycin, sof + 13, 1), sos + 7, 1)),
            // Huffman tables.
            ("an empty Huffman segment", "a Huffman table's length", Inserting(DHT, Array.Empty<byte>(), glycin)),
            ("a Huffman table of ten bytes", "a Huffman table's length", Inserting(DHT, new byte[] { 0, 1, 0, 0, 0, 0, 0, 0, 0, 0 }, glycin)),
            ("fewer symbols than counted", "a Huffman table's length", Inserting(DHT, Huffman(0x00, 3, 5, 0, 1), glycin)),
            ("a Huffman table twice", "a Huffman table twice", Inserting(DHT, BodyOf(DHT, glycin), glycin)),
            ("no codes", "Huffman counts that make no code", Inserting(DHT, Huffman(0x00, 1, 0), glycin)),
            ("three codes of one bit", "Huffman counts that make no code", Inserting(DHT, Huffman(0x00, 1, 3, 0, 1, 2), glycin)),
            ("a DC symbol of 12", "a Huffman symbol", Inserting(DHT, Huffman(0x00, 2, 1, 12), glycin)),
            ("an AC symbol of size 11", "a Huffman symbol", Inserting(DHT, Huffman(0x10, 2, 1, 0x0B), glycin)),
            ("a symbol twice", "a Huffman symbol", Inserting(DHT, Huffman(0x00, 2, 2, 3, 3), glycin)),
            ("a Huffman table that is not there", "a Huffman table is missing", Setting(grey, greySos + 6, 0x11)),
            // The scan.
            ("a scan of one component", "a scan without every component", Setting(glycin, sos + 4, 1)),
            ("a scan with another component", "a scan without every component", Setting(glycin, sos + 7, 9)),
            ("a Huffman table number 2", "a Huffman table's number", Setting(glycin, sos + 6, 0x20)),
            ("a scan from coefficient 1", "a scan that is not the whole spectrum", Setting(glycin, sos + 11, 1)),
            ("a scan of one byte", "a scan too short for its picture", Concat(glycin[..scanEnd], new byte[] { 0, 0xFF, EOI })),
        };
    }

    private static int At(byte marker, byte[] jpeg) => Segment(marker, jpeg) ?? throw new AssertFailedException("a segment " + marker.ToString("X2"));

    private static byte[] Seg(byte marker, byte[] body)
    {
        int len = body.Length + 2;
        return Concat(new byte[] { 0xFF, marker, (byte)(len >> 8), (byte)(len & 0xFF) }, body);
    }

    private static byte[] BodyOf(byte marker, byte[] jpeg)
    {
        int s = At(marker, jpeg);
        return jpeg[(s + 4)..(s + 2 + SegmentLength(jpeg, s))];
    }

    /// <summary><paramref name="jpeg"/> with the first segment of <paramref name="marker"/> holding <paramref name="body"/> instead.</summary>
    private static byte[] Replacing(byte marker, byte[] body, byte[] jpeg)
    {
        int s = At(marker, jpeg);
        return Concat(jpeg[..s], Seg(marker, body), jpeg[(s + 2 + SegmentLength(jpeg, s))..]);
    }

    private static byte[] Without(byte marker, byte[] jpeg)
    {
        int s = At(marker, jpeg);
        return Concat(jpeg[..s], jpeg[(s + 2 + SegmentLength(jpeg, s))..]);
    }

    /// <summary><paramref name="jpeg"/> with the first segment of <paramref name="marker"/> moved right after the start marker, before the JFIF header.</summary>
    private static byte[] MovedFirst(byte marker, byte[] jpeg)
    {
        int s = At(marker, jpeg);
        int e = s + 2 + SegmentLength(jpeg, s);
        return Concat(jpeg[..2], jpeg[s..e], jpeg[2..s], jpeg[e..]);
    }

    private static byte[] Setting(byte[] jpeg, int at, byte value)
    {
        byte[] output = (byte[])jpeg.Clone();
        output[at] = value;
        return output;
    }

    /// <summary>A Huffman table's bytes: its kind, <paramref name="count"/> codes of <paramref name="length"/> bits, its symbols.</summary>
    private static byte[] Huffman(byte kind, int length, int count, params byte[] symbols)
    {
        var table = new byte[17];
        table[0] = kind;
        table[length] = (byte)count;
        return Concat(table, symbols);
    }

    /// <summary>No byte changed anywhere in a small file, and no cut, makes the walk read outside it (which would throw here).</summary>
    [TestMethod]
    public void NoChangedByteMakesTheWalkReadOutside()
    {
        byte[] preview = JpegFixtures.IphonePreview;
        for (int i = 0; i < preview.Length; i++)
        {
            foreach (byte value in new byte[] { 0x00, 0x01, 0x7F, 0xC4, 0xD9, 0xDA, 0xFF })
            {
                byte[] changed = (byte[])preview.Clone();
                changed[i] = value;
                _ = JpegCheck.Check(changed, PhotoBytes, PhotoSide, false, out _);
                _ = JpegCheck.Parts(changed);
                _ = JpegCheck.Bare(changed);
                _ = JpegCheck.ForSending(changed);
            }
        }
        for (int cut = 0; cut <= preview.Length; cut++)
        {
            _ = JpegCheck.Check(preview[..cut], PhotoBytes, 64, false, out _);
            _ = JpegCheck.ForSending(preview[..cut]);
        }
    }

    [TestMethod]
    public void BareKeepsThePictureAndDropsTheRest()
    {
        byte[] exif = JpegFixtures.ExifGps;
        byte[]? bared = JpegCheck.Bare(exif);
        Assert.IsNotNull(bared);
        Assert.IsTrue(bared.Length < exif.Length);
        Assert.AreEqual(-1, IndexOf(bared, (byte)'E', (byte)'x'));
        Assert.IsNull(JpegCheck.Bare(Ascii("not a jpeg")));
    }

    /// <summary>
    /// What an encoder on Windows writes is made ready to travel: the segments that are not the
    /// picture go, and a plain JFIF header goes first when there was none. The result passes the
    /// receivers' check.
    /// </summary>
    [TestMethod]
    public void ForSendingMakesWhatEveryRavenTakes()
    {
        byte[] photo = JpegFixtures.Glycin;
        int at = Segment(APP0, photo) ?? throw new AssertFailedException("a JFIF header");
        byte[] headless = Concat(new byte[] { 0xFF, SOI }, photo[(at + 18)..]);
        Assert.AreEqual("no JFIF header", Rule(headless));
        byte[]? ready = JpegCheck.ForSending(headless);
        Assert.IsNotNull(ready);
        Assert.IsNull(Rule(ready));
        Assert.AreEqual(photo.Length, ready.Length);
        // An encoder's Exif and comment, and no JFIF header: both mended.
        byte[] noisy = Concat(new byte[] { 0xFF, SOI, 0xFF, 0xE1, 0x00, 0x08 }, Ascii("Exif\0\0"), new byte[] { 0xFF, COM, 0x00, 0x04, 1, 2 }, photo[(at + 18)..]);
        Assert.IsNotNull(Rule(noisy));
        Assert.IsNull(Rule(JpegCheck.ForSending(noisy)!));
        // A progressive file stays refused: ForSending drops its frame (not one of the picture parts it keeps).
        Assert.IsNotNull(Rule(JpegCheck.ForSending(JpegFixtures.Progressive)!));
        Assert.IsNull(JpegCheck.ForSending(Ascii("not a jpeg")));
    }

    /// <summary>
    /// A decoder gets only a CheckedJpeg, made only by the check, holding its own copy: changing the
    /// array afterwards changes nothing the decoder reads.
    /// </summary>
    [TestMethod]
    public void ACheckedJpegIsMadeOnlyByTheCheckAndKeepsItsOwnCopy()
    {
        byte[] photo = JpegFixtures.IphonePhoto;
        CheckedJpeg? taken = CheckedJpeg.From(photo, JpegLimits.Photo, out JpegProblem? problem);
        Assert.IsNotNull(taken);
        Assert.IsNull(problem);
        Assert.AreEqual(new JpegShape(1200, 1600, 3), taken.Shape);
        Assert.IsTrue(taken.DecodedMatches(1200, 1600));
        Assert.IsFalse(taken.DecodedMatches(1600, 1200));
        Array.Clear(photo);
        Assert.AreEqual(0xFF, taken.Span[0]);
        using (Stream read = taken.OpenRead())
        {
            Assert.IsFalse(read.CanWrite);
            Assert.AreEqual(taken.Length, read.Length);
        }

        Assert.IsNull(CheckedJpeg.From(JpegFixtures.Progressive, JpegLimits.Photo, out problem));
        Assert.AreEqual("not a baseline frame", problem?.ToString());
        Assert.IsNull(CheckedJpeg.From(new byte[] { 0xFF, SOI }, JpegLimits.Photo, out problem));
        Assert.AreEqual("no start marker", problem?.ToString());
        byte[] big = new byte[PhotoBytes + 1];
        JpegFixtures.Glycin.CopyTo(big, 0);
        Assert.IsNull(CheckedJpeg.From(big, JpegLimits.Photo, out problem));
        Assert.AreEqual(JpegProblem.TooManyBytes, problem);

        // A preview: the photo's is taken as a photo's preview, not as a picture's (not square).
        Assert.IsNotNull(CheckedJpeg.From(JpegFixtures.IphonePreview, JpegLimits.PhotoPreview, out _));
        Assert.IsNull(CheckedJpeg.From(JpegFixtures.IphonePreview, JpegLimits.PicturePreview, out problem));
        Assert.AreEqual(JpegProblem.NotSquare, problem);
        Assert.IsNull(CheckedJpeg.From(JpegFixtures.Glycin, JpegLimits.PhotoPreview, out problem), "a photo is no preview");
        // A smallest side (a picture's preview has 16): the preview's 24 px are fewer than 32.
        Assert.AreEqual(16, JpegLimits.PicturePreview.MinSide);
        Assert.IsNull(CheckedJpeg.From(JpegFixtures.IphonePreview, new JpegLimits(1_536, 64, false, 32), out problem));
        Assert.AreEqual("a preview of too few pixels", problem?.ToString());
    }
}
