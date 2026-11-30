#if DEBUG
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Media;
using Raven.Windows.Core.Text;

namespace Raven.Windows.Core.Mock;

/// <summary>
/// Profile pictures in the mock, following desktop/api/API.md ("Your picture"), as the Linux app's
/// mock has them. Your own: <c>picture.set</c> checks it as the engine does (the strict check,
/// square, 60,000 bytes and 512 px at most, its preview 16 to 64 px), three a day; it reaches a
/// verified friend in touch a moment later, one away not at all here. A friend's picture member
/// is in the row only while the friend is verified and not blocked.
/// <para>
/// With <c>mediaDemo</c>: Ali's picture is here, Mina's is announced and its bytes come a moment
/// after the demo starts (its blurred preview first), and Rena has one that shows only once she is
/// verified. The demo pictures are drawn pictures (Mock/Demo: a sun, a flower, peaks), made by the
/// Mac app's PicturePrep: no photo of anyone, no metadata.
/// </para>
/// </summary>
public sealed partial class MockRaven
{
    private const int PictureChangesADay = 3;

    private sealed class HeldPicture
    {
        public HeldPicture(long seq, bool ready, byte[] jpeg, byte[] preview)
        {
            Seq = seq;
            Ready = ready;
            Jpeg = jpeg;
            Preview = preview;
        }

        public long Seq { get; }
        public bool Ready { get; set; }
        public byte[] Jpeg { get; }
        public byte[] Preview { get; }
    }

    private readonly Dictionary<string, HeldPicture> _friendPictures = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _pictureReach = new(StringComparer.Ordinal);
    private HeldPicture? _myPicture;
    private long _lastPictureSeq;
    private long _pictureChangedMs;
    private int _picturesSetToday;
    private bool _pictureEverChosen;

    /// <summary>The demo friends' pictures (mediaDemo only).</summary>
    private void SeedPictures(long now)
    {
        const long Day = 24 * Hour;
        _friendPictures[AliAddress] = new HeldPicture(now - 3 * Day, true, DemoImage("demo-picture-ali.jpg"), DemoImage("demo-picture-ali-preview.jpg"));
        _friendPictures[MinaAddress] = new HeldPicture(now - 1 * Day, false, DemoImage("demo-picture-mina.jpg"), DemoImage("demo-picture-mina-preview.jpg"));
        _friendPictures[RenaAddress] = new HeldPicture(now - 6 * Day, true, DemoImage("demo-picture-rena.jpg"), DemoImage("demo-picture-rena-preview.jpg"));
        foreach (Friend f in _friends) SetPictureMembers(f);
    }

    /// <summary>Mina's picture comes a moment after the demo starts.</summary>
    private void SchedulePictureDemo(long t0) => Schedule(t0 + 7000, t => PictureArrives(MinaAddress, t));

    private void PictureArrives(string address, long t)
    {
        if (!_friendPictures.TryGetValue(address, out HeldPicture? held) || held.Ready) return;
        held.Ready = true;
        EmitPicture(address, t);
    }

    /// <summary>Your newest choice reached a friend in touch.</summary>
    private void PictureReached(string address, long t)
    {
        _pictureReach[address] = MyPictureStates.Has;
        EmitPicture(address, t);
        Emit(EventKinds.PictureMine, t, e => e.Mine = Mine());
    }

    /// <summary>The row's two picture members as the engine gives them: only for a friend you verified and did not block.</summary>
    private void SetPictureMembers(Friend friend)
    {
        Contact c = friend.Contact;
        if (!c.Verified || c.Blocked)
        {
            c.Picture = null;
            c.MyPicture = null;
            return;
        }
        c.Picture = _friendPictures.TryGetValue(c.Address, out HeldPicture? held)
            ? new ContactPicture { Seq = held.Seq, State = held.Ready ? PictureStates.Ready : PictureStates.Preview }
            : null;
        c.MyPicture = _pictureEverChosen ? ReachOf(c.Address) : null;
    }

    private string ReachOf(string address) => _pictureReach.TryGetValue(address, out string? reach) ? reach : MyPictureStates.Waiting;

    private JsonNode PicturesDispatch(string op, JsonObject a)
    {
        RequireReady();
        long now = NowMs;
        switch (op)
        {
            case RavenOps.PictureMine:
                return new JsonObject { ["mine"] = ToNode(Mine()) };
            case RavenOps.PictureSet:
                return SetPicture(a, now);
            case RavenOps.PictureClear:
                if (_myPicture is not null)
                {
                    _myPicture = null;
                    _pictureChangedMs = now;
                    PictureGoesOut(now);
                }
                return new JsonObject { ["mine"] = ToNode(Mine()) };
            case RavenOps.PictureRead:
                return ReadPicture(a);
            default:
                throw Bad($"{op} is not in the mock");
        }
    }

