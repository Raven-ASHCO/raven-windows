using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Text;

namespace Raven.Windows.Core.Media;

/// <summary>What a message row shows above its time and status.</summary>
public enum RowContentKind
{
    /// <summary>
    /// Words alone, as a plain bubble: a message with nothing attached, or something this version
    /// can not show (needs_update, a voice message, a file, a kind or a state it does not know),
    /// which is its sentence. Never an empty bubble.
    /// </summary>
    Text,

    /// <summary>A photo: its picture, or its blurred preview while it comes, and its caption.</summary>
    Photo,

    /// <summary>A photo that can not be shown (no longer available, a check failed): plain words in its place, and its caption.</summary>
    NoPhoto,
}

/// <summary>What a message row shows (the Linux app's photos.rs RowContent, the iPhone's and the Mac's rules).</summary>
public sealed record RowContent(RowContentKind Kind, string Text, string Words, string Caption)
{
    public static RowContent Plain(string text) => new(RowContentKind.Text, text, "", "");

    public static RowContent Photo(string caption) => new(RowContentKind.Photo, "", "", caption);

    public static RowContent NoPhoto(string words, string caption) => new(RowContentKind.NoPhoto, "", words, caption);

    /// <summary>The words of a row whose photo is shown in words instead (it failed the check, or its decoder): the words, and its caption.</summary>
    public static RowContent Refused(string caption) => NoPhoto(WindowsText.Get("windows.photo.notShown"), caption);

    public static RowContent Of(string text, Attachment? attachment, bool mine)
    {
        if (attachment is null) return Plain(text);
        string sentence = text.Length == 0 ? WindowsText.Get("windows.photo.needsUpdate") : text;
        if (attachment.Kind != AttachmentKinds.Photo || attachment.Id.Length == 0) return Plain(sentence);
        switch (attachment.State)
        {
            case AttachmentStates.Gone:
                return NoPhoto(WindowsText.Get("windows.photo.gone"), text);
            // A friend's photo that failed a check; one of yours that was not sent still shows.
            case AttachmentStates.Failed when !mine:
                return Refused(text);
            case AttachmentStates.Offered:
            case AttachmentStates.Downloading:
            case AttachmentStates.Ready:
            case AttachmentStates.Failed:
            case AttachmentStates.Sending:
            case AttachmentStates.Sent:
            case AttachmentStates.Delivered:
            case AttachmentStates.Waiting:
                return Photo(text);
            default:
                // needs_update, or a state this version does not know.
                return Plain(sentence);
        }
    }

    /// <summary>What a message row shows.</summary>
    public static RowContent Of(Message m) => Of(m.Text, m.Attachment, m.IsOutgoing);

    /// <summary>
    /// The row as a screen reader says it, before its time and status: a message's words; a photo
    /// as "Photo from Ali" or "Your photo", its caption, and while its bytes move that and how far
    /// they are (a whole percent).
    /// </summary>
    public string Spoken(Attachment? attachment, bool mine, string from)
    {
        switch (Kind)
        {
            case RowContentKind.Text:
                return Text;
            case RowContentKind.NoPhoto:
            {
                // A photo that is gone says that it was a photo.
                string said = Words == WindowsText.Get("windows.photo.gone")
                    ? WindowsText.Get("windows.photo") + ", " + Words
                    : Words;
                return Caption.Length == 0 ? said : said + ", " + Caption;
            }
            default:
            {
                var parts = new List<string>
                {
                    mine ? WindowsText.Get("windows.photo.yours")
                    : from.Length == 0 ? WindowsText.Get("windows.photo")
                    : WindowsText.Format("windows.photo.from", ("name", from)),
                };
                if (Caption.Length > 0) parts.Add(Caption);
                if (attachment is not null && PhotoRules.IsMoving(attachment.State))
                {
                    parts.Add(WindowsText.Get(mine ? "windows.photo.sending" : "windows.photo.coming"));
                    // A photo only offered has no bytes moving: no "0 percent".
                    if (attachment.State != AttachmentStates.Offered)
                        parts.Add(WindowsText.Format("windows.photo.percent", ("n", PhotoRules.Percent(attachment))));
                }
                return string.Join(", ", parts);
            }
        }
    }

