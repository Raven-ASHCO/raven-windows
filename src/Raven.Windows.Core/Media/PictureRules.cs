using System;
using System.Collections.Generic;
using System.Linq;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Text;

namespace Raven.Windows.Core.Media;

/// <summary>Whose picture stands in an avatar's circle: yours (Address null) or a friend's.</summary>
public readonly record struct PictureOwner(string? Address)
{
    public static PictureOwner Me => new(null);

    public static PictureOwner Friend(string address) => new(address);

    public bool IsMe => Address is null;
}

/// <summary>
/// Profile pictures (API.md, "Your picture"), the rules without WinUI: what a friend's picture must
/// be before any decoder sees it, how your picture is made to travel, what an avatar goes by, the
/// measures of Move and zoom and what Settings says. The same rules as the iPhone, Mac and Linux
/// apps (their PicturePrep, PictureStore and CropGeometry; the Linux app's pictures.rs).
/// Version 1: one picture, seen only by the friends you verified; a friend's picture is shown only
/// while the engine's row carries its member, and its pixels stay in memory only.
/// </summary>
public static class PictureRules
{
    public const int PictureMaxBytes = 60_000;
    public const int PictureMaxSide = 512;
    /// <summary>The side the apps send.</summary>
    public const int PictureSide = 384;
    /// <summary>The smallest side a picture is made smaller to, and each step.</summary>
    public const int SmallestSide = 256;
    public const int SideStep = 32;
    /// <summary>A preview is 16 to 64 px a side (the apps send 32).</summary>
    public const int PreviewMinSide = 16;
    public const int PreviewSide = 32;
    /// <summary>The long side of the photo under the round window, at most.</summary>
    public const int WorkSide = 2_048;
    /// <summary>In an avatar a picture is decoded this many px a side at most (the largest avatar is 64 points, three times that on a 3x screen).</summary>
    public const int AvatarSide = 192;
    /// <summary>16 MiB of pixels: about a hundred avatars.</summary>
    public const long Memory = 16L * 1_048_576;
    /// <summary>A picture can be set 3 times a day.</summary>
    public const int ChangesADay = 3;

    /// <summary>
    /// What is tried, in this order, until the JPEG fits in 60,000 bytes: quality 70, then less by
    /// 5 at a time down to 40, then at 40 a side 32 px smaller each time, never under 256.
    /// </summary>
    public static IReadOnlyList<(int Side, int Quality)> Steps()
    {
        var steps = new List<(int Side, int Quality)>();
        for (int i = 0; i <= 6; i++) steps.Add((PictureSide, 70 - 5 * i));
        for (int side = PictureSide - SideStep; side >= SmallestSide; side -= SideStep) steps.Add((side, 40));
        return steps;
    }

    /// <summary>A friend's picture, before the decoder: the strict check, square, at most 60,000 bytes and 512 px a side.</summary>
    public static CheckedJpeg? CheckPicture(ReadOnlySpan<byte> jpeg, out JpegProblem? problem)
        => CheckedJpeg.From(jpeg, JpegLimits.Picture, out problem);

    /// <summary>A picture's preview, before the decoder: the same rules, square, at most 1,536 bytes and 16 to 64 px a side.</summary>
    public static CheckedJpeg? CheckPreview(ReadOnlySpan<byte> jpeg, out JpegProblem? problem)
        => CheckedJpeg.From(jpeg, JpegLimits.PicturePreview, out problem);

    /// <summary>What picture.set takes: a picture this app made passes the check its friends' apps make.</summary>
    public static bool Sendable(ReadOnlySpan<byte> jpeg, ReadOnlySpan<byte> preview)
        => CheckPicture(jpeg, out _) is not null && CheckPreview(preview, out _) is not null;

    /// <summary>The picture member a friend's avatar goes by: only for a friend you verified and did not block, only in a state this app knows. Null: the letter.</summary>
    public static ContactPicture? MemberOf(Contact c)
    {
        ContactPicture? m = c.Picture;
        if (m is null || !c.Verified || c.Blocked) return null;
        return m.State is PictureStates.Preview or PictureStates.Ready ? m : null;
    }