    private JsonObject SetPicture(JsonObject a, long now)
    {
        byte[] jpeg = FromBase64(ReqString(a, "jpeg_b64"), "jpeg_b64");
        byte[] preview = FromBase64(ReqString(a, "preview_b64"), "preview_b64");
        if (jpeg.Length > JpegLimits.Picture.MaxBytes || preview.Length > JpegLimits.PicturePreview.MaxBytes)
            throw new MockError(RavenErrorCodes.PictureTooBig, "This picture is too big.", "mock: picture.set");
        if (CheckedJpeg.From(jpeg, JpegLimits.Picture, out _) is null || CheckedJpeg.From(preview, JpegLimits.PicturePreview, out _) is null)
            throw new MockError(RavenErrorCodes.PictureBad, "Raven could not use this picture.", "mock: picture.set");
        if (_picturesSetToday >= PictureChangesADay)
            throw new MockError(RavenErrorCodes.ChangeLimit, "You can set a picture 3 times a day. Try again tomorrow.", "mock: picture.set");
        _picturesSetToday++;
        long seq = Math.Max(now, _lastPictureSeq + 1);
        _lastPictureSeq = seq;
        _pictureChangedMs = now;
        _myPicture = new HeldPicture(seq, true, jpeg, preview);
        _pictureEverChosen = true;
        PictureGoesOut(now);
        return new JsonObject { ["mine"] = ToNode(Mine()) };
    }

    private static byte[] FromBase64(string text, string name)
    {
        try
        {
            return Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            throw Bad($"picture.set: {name} is not base64");
        }
    }

    private JsonObject ReadPicture(JsonObject a)
    {
        if (_lockedV2)
            throw new MockError(RavenErrorCodes.ProfileLocked, Loc.Get("error.profileLocked"), "mock: Raven is locked");
        MockError None() => new(RavenErrorCodes.NoPicture, "There is no picture here.", "mock: picture.read");
        bool preview = OptBool(a, "preview") ?? false;
        string? address = OptString(a, "address");
        if (address is null)
        {
            HeldPicture mine = _myPicture ?? throw None();
            return Obj(("jpeg_b64", Convert.ToBase64String(preview ? mine.Preview : mine.Jpeg)));
        }
        Friend friend = FindFriend(address);
        if (!friend.Contact.Verified || friend.Contact.Blocked)
            throw new MockError(RavenErrorCodes.NotVerified, "Compare security words with this friend to share pictures.", "mock: picture.read");
        if (!_friendPictures.TryGetValue(address, out HeldPicture? held) || !(preview || held.Ready)) throw None();
        return Obj(("jpeg_b64", Convert.ToBase64String(preview ? held.Preview : held.Jpeg)));
    }

    /// <summary>Your verified friends who are not blocked.</summary>
    private IEnumerable<Friend> PictureFriends() => _friends.Where(f => f.Contact.Verified && !f.Contact.Blocked);

    private PictureMine Mine()
    {
        List<Friend> friends = PictureFriends().ToList();
        int CountReach(string reach) => _pictureEverChosen ? friends.Count(f => ReachOf(f.Contact.Address) == reach) : 0;
        return new PictureMine
        {
            Set = _myPicture is not null,
            Seq = _myPicture?.Seq ?? _lastPictureSeq,
            ChangedMs = _pictureChangedMs,
            ChangesLeft = Math.Max(0, PictureChangesADay - _picturesSetToday),
            Friends = friends.Count,
            HaveIt = CountReach(MyPictureStates.Has),
            Waiting = CountReach(MyPictureStates.Waiting),
            NeedNewer = 0,
        };
    }

    /// <summary>Your picture changed: it sets out to each verified friend; one in touch has it a moment later.</summary>
    private void PictureGoesOut(long now)
    {
        foreach (Friend friend in PictureFriends().ToList())
        {
            string address = friend.Contact.Address;
            _pictureReach[address] = MyPictureStates.Waiting;
            EmitPicture(address, now);
            if (friend.Contact.Presence == Presences.InTouch) Schedule(now + 800, t => PictureReached(address, t));
        }
        Emit(EventKinds.PictureMine, now, e => e.Mine = Mine());
    }

    /// <summary>A picture event: both of the friend's members as the row has them now.</summary>
    private void EmitPicture(string address, long t)
    {
        Friend? friend = _friends.FirstOrDefault(f => f.Contact.Address == address);
        if (friend is null) return;
        SetPictureMembers(friend);
        Contact row = friend.Contact;
        Emit(EventKinds.Picture, t, e =>
        {
            e.Address = address;
            e.Picture = row.Picture?.Clone();
            e.MyPicture = row.MyPicture;
        });
    }
}
#endif
