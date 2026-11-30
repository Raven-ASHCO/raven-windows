using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Media;
#if DEBUG
using Raven.Windows.Core.Mock;
#endif

namespace Raven.Windows.Tests;

/// <summary>Profile pictures without WinUI, case for case as the Linux app's pictures.rs tests them.</summary>
[TestClass]
public sealed class PictureRulesTests
{
    private static Contact Friend(bool verified, bool blocked, ContactPicture? picture) => new()
    {
        Address = "friend-lily",
        Name = "Lily",
        Verified = verified,
        Blocked = blocked,
        Presence = Presences.InTouch,
        Picture = picture,
    };

    [TestMethod]
    public void TheStepsAreTheIphones()
    {
        IReadOnlyList<(int Side, int Quality)> s = PictureRules.Steps();
        Assert.AreEqual((384, 70), s[0]);
        Assert.AreEqual((384, 40), s[6]);
        Assert.AreEqual((352, 40), s[7]);
        Assert.AreEqual((256, 40), s[s.Count - 1]);
        Assert.AreEqual(11, s.Count);
    }

#if DEBUG
    /// <summary>The demo pictures are the Linux app's (debug builds only, as the mock).</summary>
    [TestMethod]
    public void APictureRavenSendsPassesAndNothingElse()
    {
        byte[] ali = MockRaven.DemoImage("demo-picture-ali.jpg");
        byte[] aliPreview = MockRaven.DemoImage("demo-picture-ali-preview.jpg");
        CheckedJpeg shape = PictureRules.CheckPicture(ali, out JpegProblem? problem) ?? throw new AssertFailedException("a demo picture is one Raven sends: " + problem);
        Assert.AreEqual((384, 384), (shape.Shape.Width, shape.Shape.Height));
        Assert.IsNotNull(PictureRules.CheckPreview(aliPreview, out _));
        Assert.IsTrue(PictureRules.Sendable(ali, aliPreview));
        // Not square, progressive, too heavy, or not a JPEG at all.
        Assert.IsNull(PictureRules.CheckPicture(JpegFixtures.Glycin, out problem));
        Assert.AreEqual(JpegProblem.NotSquare, problem);
        Assert.IsNull(PictureRules.CheckPicture(JpegFixtures.Progressive, out _));
        Assert.IsNull(PictureRules.CheckPicture(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, out _));
        byte[] heavy = (byte[])ali.Clone();
        Array.Resize(ref heavy, PictureRules.PictureMaxBytes + 1);
        Assert.IsNull(PictureRules.CheckPicture(heavy, out problem));
        Assert.AreEqual(JpegProblem.TooManyBytes, problem);
        // A photo's preview (not square) is no picture's preview.
        Assert.IsNull(PictureRules.CheckPreview(JpegFixtures.IphonePreview, out problem));
        Assert.AreEqual(JpegProblem.NotSquare, problem);
        Assert.IsNull(PictureRules.CheckPreview(ali, out _), "a picture is no preview");
        Assert.IsFalse(PictureRules.Sendable(ali, ali));
    }
#endif

    [TestMethod]
    public void OnlyAVerifiedFriendWhoIsNotBlockedShowsAPicture()
    {
        var ready = new ContactPicture { Seq = 7, State = PictureStates.Ready };
        Assert.AreSame(ready, PictureRules.MemberOf(Friend(true, false, ready)));
        Assert.IsNull(PictureRules.MemberOf(Friend(false, false, ready)));
        Assert.IsNull(PictureRules.MemberOf(Friend(true, true, ready)));
        Assert.IsNull(PictureRules.MemberOf(Friend(true, false, null)));
        Assert.IsNull(PictureRules.MemberOf(Friend(true, false, new ContactPicture { Seq = 7, State = "a_state_from_later" })));
        Assert.AreEqual(9L, PictureRules.MyMember(new PictureMine { Set = true, Seq = 9 })?.Seq);
        Assert.IsNull(PictureRules.MyMember(new PictureMine()));
    }

    [TestMethod]
    public void TheRowsAndEventsReadAsTheEngineWritesThem()
    {
        Contact c = JsonSerializer.Deserialize<Contact>(
            """{"address": "friend-lily", "name": "Lily", "verified": true, "picture": {"seq": 1764000000000, "state": "preview"}, "my_picture": "needs_newer"}""",
            RavenJson.Options)!;
        Assert.AreEqual(PictureStates.Preview, c.Picture!.State);
        Assert.AreEqual(MyPictureStates.NeedsNewer, c.MyPicture);
        RavenEvent e = JsonSerializer.Deserialize<RavenEvent>(
            """{"seq": 4, "kind": "picture", "address": "friend-lily", "picture": null, "my_picture": "has"}""", RavenJson.Options)!;
        Assert.AreEqual(EventKinds.Picture, e.Kind);
        Assert.IsNull(e.Picture);
        Assert.AreEqual(MyPictureStates.Has, e.MyPicture);
        e = JsonSerializer.Deserialize<RavenEvent>(
            """{"seq": 5, "kind": "picture_mine", "mine": {"set": true, "seq": 3, "changed_ms": 1, "changes_left": 2, "friends": 2, "have_it": 1, "waiting": 1, "need_newer": 0}}""",
            RavenJson.Options)!;
        Assert.AreEqual(EventKinds.PictureMine, e.Kind);
        Assert.AreEqual((2, 1), (e.Mine!.ChangesLeft, e.Mine.HaveIt));
    }