    /// <summary>Your own member: your picture once you set one.</summary>
    public static ContactPicture? MyMember(PictureMine mine)
        => mine.Set ? new ContactPicture { Seq = mine.Seq, State = PictureStates.Ready } : null;

    // ---------------------------------------------------------------- words

    /// <summary>Under the buttons in Settings: how many of your verified friends have your picture.</summary>
    public static string? HaveItLine(PictureMine mine)
    {
        if (!mine.Set || mine.Friends == 0) return null;
        return mine.Friends == 1
            ? WindowsText.Format("windows.picture.haveItOne", ("have", mine.HaveIt))
            : WindowsText.Format("windows.picture.haveIt", ("have", mine.HaveIt), ("n", mine.Friends));
    }

    /// <summary>The day's limit is reached: the sentence that says so, while Choose photo rests.</summary>
    public static string? LimitLine(PictureMine mine) => mine.ChangesLeft == 0 ? WindowsText.Get("windows.picture.limit") : null;

    /// <summary>Under the round window: how many friends will see the picture (those whose Raven can take it); with none, nothing.</summary>
    public static string? WillBeSeenLine(PictureMine mine)
    {
        int n = Math.Max(0, mine.Friends - mine.NeedNewer);
        return n switch
        {
            0 => null,
            1 => WindowsText.Get("windows.picture.seenByOne"),
            _ => WindowsText.Format("windows.picture.seenBy", ("n", n)),
        };
    }
}

/// <summary>
/// The pictures the screens show, decoded: in memory only. Kept by owner and seq; the small
/// preview and the picture itself apart, each under the seq it was read for. Another seq, or no
/// member any more, and both go. At most a limit of bytes of pixels, the previews counted too:
/// when a new picture would go over, the pictures looked at longest ago go first (their avatars
/// show the preview or the letter until their picture is read again); a preview (at most 64 px a
/// side) is never let go of to make room. Not thread safe: the UI thread owns it.
/// </summary>
public sealed class PictureStore<TValue>
{
    private sealed record Kept(long Seq, TValue Value, int Side);

    private readonly long _limit;
    private readonly Dictionary<PictureOwner, Kept> _images = new();
    private readonly Dictionary<PictureOwner, Kept> _previews = new();
    /// <summary>Pictures whose bytes failed the checks, by the seq that failed: the letter shows, and they are not read again.</summary>
    private readonly Dictionary<PictureOwner, long> _refused = new();
    private readonly Dictionary<PictureOwner, long> _costs = new();
    private readonly Dictionary<PictureOwner, long> _previewCosts = new();
    /// <summary>The one looked at longest ago first.</summary>
    private readonly List<PictureOwner> _order = new();

    public PictureStore(long limit) => _limit = limit;

    public long Bytes { get; private set; }

    public bool IsEmpty => _images.Count == 0 && _previews.Count == 0 && _refused.Count == 0;

    public bool TryImage(PictureOwner owner, long seq, out TValue? value) => TryKept(_images, owner, seq, out value);

    public bool TryPreview(PictureOwner owner, long seq, out TValue? value) => TryKept(_previews, owner, seq, out value);

    private static bool TryKept(Dictionary<PictureOwner, Kept> from, PictureOwner owner, long seq, out TValue? value)
    {
        if (from.TryGetValue(owner, out Kept? kept) && kept.Seq == seq)
        {
            value = kept.Value;
            return true;
        }
        value = default;
        return false;
    }

    /// <summary>The side the kept picture was decoded for; 0 when none is kept.</summary>
    public int Side(PictureOwner owner, long seq) => _images.TryGetValue(owner, out Kept? kept) && kept.Seq == seq ? kept.Side : 0;

    public bool IsRefused(PictureOwner owner, long seq) => _refused.TryGetValue(owner, out long refused) && refused == seq;

    /// <summary>A picture is in sight: it is now the last to go.</summary>
    public void Seen(PictureOwner owner)
    {
        if (_costs.ContainsKey(owner) && (_order.Count == 0 || _order[^1] != owner))
        {
            _order.Remove(owner);
            _order.Add(owner);
        }
    }

