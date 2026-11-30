using System;
using System.Collections.Generic;
using System.IO;

namespace Raven.Windows.Core.Media;

/// <summary>What the walk found: the sides the frame says, and 1 (grey) or 3 (colour) components.</summary>
public readonly record struct JpegShape(int Width, int Height, int Components);

/// <summary>Why a file is not taken.</summary>
public enum JpegProblemKind
{
    /// <summary>More bytes than the limit.</summary>
    TooManyBytes,

    /// <summary>A side over the limit.</summary>
    TooManyPixels,

    /// <summary>Not square where a square was asked for (a profile picture).</summary>
    NotSquare,

    /// <summary>Not the plain baseline JPEG taken here; <see cref="JpegProblem.Rule"/> names the rule.</summary>
    Refused,
}

/// <summary>Why a file is not taken. No value holds a byte of the file.</summary>
public readonly record struct JpegProblem(JpegProblemKind Kind, string Rule)
{
    public static JpegProblem TooManyBytes => new(JpegProblemKind.TooManyBytes, string.Empty);
    public static JpegProblem TooManyPixels => new(JpegProblemKind.TooManyPixels, string.Empty);
    public static JpegProblem NotSquare => new(JpegProblemKind.NotSquare, string.Empty);

    public static JpegProblem Refused(string rule) => new(JpegProblemKind.Refused, rule);

    /// <summary>The rule's words for a refusal, else the kind's name (as the Linux tests print them).</summary>
    public override string ToString() => Kind == JpegProblemKind.Refused ? Rule : Kind.ToString();
}

/// <summary>A segment before the first scan: its marker, where it starts (its 0xFF) and where it ends.</summary>
public readonly record struct JpegSegment(byte Marker, int Start, int End);

/// <summary>
/// The receiver's rule for a JPEG that came from a friend, before any image decoder (Windows
/// Imaging Component, under BitmapDecoder) sees one byte of it: a photo, its preview, or a profile
/// picture. A friend's photo is decoded with no click, so its bytes reach a decoder with no act of
/// the person; image decoders have been the way in for attacks of exactly that kind, and a
/// progressive JPEG or one in several scans makes a decoder keep the whole picture's coefficients,
/// however small it is drawn.
///
/// The rules are the core's for a profile picture (raven-core <c>attachment/jpeg.rs</c>), for a
/// photo's shape, as the Mac app (its JPEGCheck) and the Linux app (<c>jpegcheck.rs</c>) have them,
/// ported here step by step with the same words: a plain baseline JPEG that holds nothing but one
/// JFIF header with no thumbnail, its tables, one baseline frame and one scan with every component,
/// then the end marker and not one byte after it. Only the order of the tables and the frame is
/// free. Every Raven sends exactly this, so nothing a Raven sends is refused. It decodes nothing,
/// trusts no length, and never reads past the end of the bytes it was given. UI free.
/// </summary>
public static class JpegCheck
{
    private const byte SOI = 0xD8;
    private const byte EOI = 0xD9;
    private const byte SOF0 = 0xC0;
    private const byte DHT = 0xC4;
    private const byte DQT = 0xDB;
    private const byte DRI = 0xDD;
    private const byte SOS = 0xDA;
    private const byte APP0 = 0xE0;
    private const byte COM = 0xFE;

    /// <summary>
    /// The parts of a JPEG a picture is made of: the JFIF header, the tables, the frame and the
    /// restart interval. Everything else (Exif, XMP, IPTC, a colour profile, comments) is not one of them.
    /// </summary>
    private static readonly byte[] PictureParts = { APP0, DQT, SOF0, DHT, DRI };

    /// <summary>A plain JFIF header: version 1.01, no unit, a density of 1 by 1, no thumbnail.</summary>
    private static readonly byte[] PlainJfif =
    {
        0xFF, APP0, 0x00, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0x00,
        0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00,
    };

    private struct Component
    {
        public byte Id;
        public int H;
        public int V;
        public byte Quant;
        public byte Dc;
        public byte Ac;
    }

    private sealed class Frame
    {
        public Frame(int width, int height, Component[] components)
        {
            Width = width;
            Height = height;
            Components = components;
        }

        public int Width { get; }
        public int Height { get; }
        public Component[] Components { get; }
    }

    /// <summary>
    /// Null when <paramref name="data"/> keeps every rule, its sides <paramref name="maxSide"/> at most
    /// (and equal, if <paramref name="square"/>), with <paramref name="shape"/> what the frame says;
    /// else why not.
    /// </summary>
    public static JpegProblem? Check(ReadOnlySpan<byte> data, int maxBytes, int maxSide, bool square, out JpegShape shape)
    {
        shape = default;
        if (data.Length > maxBytes) return JpegProblem.TooManyBytes;
        return Walk(data, maxSide, square, out shape);
    }