    [TestMethod]
    public void TheStoreKeepsEachPictureUnderItsSeq()
    {
        PictureOwner ali = PictureOwner.Friend("a");
        PictureOwner mina = PictureOwner.Friend("m");
        var s = new PictureStore<string>(100);
        s.InsertPreview("ali-small", ali, 1);
        Assert.IsTrue(s.TryPreview(ali, 1, out string? small) && small == "ali-small");
        Assert.IsFalse(s.TryImage(ali, 1, out _));
        s.Insert("ali", ali, 1, 192, 60);
        Assert.IsTrue(s.TryImage(ali, 1, out string? image) && image == "ali");
        Assert.IsTrue(s.TryPreview(ali, 1, out small) && small == "ali-small", "the preview stays under the picture");
        Assert.AreEqual(192, s.Side(ali, 1));
        Assert.IsFalse(s.TryImage(ali, 2, out _), "another seq is another picture");
        // Over the limit: the one looked at longest ago goes.
        s.Insert("mina", mina, 4, 192, 60);
        Assert.IsFalse(s.TryImage(ali, 1, out _));
        Assert.IsTrue(s.TryImage(mina, 4, out image) && image == "mina");
        Assert.AreEqual(60L, s.Bytes);
        // Larger than the whole limit: not kept.
        s.Insert("huge", ali, 1, 192, 101);
        Assert.IsFalse(s.TryImage(ali, 1, out _));
        // A refused picture shows the letter and is not read again.
        s.Refuse(mina, 4);
        Assert.IsTrue(s.IsRefused(mina, 4));
        Assert.IsFalse(s.TryImage(mina, 4, out _));
        Assert.AreEqual(0L, s.Bytes);
        // Only the members named stay.
        s.Insert("mina", mina, 5, 192, 10);
        s.InsertPreview("ali-small", ali, 1);
        s.Keep(new Dictionary<PictureOwner, long> { [mina] = 6 });
        Assert.IsFalse(s.TryImage(mina, 5, out _));
        Assert.IsFalse(s.TryPreview(ali, 1, out _));
        Assert.IsTrue(s.IsEmpty);
        s.Insert("me", PictureOwner.Me, 1, 192, 10);
        s.Clear();
        Assert.IsTrue(s.IsEmpty);
        Assert.AreEqual(0L, s.Bytes);
    }

    /// <summary>The store's limit counts every image the avatars hold: the previews too, until they go.</summary>
    [TestMethod]
    public void TheStoreCountsThePreviewsToo()
    {
        PictureOwner ali = PictureOwner.Friend("a");
        PictureOwner mina = PictureOwner.Friend("m");
        var s = new PictureStore<string>(100);
        s.InsertPreview("ali-small", ali, 1, 4);
        Assert.AreEqual(4L, s.Bytes);
        s.InsertPreview("ali-small", ali, 1, 4);
        Assert.AreEqual(4L, s.Bytes, "the same preview again is counted once");
        // A picture over the limit with the preview: the picture looked at longest ago goes, never a preview.
        s.Insert("mina", mina, 3, 192, 60);
        IReadOnlyList<PictureOwner> gone = s.Insert("ali", ali, 1, 192, 40);
        CollectionAssert.AreEqual(new[] { mina }, gone.ToArray());
        Assert.AreEqual(44L, s.Bytes);
        Assert.IsTrue(s.TryPreview(ali, 1, out _));
        // Another seq: its preview goes with the old picture.
        s.Insert("ali2", ali, 2, 192, 40);
        Assert.IsFalse(s.TryPreview(ali, 1, out _));
        Assert.AreEqual(40L, s.Bytes);
        s.InsertPreview("ali2-small", ali, 2, 4);
        s.Keep(new Dictionary<PictureOwner, long>());
        Assert.AreEqual(0L, s.Bytes, "a member gone takes its preview's bytes too");
        s.InsertPreview("mina-small", mina, 3, 4);
        s.Forget(mina);
        Assert.AreEqual(0L, s.Bytes);
        s.InsertPreview("mina-small", mina, 3, 4);
        s.Clear();
        Assert.AreEqual(0L, s.Bytes);

        var keeper = new MediaKeeper<string>(bubbleLimit: 100, pictureLimit: 100);
        long generation = keeper.Generation;
        Assert.IsTrue(keeper.KeepPicturePreview("ali-small", ali, 1, 4, generation));
        keeper.Lock();
        Assert.IsFalse(keeper.KeepPicturePreview("ali-small", ali, 1, 4, generation), "a lock that came while it was decoded keeps nothing");
        Assert.IsTrue(keeper.Pictures.IsEmpty);
    }