    /// <summary>The row as Message details quotes it: a photo as "Photo", with its caption after a middle dot.</summary>
    public string Quoted() => Kind switch
    {
        RowContentKind.Text => Text,
        RowContentKind.Photo when Caption.Length == 0 => WindowsText.Get("windows.photo"),
        RowContentKind.Photo => WindowsText.Get("windows.photo") + " · " + Caption,
        _ when Caption.Length == 0 => Words,
        _ => Words + " · " + Caption,
    };
}

/// <summary>
/// Photos in a chat, without WinUI (API.md, "Photos"; the iPhone, Mac and Linux apps' rules): the
/// states, the checks a friend's bytes pass before any decoder sees them, the room a photo takes,
/// captions, and how a photo to send is made (sizes and qualities; the pixels are WinUI's).
/// </summary>
public static class PhotoRules
{
    /// <summary>The most bytes a photo has (API.md: 1,048,576).</summary>
    public const int PhotoMaxBytes = 1_048_576;
    /// <summary>The longest side of a friend's photo taken here (the Mac's and the iPhone's receive rule; the engine allows up to 16,384).</summary>
    public const int PhotoMaxSide = 4_096;
    /// <summary>A row's preview: at most 1,536 bytes and 64 px a side.</summary>
    public const int PreviewMaxBytes = 1_536;
    public const int PreviewMaxSide = 64;
    /// <summary>The base64 of 1,536 bytes is 2,048 characters: a longer preview_b64 is not even decoded.</summary>
    public const int PreviewMaxB64 = 2_048;
    /// <summary>The most a caption holds, in UTF-8 bytes (RAVEN_ATTACHMENT_V1).</summary>
    public const int CaptionBytes = 2_000;
    /// <summary>Decoded photos of the chat bubbles kept in memory, in bytes of pixels: about thirty photos of a bubble's size (the Mac's 64 MiB).</summary>
    public const long BubbleMemory = 64L * 1_048_576;

    /// <summary>
    /// How a photo to send is made (the iPhone's and the Mac's PhotoPrep): its long side and JPEG
    /// quality, tried in this order until it fits; at most 1,048,576 bytes, or what the engine
    /// says if that is less.
    /// </summary>
    public static readonly IReadOnlyList<(int Side, int Quality)> SendSteps = new[]
    {
        (1_600, 80), (1_600, 70), (1_600, 60), (1_600, 50), (1_280, 50), (1_024, 50),
    };
    /// <summary>The preview: 32 px on its long side at these qualities, then 16 px.</summary>
    public static readonly IReadOnlyList<int> PreviewSides = new[] { 32, 16 };
    public static readonly IReadOnlyList<int> PreviewQualities = new[] { 40, 30, 20, 10, 1 };
    /// <summary>A file with more pixels than this (read from its header before any decode) is no photo Raven makes ready.</summary>
    public const long SendMaxPixels = 120_000_000;
    /// <summary>A file larger than this is not read for a photo.</summary>
    public const long SendMaxFile = 100L * 1_048_576;
    /// <summary>Save writes the photo again from its pixels at this quality, named so.</summary>
    public const int SaveQuality = 92;
    public const string SaveName = "Photo.jpg";

    /// <summary>Its bytes are on their way: yours going, a friend's coming (or only offered). The progress ring shows.</summary>
    public static bool IsMoving(string state)
        => state is AttachmentStates.Sending or AttachmentStates.Offered or AttachmentStates.Downloading;

    /// <summary>How far its bytes are, 0 to 1.</summary>
    public static double Fraction(Attachment a)
        => a.Bytes <= 0 ? 0.0 : Math.Clamp((double)a.BytesDone / a.Bytes, 0.0, 1.0);

    /// <summary>How far its bytes are, as a whole percent (rounded, as a screen reader says it).</summary>
    public static int Percent(Attachment a) => (int)Math.Round(Fraction(a) * 100.0, MidpointRounding.AwayFromZero);