    private static JpegProblem Refused(string rule) => JpegProblem.Refused(rule);

    private static long Up(long a, long b) => (a + b - 1) / b;

    private static JpegProblem? Walk(ReadOnlySpan<byte> b, int maxSide, bool square, out JpegShape shape)
    {
        shape = default;
        int n = b.Length;
        if (n < 2 || b[0] != 0xFF || b[1] != SOI) return Refused("no start marker");
        int at = 2;
        bool jfif = false;
        var quants = new List<byte>(4);
        // A Huffman table by its class (0 DC, 1 AC) and its id: class * 16 + id.
        var huffs = new List<byte>(4);
        Frame? frame = null;
        int restart = 0; // 0: none (an interval of 0 is refused where it is read)
        int scanAt = 0;
        Component[] components = Array.Empty<Component>();

        while (true)
        {
            if (at >= n || b[at] != 0xFF) return Refused("a marker is missing");
            if (at + 3 >= n) return Refused("cut short");
            byte marker = b[at + 1];
            int length = (b[at + 2] << 8) | b[at + 3];
            if (length < 2) return Refused("a segment's length");
            int next = at + 2 + length;
            if (next > n) return Refused("a segment runs past the end");
            ReadOnlySpan<byte> body = b.Slice(at + 4, next - (at + 4));
            JpegProblem? problem;
            if (marker == APP0 && IsJfif(body))
            {
                // First, and once.
                if (at != 2) return Refused("the order of the segments");
                if (!JfifPlain(body)) return Refused("the JFIF header");
                jfif = true;
            }
            else if (marker == DQT)
            {
                if (!jfif) return Refused("no JFIF header");
                problem = ReadQuants(body, quants);
                if (problem is not null) return problem;
            }
            else if (marker == SOF0)
            {
                if (frame is not null) return Refused("two frames");
                if (!jfif) return Refused("no JFIF header");
                problem = ReadFrame(body, maxSide, square, out frame);
                if (problem is not null) return problem;
            }
            else if (marker == DHT)
            {
                if (!jfif) return Refused("no JFIF header");
                problem = ReadHuffs(body, huffs);
                if (problem is not null) return problem;
            }
            else if (marker == DRI)
            {
                if (restart != 0) return Refused("two restart intervals");
                if (!jfif) return Refused("no JFIF header");
                if (body.Length != 2) return Refused("the restart interval's length");
                int interval = (body[0] << 8) | body[1];
                if (interval == 0) return Refused("a restart interval of 0");
                restart = interval;
            }
            else if (marker == SOS)
            {
                if (frame is null) return Refused("a scan before its frame");
                components = (Component[])frame.Components.Clone();
                problem = ReadScanHeader(body, components);
                if (problem is not null) return problem;
                scanAt = next;
                break;
            }
            else if (marker >= 0xE0 && marker <= 0xEF)
            {
                return Refused("an application segment");
            }
            else if (marker == COM)
            {
                return Refused("a comment");
            }
            else if (marker >= 0xC1 && marker <= 0xCF)
            {
                return Refused("not a baseline frame");
            }
            else
            {
                return Refused("a marker this picture may not have");
            }
            at = next;
        }
        if (frame is null) return Refused("a scan before its frame");

        // Every table a component names is in the file.
        foreach (Component c in components)
        {
            if (!quants.Contains(c.Quant)) return Refused("a quantization table is missing");
            if (!huffs.Contains(c.Dc) || !huffs.Contains((byte)(16 + c.Ac))) return Refused("a Huffman table is missing");
        }

        // The scan: its data, stuffed bytes, the restart markers in their order and number, the end.
        bool wide = components.Length > 1;
        int hMax = 1;
        int vMax = 1;
        long blocks = 0;
        foreach (Component c in components)
        {
            hMax = Math.Max(hMax, c.H);
            vMax = Math.Max(vMax, c.V);
            blocks += c.H * c.V;
        }
        long units = wide
            ? Up(frame.Width, 8 * hMax) * Up(frame.Height, 8 * vMax)
            : Up(frame.Width, 8) * Up(frame.Height, 8);
        if (!wide) blocks = 1;
        long restartsDue = restart == 0 ? 0 : Up(units, restart) - 1;
        long restarts = 0;
        int look = scanAt;
        int end;
        while (true)
        {
            if (look > n) return Refused("no end marker");
            int found = b.Slice(look).IndexOf((byte)0xFF);
            if (found < 0) return Refused("no end marker");
            int pos = look + found;
            if (pos + 1 >= n) return Refused("no end marker");
            byte m = b[pos + 1];
            if (m == 0x00)
            {
                look = pos + 2;
            }
            else if (m >= 0xD0 && m <= 0xD7)
            {
                if (restart == 0 || m - 0xD0 != restarts % 8) return Refused("a restart marker out of its order");
                restarts++;
                if (restarts > restartsDue) return Refused("too many restart markers");
                look = pos + 2;
            }
            else if (m == EOI)
            {
                end = pos;
                break;
            }
            else
            {
                return Refused("a marker inside the scan");
            }
        }
        if (restarts != restartsDue) return Refused("too few restart markers");
        if (end + 2 != n) return Refused("bytes after the end marker");
        // Each block is at least two codes of one bit each.
        if (end - scanAt < Up(units * blocks * 2, 8)) return Refused("a scan too short for its picture");
        shape = new JpegShape(frame.Width, frame.Height, components.Length);
        return null;
    }