    /// <summary>
    /// Keep a picture decoded for <paramref name="side"/> px, letting go of the ones looked at
    /// longest ago until all fit; the owners let go of (their avatars let go of the picture too,
    /// so the limit counts every picture the avatars hold). One larger than the whole limit is not kept.
    /// </summary>
    public IReadOnlyList<PictureOwner> Insert(TValue value, PictureOwner owner, long seq, int side, long cost)
    {
        RemoveImage(owner);
        _refused.Remove(owner);
        if (_previews.TryGetValue(owner, out Kept? preview) && preview.Seq != seq) RemovePreview(owner);
        if (cost > _limit) return Array.Empty<PictureOwner>();
        var gone = new List<PictureOwner>();
        while (Bytes + cost > _limit && _order.Count > 0)
        {
            gone.Add(_order[0]);
            RemoveImage(_order[0]);
        }
        _images[owner] = new Kept(seq, value, side);
        _costs[owner] = cost;
        _order.Add(owner);
        Bytes += cost;
        return gone;
    }

    /// <summary>Keep a picture's preview, its <paramref name="cost"/> in bytes of pixels counted in <see cref="Bytes"/>.</summary>
    public void InsertPreview(TValue value, PictureOwner owner, long seq, long cost = 0)
    {
        if (_images.TryGetValue(owner, out Kept? image) && image.Seq != seq) RemoveImage(owner);
        RemovePreview(owner);
        _previews[owner] = new Kept(seq, value, 0);
        _previewCosts[owner] = Math.Max(cost, 0);
        Bytes += Math.Max(cost, 0);
    }

    /// <summary>Its bytes are no picture Raven shows.</summary>
    public void Refuse(PictureOwner owner, long seq)
    {
        Forget(owner);
        _refused[owner] = seq;
    }

    /// <summary>Everything kept for this owner goes.</summary>
    public void Forget(PictureOwner owner)
    {
        RemoveImage(owner);
        RemovePreview(owner);
        _refused.Remove(owner);
    }

    /// <summary>Only these owners stay, each at this seq.</summary>
    public void Keep(IReadOnlyDictionary<PictureOwner, long> members)
    {
        foreach (PictureOwner owner in _images.Where(p => !members.TryGetValue(p.Key, out long seq) || seq != p.Value.Seq).Select(p => p.Key).ToList())
            RemoveImage(owner);
        foreach (PictureOwner owner in _previews.Where(p => !members.TryGetValue(p.Key, out long seq) || seq != p.Value.Seq).Select(p => p.Key).ToList())
            RemovePreview(owner);
        foreach (PictureOwner owner in _refused.Where(p => !members.TryGetValue(p.Key, out long seq) || seq != p.Value).Select(p => p.Key).ToList())
            _refused.Remove(owner);
    }

    /// <summary>Everything goes, the previews too (a lock).</summary>
    public void Clear()
    {
        _images.Clear();
        _previews.Clear();
        _refused.Clear();
        _costs.Clear();
        _previewCosts.Clear();
        _order.Clear();
        Bytes = 0;
    }

    private void RemovePreview(PictureOwner owner)
    {
        _previews.Remove(owner);
        if (_previewCosts.Remove(owner, out long cost)) Bytes -= cost;
    }

    private void RemoveImage(PictureOwner owner)
    {
        if (!_costs.TryGetValue(owner, out long cost)) return;
        _costs.Remove(owner);
        _images.Remove(owner);
        _order.Remove(owner);
        Bytes -= cost;
    }
}

/// <summary>
/// The measures of Move and zoom (points): a photo under a round window, never smaller than the
/// window. Offsets are from the window's middle. The same numbers as the other apps' CropGeometry.
/// </summary>
public static class PictureCrop
{
    /// <summary>The window's width, and the room around it.</summary>
    public const double Diameter = 300.0;
    public const double Margin = 20.0;
    /// <summary>One press of an arrow key moves the photo this far.</summary>
    public const double Step = 10.0;
    /// <summary>One press of + or - (or a turn of the wheel) looks this much closer or wider.</summary>
    public const double ZoomStep = 1.25;
    /// <summary>The Zoom slider moves this much a key, and this much a page (1: the photo just fills the window).</summary>
    public const double SliderStep = 0.05;
    public const double SliderPage = 0.25;
    /// <summary>How long the round window takes to open as Move and zoom comes up, and the hole it opens from (a part of the window).</summary>
    public const int IrisMs = 620;
    public const double IrisFrom = 0.12;