    /// <summary>The engine gives the bytes: of yours always, of a friend's once ready.</summary>
    public static bool Readable(bool mine, string state) => mine || state == AttachmentStates.Ready;

    /// <summary>The state the row's status shows: the message's own, and not sent when its photo was not.</summary>
    public static string ShownState(Message m)
    {
        bool photoFailed = m.Attachment?.State == AttachmentStates.Failed;
        return m.IsOutgoing && photoFailed && m.State != MessageStates.Delivered ? MessageStates.Failed : m.State;
    }

    /// <summary>A photo of yours that is not all with the friend yet: it can be stopped (attachments.cancel).</summary>
    public static bool CanStop(Message m) => m.IsOutgoing && m.State != MessageStates.Delivered
        && m.Attachment is { Kind: AttachmentKinds.Photo, Id.Length: > 0, State: AttachmentStates.Sending or AttachmentStates.Sent or AttachmentStates.Waiting } a
        && (a.Bytes <= 0 || a.BytesDone < a.Bytes);

    /// <summary>An attachment event on a row's photo: the new state and progress. False when the row has no photo of that id.</summary>
    public static bool ApplyEvent(Message m, string id, string state, long bytes, long bytesDone)
    {
        Attachment? a = m.Attachment;
        if (a is null) return false;
        if (id.Length > 0 && a.Id.Length > 0 && a.Id != id) return false;
        a.State = state;
        if (bytes > 0) a.Bytes = bytes;
        a.BytesDone = a.Bytes > 0 ? Math.Min(bytesDone, a.Bytes) : bytesDone;
        return true;
    }

    /// <summary>An attachment event (kind "attachment") on the row it names; false when it is not this row's photo.</summary>
    public static bool ApplyEvent(Message m, RavenEvent e)
    {
        if (e.Kind != EventKinds.Attachment || e.MessageId != m.Id || e.State is null) return false;
        return ApplyEvent(m, e.Id ?? "", e.State, e.Bytes ?? 0, e.BytesDone ?? 0);
    }

    // ---------------------------------------------------------------- the checks

    /// <summary>
    /// A friend's photo, before the decoder: a plain baseline JPEG of at most 1,048,576 bytes and
    /// 4,096 px a side, nothing in it but the picture. Also the first bytes the engine's rule names.
    /// </summary>
    public static CheckedJpeg? CheckPhoto(ReadOnlySpan<byte> jpeg, out JpegProblem? problem)
        => CheckedJpeg.From(jpeg, JpegLimits.Photo, out problem);