    private static bool IsJfif(ReadOnlySpan<byte> body)
        => body.Length >= 5 && body.Slice(0, 5).SequenceEqual("JFIF\0"u8);

    /// <summary>A JFIF header as a photo that travels has it: 14 bytes, version 1, a known unit, densities that are not 0, no thumbnail.</summary>
    private static bool JfifPlain(ReadOnlySpan<byte> body)
        => body.Length == 14
           && body[5] == 1
           && body[7] <= 2
           && (body[8] | body[9]) != 0
           && (body[10] | body[11]) != 0
           && body[12] == 0
           && body[13] == 0;

    private static JpegProblem? ReadQuants(ReadOnlySpan<byte> body, List<byte> quants)
    {
        if (body.Length == 0 || body.Length % 65 != 0) return Refused("a quantization table's length");
        for (int t = 0; t < body.Length; t += 65)
        {
            ReadOnlySpan<byte> table = body.Slice(t, 65);
            byte id = table[0];
            // The high half is the precision: 16 bit tables are not baseline.
            if (id > 3) return Refused("a quantization table's kind");
            if (quants.Count >= 4 || quants.Contains(id)) return Refused("a quantization table twice");
            if (table.Slice(1).IndexOf((byte)0) >= 0) return Refused("a quantization value of 0");
            quants.Add(id);
        }
        return null;
    }

    private static JpegProblem? ReadFrame(ReadOnlySpan<byte> body, int maxSide, bool square, out Frame? frame)
    {
        frame = null;
        if (body.Length < 6) return Refused("the frame's length");
        int precision = body[0];
        int height = (body[1] << 8) | body[2];
        int width = (body[3] << 8) | body[4];
        int count = body[5];
        if (precision != 8) return Refused("samples that are not 8 bit");
        if (count != 1 && count != 3) return Refused("the number of components");
        if (body.Length != 6 + 3 * count) return Refused("the frame's length");
        // A height of 0 is said later in the file (a DNL marker), which a picture that travels never does.
        if (width == 0 || height == 0) return Refused("a side of 0");
        if (square && width != height) return JpegProblem.NotSquare;
        if (width > maxSide || height > maxSide) return JpegProblem.TooManyPixels;
        var components = new Component[count];
        for (int index = 0; index < count; index++)
        {
            byte id = body[6 + 3 * index];
            byte sampling = body[7 + 3 * index];
            byte quant = body[8 + 3 * index];
            int h = sampling >> 4;
            int v = sampling & 0x0F;
            // The first component may be sampled twice as finely as the others
            // (4:2:0, 4:2:2, 4:4:0, 4:4:4); nothing else is taken.
            int finest = index == 0 && count == 3 ? 2 : 1;
            if (h < 1 || v < 1 || h > finest || v > finest) return Refused("a sampling factor");
            if (quant > 3) return Refused("a quantization table's number");
            for (int earlier = 0; earlier < index; earlier++)
            {
                if (components[earlier].Id == id) return Refused("a component twice");
            }
            components[index] = new Component { Id = id, H = h, V = v, Quant = quant };
        }
        frame = new Frame(width, height, components);
        return null;
    }