    /// <summary>
    /// How far the round window is open at <paramref name="t"/> (0 to 1 of <see cref="IrisMs"/>):
    /// quick at first, a touch past open, then settled, as a camera's iris (the Linux app's iris).
    /// </summary>
    public static double Iris(double t)
    {
        double u = Math.Clamp(t, 0.0, 1.0) - 1.0;
        return 1.0 + 2.2 * u * u * u + 1.2 * u * u;
    }

    /// <summary>How many points one pixel takes when the photo just fills the window.</summary>
    public static double Fill((double W, double H) photo, double d) => d / Math.Max(Math.Min(photo.W, photo.H), 1.0);

    /// <summary>The closest look: until the window holds as many pixels as a picture has (384), and three times at the least.</summary>
    public static double Closest((double W, double H) photo) => Math.Max(Math.Min(photo.W, photo.H) / PictureRules.PictureSide, 3.0);

    /// <summary>How large the photo is shown at <paramref name="zoom"/> (1: it just fills the window).</summary>
    public static (double W, double H) Shown((double W, double H) photo, double d, double zoom)
    {
        double each = Fill(photo, d) * zoom;
        return (photo.W * each, photo.H * each);
    }

    /// <summary>The offset kept so that none of the window is uncovered.</summary>
    public static (double X, double Y) Clamped((double X, double Y) offset, (double W, double H) shown, double d)
    {
        double x = Math.Max((shown.W - d) / 2.0, 0.0);
        double y = Math.Max((shown.H - d) / 2.0, 0.0);
        return (Math.Clamp(offset.X, -x, x), Math.Clamp(offset.Y, -y, y));
    }

    /// <summary>The offset after a move, kept as a drag is.</summary>
    public static (double X, double Y) Moved((double X, double Y) offset, (double X, double Y) by, (double W, double H) shown, double d)
        => Clamped((offset.X + by.X, offset.Y + by.Y), shown, d);

    /// <summary>A closer or wider look about the window's middle: the new zoom (between 1 and Closest) and offset.</summary>
    public static (double Zoom, (double X, double Y) Offset) Look(double zoom, (double X, double Y) offset, double wanted, (double W, double H) photo, double d)
    {
        double next = Math.Clamp(wanted, 1.0, Closest(photo));
        double ratio = next / Math.Max(zoom, 0.0001);
        return (next, Clamped((offset.X * ratio, offset.Y * ratio), Shown(photo, d, next), d));
    }

    /// <summary>The square of the photo in the window, in the photo's pixels from its top left: (x, y, side).</summary>
    public static (double X, double Y, double Side) Square((double X, double Y) offset, (double W, double H) shown, (double W, double H) pixels, double d)
    {
        if (shown.W <= 0 || shown.H <= 0) return (0, 0, 0);
        double each = pixels.W / shown.W;
        double x = (shown.W - d) / 2.0 - offset.X;
        double y = (shown.H - d) / 2.0 - offset.Y;
        return (x * each, y * each, d * each);
    }

    /// <summary>The square as it is cut: whole pixels, square, inside the photo. Null for a photo or a square with no pixels.</summary>
    public static (int X, int Y, int Side)? Cut((double X, double Y, double Side) square, int width, int height)
    {
        (double x, double y, double s) = square;
        if (width <= 0 || height <= 0 || !double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(s)) return null;
        double side = Math.Round(Math.Min(s, Math.Min(width, height)), MidpointRounding.AwayFromZero);
        if (side < 1.0) return null;
        x = Math.Min(Math.Max(Math.Round(x, MidpointRounding.AwayFromZero), 0.0), width - side);
        y = Math.Min(Math.Max(Math.Round(y, MidpointRounding.AwayFromZero), 0.0), height - side);
        return ((int)x, (int)y, (int)side);
    }
}