    [TestMethod]
    public void MoveAndZoomNeverUncoversTheWindow()
    {
        (double W, double H) photo = (2048.0, 1536.0);
        const double d = PictureCrop.Diameter;
        (double W, double H) shown = PictureCrop.Shown(photo, d, 1.0);
        Assert.IsTrue(Math.Abs(shown.H - d) < 1e-9, "the short side just fills the window");
        // Up and down there is nothing to move; sideways a little.
        Assert.AreEqual(0.0, PictureCrop.Clamped((0.0, 50.0), shown, d).Y);
        double room = (shown.W - d) / 2.0;
        Assert.IsTrue(Math.Abs(PictureCrop.Clamped((500.0, 0.0), shown, d).X - room) < 1e-9);
        // The middle square at first.
        Assert.AreEqual((256, 0, 1536), PictureCrop.Cut(PictureCrop.Square((0.0, 0.0), shown, photo, d), 2048, 1536));
        // Moved right to the end: the left edge of the photo.
        Assert.AreEqual((0, 0, 1536), PictureCrop.Cut(PictureCrop.Square((room, 0.0), shown, photo, d), 2048, 1536));
        // Closer: at most where the window holds 384 px, 3 times at least.
        Assert.IsTrue(Math.Abs(PictureCrop.Closest(photo) - 4.0) < 1e-9);
        Assert.IsTrue(Math.Abs(PictureCrop.Closest((600.0, 600.0)) - 3.0) < 1e-9);
        var (z, off) = PictureCrop.Look(1.0, (room, 0.0), 10.0, photo, d);
        Assert.IsTrue(Math.Abs(z - 4.0) < 1e-9);
        (double W, double H) s2 = PictureCrop.Shown(photo, d, z);
        Assert.AreEqual(off, PictureCrop.Clamped(off, s2, d));
        (int X, int Y, int Side) cut = PictureCrop.Cut(PictureCrop.Square(off, s2, photo, d), 2048, 1536) ?? throw new AssertFailedException("no square");
        Assert.AreEqual(384, cut.Side);
        Assert.IsTrue(cut.X >= 0 && cut.Y >= 0 && cut.X + cut.Side <= 2048 && cut.Y + cut.Side <= 1536);
        // Wider than 1 is not possible.
        Assert.AreEqual(1.0, PictureCrop.Look(2.0, (0.0, 0.0), 0.2, photo, d).Zoom);
        // An arrow moves 10 points, as far as a drag may.
        Assert.AreEqual((10.0, 0.0), PictureCrop.Moved((0.0, 0.0), (PictureCrop.Step, 0.0), shown, d));
        Assert.AreEqual((0.0, 0.0), PictureCrop.Moved((0.0, 0.0), (0.0, PictureCrop.Step), shown, d));
        Assert.IsNull(PictureCrop.Cut((0.0, 0.0, 0.2), 10, 10));
        Assert.IsNull(PictureCrop.Cut((double.NaN, 0.0, 5.0), 10, 10));
        Assert.AreEqual((0, 10, 10), PictureCrop.Cut((-5.0, 14.0, 50.0), 10, 20));
    }

    /// <summary>Move and zoom's round window opens from shut, a touch past open, and settles (the Linux app's test).</summary>
    [TestMethod]
    public void TheIrisOpensATouchPastAndSettles()
    {
        Assert.AreEqual(0.0, PictureCrop.Iris(0.0), 1e-9);
        Assert.AreEqual(1.0, PictureCrop.Iris(1.0), 1e-9);
        Assert.AreEqual(1.0, PictureCrop.Iris(2.0), 1e-9, "after its time it stays open");
        double peak = Enumerable.Range(1, 99).Select(i => PictureCrop.Iris(i / 100.0)).Max();
        Assert.IsTrue(peak > 1.0 && peak < 1.06, peak.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [TestMethod]
    public void SettingsSaysHowFarThePictureIs()
    {
        var mine = new PictureMine { Set = true, Seq = 1, ChangesLeft = 2, Friends = 3, HaveIt = 1, Waiting = 2 };
        Assert.AreEqual("1 of 3 friends have it.", PictureRules.HaveItLine(mine));
        Assert.AreEqual("Your 3 verified friends will see this picture.", PictureRules.WillBeSeenLine(mine));
        Assert.IsNull(PictureRules.LimitLine(mine));
        mine.Friends = 1;
        mine.HaveIt = 0;
        Assert.AreEqual("0 of 1 friend has it.", PictureRules.HaveItLine(mine));
        Assert.AreEqual("Your 1 verified friend will see this picture.", PictureRules.WillBeSeenLine(mine));
        mine.NeedNewer = 1;
        Assert.IsNull(PictureRules.WillBeSeenLine(mine));
        mine.ChangesLeft = 0;
        Assert.AreEqual("You can set a picture 3 times a day. Try again tomorrow.", PictureRules.LimitLine(mine));
        mine.Set = false;
        Assert.IsNull(PictureRules.HaveItLine(mine));
    }
}