    private static JpegProblem? ReadHuffs(ReadOnlySpan<byte> body, List<byte> huffs)
    {
        if (body.Length == 0) return Refused("a Huffman table's length");
        int at = 0;
        while (at < body.Length)
        {
            if (at + 17 > body.Length) return Refused("a Huffman table's length");
            byte kind = body[at];
            int cls = kind >> 4;
            int id = kind & 0x0F;
            if (cls > 1 || id > 1) return Refused("a Huffman table's kind");
            byte key = (byte)(cls * 16 + id);
            if (huffs.Count >= 4 || huffs.Contains(key)) return Refused("a Huffman table twice");
            // The counts make a prefix code, and no code is all ones.
            int total = 0;
            long space = 0;
            for (int i = 0; i < 16; i++)
            {
                int count = body[at + 1 + i];
                total += count;
                space += (long)count << (15 - i);
            }
            if (total == 0 || space > 0xFFFF) return Refused("Huffman counts that make no code");
            if (at + 17 + total > body.Length) return Refused("a Huffman table's length");
            var seen = new bool[256];
            foreach (byte symbol in body.Slice(at + 17, total))
            {
                int run = symbol >> 4;
                int size = symbol & 0x0F;
                // A DC symbol is a size, 0 to 11; an AC symbol a run and a size
                // of 1 to 10, the end of the block, or sixteen zeros.
                bool baseline = cls == 0
                    ? symbol <= 11
                    : (size >= 1 && size <= 10) || (size == 0 && (run == 0 || run == 15));
                if (!baseline || seen[symbol]) return Refused("a Huffman symbol");
                seen[symbol] = true;
            }
            huffs.Add(key);
            at += 17 + total;
        }
        return null;
    }

    /// <summary>The scan's header: every component of the frame, in the frame's order, the whole spectrum in one pass.</summary>
    private static JpegProblem? ReadScanHeader(ReadOnlySpan<byte> body, Component[] components)
    {
        int count = components.Length;
        if (body.Length != 4 + 2 * count || body[0] != count) return Refused("a scan without every component");
        for (int index = 0; index < count; index++)
        {
            byte id = body[1 + 2 * index];
            byte tables = body[2 + 2 * index];
            if (id != components[index].Id) return Refused("a scan without every component");
            byte dc = (byte)(tables >> 4);
            byte ac = (byte)(tables & 0x0F);
            if (dc > 1 || ac > 1) return Refused("a Huffman table's number");
            components[index].Dc = dc;
            components[index].Ac = ac;
        }
        int tail = 1 + 2 * count;
        if (body[tail] != 0x00 || body[tail + 1] != 0x3F || body[tail + 2] != 0x00) return Refused("a scan that is not the whole spectrum");
        return null;
    }

    /// <summary>
    /// The JPEG's segments before its first scan (each marker with where it starts and ends), and
    /// where the scan's header starts; null for bytes that are not a whole JPEG header.
    /// </summary>
    public static (IReadOnlyList<JpegSegment> Segments, int ScanStart)? Parts(ReadOnlySpan<byte> jpeg)
    {
        if (jpeg.Length <= 4 || jpeg[0] != 0xFF || jpeg[1] != SOI) return null;
        var parts = new List<JpegSegment>();
        int i = 2;
        while (i + 3 < jpeg.Length)
        {
            if (jpeg[i] != 0xFF) return null;
            byte marker = jpeg[i + 1];
            if (marker == 0xFF)
            {
                i += 1;
                continue;
            }
            if (marker == SOS) return (parts, i);
            int length = (jpeg[i + 2] << 8) | jpeg[i + 3];
            if (length < 2 || i + 2 + length > jpeg.Length) return null;
            parts.Add(new JpegSegment(marker, i, i + 2 + length));
            i += 2 + length;
        }
        return null;
    }

    /// <summary>
    /// The same picture, byte for byte, without the segments that are not the picture (an encoder
    /// may add a comment or a colour profile): what Raven sends holds the picture alone. Null for
    /// bytes that are not a JPEG.
    /// </summary>
    public static byte[]? Bare(ReadOnlySpan<byte> jpeg)
    {
        (IReadOnlyList<JpegSegment> Segments, int ScanStart)? found = Parts(jpeg);
        if (found is null) return null;
        using var output = new MemoryStream(jpeg.Length);
        output.WriteByte(0xFF);
        output.WriteByte(SOI);
        foreach (JpegSegment segment in found.Value.Segments)
        {
            bool keep = Array.IndexOf(PictureParts, segment.Marker) >= 0
                && (segment.Marker != APP0 || IsJfif(jpeg.Slice(segment.Start + 4, segment.End - (segment.Start + 4))));
            if (keep) output.Write(jpeg.Slice(segment.Start, segment.End - segment.Start));
        }
        output.Write(jpeg.Slice(found.Value.ScanStart));
        return output.ToArray();
    }