    /// <summary>A row's preview, if it has one that passes the same check (at most 1,536 bytes and 64 px a side); a longer text is not decoded.</summary>
    public static CheckedJpeg? PreviewOf(Attachment a)
    {
        if (a.PreviewB64.Length == 0 || a.PreviewB64.Length > PreviewMaxB64) return null;
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(a.PreviewB64);
        }
        catch (FormatException)
        {
            return null;
        }
        return CheckedJpeg.From(bytes, JpegLimits.PhotoPreview, out _);
    }

    // ---------------------------------------------------------------- layout

    private static double Round(double x) => Math.Round(x, MidpointRounding.AwayFromZero);

    /// <summary>
    /// The room a photo takes in a chat (the iPhone's and the Mac's sizes): its own proportions as
    /// its row says them, fitted into 264 by 340 points, no side under 120. A photo much wider or
    /// taller is cut at its edges in the bubble and shown whole in the viewer; a small photo is no
    /// wider than its own pixels while its shorter side keeps 120.
    /// </summary>
    public static (int Width, int Height) BubbleSize(int width, int height)
    {
        const double MaxWidth = 264.0, MaxHeight = 340.0, MinSide = 120.0;
        if (width <= 0 || height <= 0) return ((int)MaxWidth, (int)Round(MaxWidth * 0.75));
        double shape = Math.Clamp((double)width / height, MinSide / MaxHeight, MaxWidth / MinSide);
        double w = MaxWidth;
        double h = w / shape;
        if (h > MaxHeight)
        {
            h = MaxHeight;
            w = h * shape;
        }
        double own = Math.Min(Math.Max(width / w, MinSide / Math.Min(w, h)), 1.0);
        w *= own;
        h *= own;
        return ((int)Math.Max(Round(w), MinSide), (int)Math.Max(Round(h), MinSide));
    }

    /// <summary>The viewer's photo: the whole photo, as large as fits in the room, never larger than its pixels.</summary>
    public static (int Width, int Height) ViewerSize(int width, int height, int roomWidth, int roomHeight)
    {
        double w = width > 0 ? width : 4.0;
        double h = height > 0 ? height : 3.0;
        double scale = Math.Min(roomWidth / w, roomHeight / h);
        if (width > 0) scale = Math.Min(scale, 1.0);
        return (Math.Max((int)Round(w * scale), 1), Math.Max((int)Round(h * scale), 1));
    }

    /// <summary>The viewer decodes a photo at most this many pixels on its long side (the Linux app's VIEWER_MAX_SIDE); it shows it smaller as its window allows.</summary>
    public const int ViewerMaxSide = 2_048;

    /// <summary>The least room a photo keeps in its window, in points (the Linux app's PHOTO_LEAST).</summary>
    public const int PhotoLeast = 96;

    /// <summary>Kept free of a photo's window on its screen's work area, in points: a margin round it (the Linux app's SCREEN_ROOM, 48 by 112).</summary>
    public const int ScreenRoomWidth = 48;
    public const int ScreenRoomHeight = 112;

    /// <summary>
    /// The viewer's parts around its photo, in points at the normal text size: the window's title
    /// bar, its margins, the gaps, the title and time with the buttons (they grow with the text
    /// size Windows is set to), and the caption's box at its tallest (it scrolls beyond that).
    /// </summary>
    public const int ViewerTitleBar = 32;
    public const int ViewerMargin = 24;
    public const int ViewerGap = 12;
    public const int ViewerTextParts = 100;
    public const int ViewerCaptionMost = 120;
    /// <summary>The viewer is never narrower than this, in points: its title and buttons stay whole.</summary>
    public const int ViewerLeastWidth = 360;

    /// <summary>
    /// The first size of a photo's window (the viewer, the send sheet): what it asks for
    /// (<paramref name="natural"/>), never more than its screen's work area less the screen room,
    /// so its buttons stay on the screen; the photo in it shrinks to fit and grows with the window.
    /// Without a screen, what it asks for.
    /// </summary>
    public static (int Width, int Height) PhotoWindow((int Width, int Height) natural, (int Width, int Height)? screen)
    {
        if (screen is not (int sw, int sh)) return natural;
        return (Math.Max(Math.Min(natural.Width, sw - ScreenRoomWidth), 1), Math.Max(Math.Min(natural.Height, sh - ScreenRoomHeight), 1));
    }

    /// <summary>The viewer's parts around its photo (<see cref="ViewerTextParts"/> and the rest), in points, at <paramref name="textScale"/> (Windows' text size, 1 to 2.25).</summary>
    public static (int Width, int Height) ViewerChrome(bool caption, double textScale)
    {
        double text = ViewerTextParts * Math.Clamp(textScale, 1.0, 3.0);
        double height = ViewerTitleBar + 2 * ViewerMargin + ViewerGap + text + (caption ? ViewerGap + ViewerCaptionMost : 0);
        return (2 * ViewerMargin, (int)Math.Ceiling(height));
    }

    /// <summary>
    /// The viewer's first window for a photo of width by height px: the photo as large as fits
    /// beside its parts (<see cref="ViewerChrome"/>) within the screen less the screen room, never
    /// larger than its pixels, then <see cref="PhotoWindow"/>. A 1366 by 768 screen with the
    /// largest text keeps its buttons on the screen.
    /// </summary>
    public static (int Width, int Height) ViewerWindow(int width, int height, bool caption, double textScale, (int Width, int Height)? screen)
    {
        (int cw, int ch) = ViewerChrome(caption, textScale);
        int roomWidth = 1_400, roomHeight = 1_000;
        if (screen is (int sw, int sh))
        {
            roomWidth = sw - ScreenRoomWidth - cw;
            roomHeight = sh - ScreenRoomHeight - ch;
        }
        (int pw, int ph) = ViewerSize(width, height, Math.Max(roomWidth, PhotoLeast), Math.Max(roomHeight, PhotoLeast));
        return PhotoWindow((Math.Max(pw + cw, ViewerLeastWidth), ph + ch), screen);
    }

    /// <summary>
    /// The part of a photo of width by height px that fills a bubble of the room's size (its
    /// middle, cut at the edges that do not fit), as x, y, width, height in the photo's pixels.
    /// </summary>
    public static (int X, int Y, int Width, int Height) Cover(int width, int height, int roomWidth, int roomHeight)
    {
        if (width <= 0 || height <= 0 || roomWidth <= 0 || roomHeight <= 0) return (0, 0, Math.Max(width, 0), Math.Max(height, 0));
        double want = (double)roomWidth / roomHeight;
        double have = (double)width / height;
        if (have > want)
        {
            int w = Math.Clamp((int)Round(height * want), 1, width);
            return ((width - w) / 2, 0, w, height);
        }
        int hh = Math.Clamp((int)Round(width / want), 1, height);
        return (0, (height - hh) / 2, width, hh);
    }

    /// <summary>
    /// The size a photo is decoded at for a room of so many points at <paramref name="scale"/>
    /// pixels a point (1 to 3): enough to cover the room, never more than its own pixels.
    /// </summary>
    public static (int Width, int Height) DecodeSize(int width, int height, int roomWidth, int roomHeight, int scale)
    {
        scale = Math.Clamp(scale, 1, 3);
        int rw = roomWidth * scale;
        int rh = roomHeight * scale;
        if (width <= 0 || height <= 0) return (Math.Max(rw, 1), Math.Max(rh, 1));
        // Cover the room: the photo's shorter side relative to the room decides.
        double k = Math.Min(Math.Max((double)rw / width, (double)rh / height), 1.0);
        return (Math.Max((int)Round(width * k), 1), Math.Max((int)Round(height * k), 1));
    }

    /// <summary>The bytes of decoded pixels a photo of these sides takes (4 a pixel).</summary>
    public static long PixelBytes(int width, int height) => 4L * Math.Max(width, 0) * Math.Max(height, 0);

    /// <summary>A photo row is in sight for this long after the chat last scrolled or changed before its photo is read (one flown past is not), as the Mac and Linux apps.</summary>
    public const int SightWaitMs = 150;

    /// <summary>
    /// A row from <paramref name="top"/> to <paramref name="bottom"/> (points, from the top of the
    /// visible area of <paramref name="view"/> points) is in sight: in the visible area or within one
    /// visible area above or below it (the Mac's ChatSight, the Linux app's in_sight). Only rows in
    /// sight read and decode their photo and preview; a row that leaves sight lets go of them.
    /// </summary>
    public static bool InSight(double top, double bottom, double view)
        => view > 0 && bottom > top && bottom >= -view && top <= 2 * view;

    // ---------------------------------------------------------------- captions

    /// <summary>What was typed, cut at a whole character within the limit (2,000 UTF-8 bytes).</summary>
    public static string CaptionFitted(string typed)
    {
        if (Encoding.UTF8.GetByteCount(typed) <= CaptionBytes) return typed;
        int bytes = 0;
        var cut = new StringBuilder();
        foreach (Rune rune in typed.EnumerateRunes())
        {
            int size = rune.Utf8SequenceLength;
            if (bytes + size > CaptionBytes) break;
            bytes += size;
            cut.Append(rune.ToString());
        }
        return cut.ToString();
    }

    /// <summary>The caption as it goes: no white space around it, within the limit.</summary>
    public static string Caption(string typed) => CaptionFitted(typed.Trim()).Trim();

    /// <summary>
    /// The text reads from right to left: its first letter is of a right to left script (Hebrew,
    /// Arabic and the scripts near them). Its caption then follows that direction (the view sets
    /// the direction once, and never forces the alignment as well).
    /// </summary>
    public static bool RightToLeft(string text)
    {
        foreach (Rune c in text.EnumerateRunes())
        {
            int u = c.Value;
            bool rtl = (u >= 0x0590 && u <= 0x08FF)
                || (u >= 0xFB1D && u <= 0xFDFF)
                || (u >= 0xFE70 && u <= 0xFEFF)
                || (u >= 0x10800 && u <= 0x10FFF)
                || (u >= 0x1E800 && u <= 0x1EFFF);
            if (rtl) return true;
            if (Rune.IsLetter(c)) return false;
        }
        return false;
    }

    // ---------------------------------------------------------------- sending

    /// <summary>The most bytes a photo may have for this friend: the engine's max_bytes when it says less than 1,048,576.</summary>
    public static int SendLimit(long maxBytes) => maxBytes <= 0 ? PhotoMaxBytes : (int)Math.Min(maxBytes, PhotoMaxBytes);

    /// <summary>The sides of a photo of width by height with its long side at most <paramref name="longSide"/> (never made larger).</summary>
    public static (int Width, int Height) FitLongSide(int width, int height, int longSide)
    {
        int side = Math.Max(width, height);
        if (side <= longSide || side <= 0) return (Math.Max(width, 1), Math.Max(height, 1));
        double k = (double)longSide / side;
        return (Math.Max((int)Round(width * k), 1), Math.Max((int)Round(height * k), 1));
    }

    /// <summary>A photo made to travel passes the receivers' check: what this app sends is what every Raven takes.</summary>
    public static bool Sendable(ReadOnlySpan<byte> jpeg, int limit) => jpeg.Length <= limit && CheckPhoto(jpeg, out _) is not null;

    /// <summary>A preview made to travel passes the preview check.</summary>
    public static bool SendablePreview(ReadOnlySpan<byte> jpeg) => CheckedJpeg.From(jpeg, JpegLimits.PhotoPreview, out _) is not null;

    /// <summary>
    /// How a picture whose metadata says <paramref name="exif"/> (EXIF orientation, 1 to 8) stands
    /// upright: mirrored left to right first when <c>Mirror</c>, then turned clockwise by
    /// <c>Degrees</c> (as <see cref="StandUpright{T}"/> does it). Any other value: as it is. What goes
    /// to a friend is drawn upright and carries no orientation of its own.
    /// </summary>
    public static (int Degrees, bool Mirror) Orientation(int exif) => exif switch
    {
        2 => (0, true),
        3 => (180, false),
        4 => (180, true),
        5 => (270, true),
        6 => (90, false),
        7 => (90, true),
        8 => (270, false),
        _ => (0, false),
    };

    /// <summary>
    /// Pixels (one value each, row after row from the top) stood upright as <see cref="Orientation"/>
    /// says: mirrored left to right first when <paramref name="mirror"/>, then turned clockwise by
    /// <paramref name="degrees"/> (0, 90, 180 or 270; any other value turns nothing). Turned a
    /// quarter, the width and the height change places. What a photo to send is drawn from, and what
    /// Move and zoom shows and cuts: both stand upright this one way.
    /// </summary>
    public static T[] StandUpright<T>(ReadOnlySpan<T> pixels, int width, int height, int degrees, bool mirror, out int uprightWidth, out int uprightHeight)
    {
        if (width <= 0 || height <= 0 || pixels.Length != width * height)
            throw new ArgumentException("the pixels are not width by height", nameof(pixels));
        bool sideways = degrees is 90 or 270;
        uprightWidth = sideways ? height : width;
        uprightHeight = sideways ? width : height;
        var upright = new T[pixels.Length];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                // (x, y) in the mirrored picture is (width - 1 - x, y) in the stored one.
                T pixel = pixels[y * width + (mirror ? width - 1 - x : x)];
                (int ux, int uy) = degrees switch
                {
                    90 => (height - 1 - y, x),
                    180 => (width - 1 - x, height - 1 - y),
                    270 => (y, width - 1 - x),
                    _ => (x, y),
                };
                upright[uy * uprightWidth + ux] = pixel;
            }
        }
        return upright;
    }

    /// <summary>The kinds of file the + button offers, by their ending (the formats ImageHeader reads); a dropped or pasted file of another kind is no photo.</summary>
    public static readonly IReadOnlyList<string> SendTypes = new[]
    {
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".heic", ".heif", ".avif", ".tif", ".tiff",
    };

    /// <summary>The file's name ends like a photo (<see cref="SendTypes"/>, in any case).</summary>
    public static bool IsPhotoName(string? name)
    {
        string ending = System.IO.Path.GetExtension(name ?? string.Empty);
        return ending.Length > 0 && SendTypes.Contains(ending, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A file on this computer's own drives: a full path that starts with a drive letter. A file
    /// with no path (a link, a file a program streams in), a network place (\\server\share, a web
    /// folder) or a device path gives no photo and is never read, so nothing is fetched.
    /// </summary>
    public static bool LocalFile(string? path)
        => path is { Length: >= 3 } p && char.IsAsciiLetter(p[0]) && p[1] == ':' && (p[2] == '\\' || p[2] == '/');

    /// <summary>The engine's reason why no photo can go, as a sentence: with a final period when it has no end of its own (the Linux app's as_sentence).</summary>
    public static string AsSentence(string? why)
    {
        string w = (why ?? string.Empty).Trim();
        return w.Length == 0 || w.EndsWith('.') || w.EndsWith('!') || w.EndsWith('?') ? w : w + ".";
    }

    /// <summary>
    /// A paste that is one web address and nothing else (a browser's Copy Image puts it beside the
    /// image): the image goes, not the address, and the address is never fetched.
    /// </summary>
    public static bool SingleLink(string text)
    {
        string t = text.Trim();
        return (t.StartsWith("https://", StringComparison.Ordinal) || t.StartsWith("http://", StringComparison.Ordinal))
            && !t.Any(char.IsWhiteSpace);
    }
}

/// <summary>
/// Decoded pictures kept in memory up to a limit in bytes of pixels: when a new one would go over,
/// the ones looked at longest ago go first. One larger than the whole limit is not kept. Memory
/// only: nothing is ever written to disk. Not thread safe: the UI thread owns it.
/// </summary>
public sealed class PhotoMemory<TValue>
{
    private readonly long _limit;
    /// <summary>Oldest first.</summary>
    private readonly List<(string Id, TValue Value, long Cost)> _items = new();

    public PhotoMemory(long limit) => _limit = limit;

    public long Used { get; private set; }

    public int Count => _items.Count;

    /// <summary>The picture for <paramref name="id"/>, now the newest looked at.</summary>
    public bool TryGet(string id, out TValue? value)
    {
        int at = _items.FindIndex(i => i.Id == id);
        if (at < 0)
        {
            value = default;
            return false;
        }
        (string Id, TValue Value, long Cost) item = _items[at];
        _items.RemoveAt(at);
        _items.Add(item);
        value = item.Value;
        return true;
    }

    public bool Contains(string id) => _items.Exists(i => i.Id == id);

    /// <summary>Keep <paramref name="value"/> for <paramref name="id"/> at <paramref name="cost"/> bytes; the ids that went to make room.</summary>
    public IReadOnlyList<string> Insert(string id, TValue value, long cost)
    {
        Remove(id);
        if (cost > _limit) return Array.Empty<string>();
        var gone = new List<string>();
        while (Used + cost > _limit && _items.Count > 0)
        {
            (string oldId, _, long oldCost) = _items[0];
            _items.RemoveAt(0);
            Used -= oldCost;
            gone.Add(oldId);
        }
        _items.Add((id, value, cost));
        Used += cost;
        return gone;
    }

    public void Remove(string id)
    {
        int at = _items.FindIndex(i => i.Id == id);
        if (at < 0) return;
        Used -= _items[at].Cost;
        _items.RemoveAt(at);
    }

    /// <summary>Only these stay (a chat was cleared or a friend removed: its photos go from memory at once).</summary>
    public void KeepOnly(IReadOnlySet<string> ids)
    {
        _items.RemoveAll(i => !ids.Contains(i.Id));
        Used = _items.Sum(i => i.Cost);
    }

    /// <summary>Everything goes (a lock).</summary>
    public void Clear()
    {
        _items.Clear();
        Used = 0;
    }
}