    /// <summary>
    /// A JPEG this app encoded, made ready to travel: <see cref="Bare"/>, and a plain JFIF header
    /// first when the encoder wrote none (an encoder may leave it out; every Raven takes a photo
    /// only with one). Null for bytes that are not a JPEG. The result still goes through
    /// <see cref="Check"/> before it is sent.
    /// </summary>
    public static byte[]? ForSending(ReadOnlySpan<byte> encoded)
    {
        byte[]? bare = Bare(encoded);
        if (bare is null) return null;
        (IReadOnlyList<JpegSegment> Segments, int ScanStart)? found = Parts(bare);
        if (found is null) return null;
        foreach (JpegSegment segment in found.Value.Segments)
        {
            if (segment.Marker == APP0) return bare;
        }
        var output = new byte[bare.Length + PlainJfif.Length];
        output[0] = 0xFF;
        output[1] = SOI;
        PlainJfif.CopyTo(output, 2);
        Array.Copy(bare, 2, output, 2 + PlainJfif.Length, bare.Length - 2);
        return output;
    }
}

/// <summary>
/// The limits a JPEG from a friend is checked against (API.md, "Photos" and "Your picture"; the
/// Mac's, the iPhone's and the Linux app's receive rules). <see cref="MinSide"/> is a preview's
/// smallest side, read after the walk.
/// </summary>
public readonly record struct JpegLimits(int MaxBytes, int MaxSide, bool Square, int MinSide = 0)
{
    /// <summary>A photo: at most 1,048,576 bytes and 4,096 px a side (the engine allows up to 16,384).</summary>
    public static JpegLimits Photo => new(1_048_576, 4_096, false);

    /// <summary>A photo's preview: at most 1,536 bytes and 64 px a side.</summary>
    public static JpegLimits PhotoPreview => new(1_536, 64, false);

    /// <summary>A profile picture: square, at most 60,000 bytes and 512 px a side.</summary>
    public static JpegLimits Picture => new(60_000, 512, true);

    /// <summary>A profile picture's preview: square, at most 1,536 bytes, 16 to 64 px a side.</summary>
    public static JpegLimits PicturePreview => new(1_536, 64, true, 16);
}

/// <summary>
/// A JPEG that passed <see cref="JpegCheck"/>: the only form in which the app hands a friend's
/// bytes (a photo, a preview, a picture) to an image decoder. It can be made only by the check,
/// and it keeps its own copy of the bytes, so nothing the caller does to its array after the check
/// reaches the decoder.
/// </summary>
public sealed class CheckedJpeg
{
    private readonly byte[] _bytes;

    private CheckedJpeg(byte[] bytes, JpegShape shape)
    {
        _bytes = bytes;
        Shape = shape;
    }

    /// <summary>The sides the frame says; the decoder must report the same, or the picture is not shown.</summary>
    public JpegShape Shape { get; }

    public int Length => _bytes.Length;

    /// <summary>The checked bytes, read only.</summary>
    public ReadOnlySpan<byte> Span => _bytes;

    /// <summary>A read only stream over the checked bytes, for the decoder.</summary>
    public Stream OpenRead() => new MemoryStream(_bytes, writable: false);

    /// <summary>A copy of the checked bytes (to write a staged file, or to send).</summary>
    public byte[] ToArray() => (byte[])_bytes.Clone();

    /// <summary>The same check for an array (so async code holds no span).</summary>
    public static CheckedJpeg? From(byte[] data, JpegLimits limits, out JpegProblem? problem)
        => From(data.AsSpan(), limits, out problem);

    /// <summary>
    /// The checked JPEG, or null with <paramref name="problem"/> saying why not: first the three
    /// bytes every JPEG starts with (FF D8 FF, the engine's rule), then every rule of the walk.
    /// </summary>
    public static CheckedJpeg? From(ReadOnlySpan<byte> data, JpegLimits limits, out JpegProblem? problem)
    {
        if (data.Length < 3 || data[0] != 0xFF || data[1] != 0xD8 || data[2] != 0xFF)
        {
            problem = JpegProblem.Refused("no start marker");
            return null;
        }
        problem = JpegCheck.Check(data, limits.MaxBytes, limits.MaxSide, limits.Square, out JpegShape shape);
        if (problem is not null) return null;
        if (shape.Width < limits.MinSide || shape.Height < limits.MinSide)
        {
            problem = JpegProblem.Refused("a preview of too few pixels");
            return null;
        }
        return new CheckedJpeg(data.ToArray(), shape);
    }

    /// <summary>The decoder reported the sides the check read.</summary>
    public bool DecodedMatches(int width, int height) => width == Shape.Width && height == Shape.Height;
}
