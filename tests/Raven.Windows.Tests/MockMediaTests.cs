#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Media;
using Raven.Windows.Core.Mock;
using Raven.Windows.Core.Text;

namespace Raven.Windows.Tests;

/// <summary>Photos and profile pictures in the mock, case for case as the Linux app's mock tests them.</summary>
[TestClass]
public sealed class MockMediaTests
{
    private static readonly (string Photo, string Preview, int Width, int Height)[] DemoPhotos =
    {
        ("demo-photo-0.jpg", "demo-photo-0-preview.jpg", 1600, 1200),
        ("demo-photo-1.jpg", "demo-photo-1-preview.jpg", 1200, 1600),
        ("demo-photo-2.jpg", "demo-photo-2-preview.jpg", 1600, 900),
    };

    private static (MockRaven Engine, ManualTimeProvider Clock) Media(bool demoEvents = false, bool photosOff = false, bool lab = false)
    {
        ManualTimeProvider clock = ManualTimeProvider.StartingAt2026();
        return (new MockRaven(clock, startReady: true, demoEvents: demoEvents, labNetwork: lab, mediaDemo: true, photosOff: photosOff), clock);
    }

    private static async Task<Message> Row(IRavenEngine engine, string address, string text)
        => (await engine.MessagesHistoryAsync(address, null, 100)).Single(m => m.Text == text);

    private static async Task<Contact> ContactOf(IRavenEngine engine, string address)
        => (await engine.ContactsListAsync()).Single(c => c.Address == address);

    /// <summary>A photo staged and written as the app does it, then sent.</summary>
    private static async Task<(Message Sent, string Path)> SendAsync(IRavenEngine engine, string address, byte[] jpeg, byte[] preview, string caption)
    {
        string path = await engine.AttachmentsStageAsync();
        Assert.IsTrue(File.Exists(path));
        Assert.AreEqual(0, new FileInfo(path).Length, "a new, empty file");
        await File.WriteAllBytesAsync(path, jpeg);
        Message sent = await engine.AttachmentsSendPhotoAsync(address, path, caption, Convert.ToBase64String(preview), 1200, 1600);
        return (sent, path);
    }

    [TestMethod]
    public void TheDemoPhotosAndPicturesPassTheReceiveCheck()
    {
        foreach ((string photo, string preview, int width, int height) in DemoPhotos)
        {
            CheckedJpeg? taken = CheckedJpeg.From(MockRaven.DemoImage(photo), JpegLimits.Photo, out JpegProblem? problem);
            Assert.IsNotNull(taken, $"{photo}: {problem}");
            Assert.AreEqual((width, height), (taken.Shape.Width, taken.Shape.Height));
            Assert.IsNotNull(CheckedJpeg.From(MockRaven.DemoImage(preview), JpegLimits.PhotoPreview, out problem), $"{preview}: {problem}");
        }
        foreach (string who in new[] { "ali", "mina", "rena" })
        {
            CheckedJpeg? picture = CheckedJpeg.From(MockRaven.DemoImage($"demo-picture-{who}.jpg"), JpegLimits.Picture, out JpegProblem? problem);
            Assert.IsNotNull(picture, $"{who}: {problem}");
            Assert.AreEqual(384, picture.Shape.Width);
            Assert.IsNotNull(CheckedJpeg.From(MockRaven.DemoImage($"demo-picture-{who}-preview.jpg"), JpegLimits.PicturePreview, out problem), $"{who}: {problem}");
        }
    }

    /// <summary>Without mediaDemo the chats, the rows and the demo replay are as before; the ops still answer.</summary>
    [TestMethod]
    public async Task WithoutTheMediaDemo_TheChatsAreAsBefore_AndTheOpsAnswer()
    {
        var engine = new MockRaven(ManualTimeProvider.StartingAt2026(), startReady: true, demoEvents: false);
        foreach (Contact c in await engine.ContactsListAsync())
        {
            Assert.IsNull(c.Picture);
            Assert.IsNull(c.MyPicture);
            Assert.IsTrue((await engine.MessagesHistoryAsync(c.Address, null, 100)).All(m => m.Attachment is null));
        }
        Assert.IsTrue((await engine.AttachmentsCanSendAsync(MockRaven.AliAddress)).Photos);
        Assert.IsFalse((await engine.PictureMineAsync()).Set);
        RavenException none = await Assert.ThrowsExactlyAsync<RavenException>(() => engine.PictureReadAsync(MockRaven.AliAddress));
        Assert.AreEqual(RavenErrorCodes.NoPicture, none.Code);
    }

    [TestMethod]
    public async Task AReadyPhotoReadsWholeInPieces()
    {
        (MockRaven engine, _) = Media();
        Message lake = await Row(engine, MockRaven.AliAddress, "The lake this morning");
        Attachment p = lake.Attachment!;
        Assert.AreEqual(AttachmentKinds.Photo, p.Kind);
        Assert.AreEqual(AttachmentStates.Ready, p.State);
        Assert.AreEqual(32, p.Id.Length);
        Assert.IsNotNull(CheckedJpeg.From(Convert.FromBase64String(p.PreviewB64), JpegLimits.PhotoPreview, out _));
        byte[] bytes = await engine.AttachmentsReadAllAsync(p.Id);
        CollectionAssert.AreEqual(MockRaven.DemoImage("demo-photo-0.jpg"), bytes);
        // A cap on the bytes read.
        await Assert.ThrowsExactlyAsync<RavenException>(() => engine.AttachmentsReadAllAsync(p.Id, 1_000));
        Assert.AreEqual(p.Id, (await engine.AttachmentsGetAsync(p.Id)).Id);
        RavenException unknown = await Assert.ThrowsExactlyAsync<RavenException>(() => engine.AttachmentsGetAsync(new string('0', 32)));
        Assert.AreEqual(RavenErrorCodes.AttachmentGone, unknown.Code);

        // Your photo to Ali, delivered; Mina's file is a sentence, her photo is gone.
        Assert.AreEqual(AttachmentStates.Delivered, (await engine.MessagesHistoryAsync(MockRaven.AliAddress, null, 100))
            .Single(m => m.IsOutgoing && m.Attachment is not null).Attachment!.State);
        Message file = await Row(engine, MockRaven.MinaAddress, "Mina sent a file. Update Raven to open it.");
        Assert.AreEqual(AttachmentKinds.File, file.Attachment!.Kind);
        Assert.AreEqual(AttachmentStates.NeedsUpdate, file.Attachment.State);
        Message gone = await Row(engine, MockRaven.MinaAddress, "From last week");
        Assert.AreEqual(AttachmentStates.Gone, gone.Attachment!.State);
        RavenException noBytes = await Assert.ThrowsExactlyAsync<RavenException>(() => engine.AttachmentsReadAllAsync(gone.Attachment.Id));
        Assert.AreEqual(RavenErrorCodes.BadRequest, noBytes.Code, "a friend's photo that is not ready is not read");

        // The rows were read before the demo: nothing unread.
        Assert.IsTrue((await engine.ContactsListAsync()).All(c => c.Unread == 0));
    }

    [TestMethod]
    public async Task PhotosGoOnlyToVerifiedFriends_AndTheStagedFileGoes()
    {
        (MockRaven engine, ManualTimeProvider clock) = Media();
        AttachmentsCanSend ali = await engine.AttachmentsCanSendAsync(MockRaven.AliAddress);
        Assert.IsTrue(ali.Photos);
        Assert.AreEqual(1_048_576, ali.MaxBytes);
        AttachmentsCanSend rena = await engine.AttachmentsCanSendAsync(MockRaven.RenaAddress);
        Assert.IsFalse(rena.Photos);
        Assert.AreEqual("Verify Rena first to send photos", rena.Why);

        byte[] jpeg = MockRaven.DemoImage("demo-photo-1.jpg");
        byte[] preview = MockRaven.DemoImage("demo-photo-1-preview.jpg");
        long after = (await engine.EventsPollAsync(0)).Seq;
        (Message sent, string path) = await SendAsync(engine, MockRaven.AliAddress, jpeg, preview, "hi");
        Assert.AreEqual("hi", sent.Text);
        Assert.AreEqual(AttachmentStates.Sending, sent.Attachment!.State);
        Assert.AreEqual(jpeg.Length, sent.Attachment.Bytes);
        Assert.IsFalse(File.Exists(path), "the staged file is gone");
        Assert.AreEqual(0, Directory.GetFiles(Path.GetDirectoryName(path)!).Length);
        CollectionAssert.AreEqual(jpeg, await engine.AttachmentsReadAllAsync(sent.Attachment.Id), "yours is read while it goes");

        // It goes in two pieces, then the receipt, then the photo reads delivered.
        clock.Advance(2400);
        List<RavenEvent> events = (await engine.EventsPollAsync(after)).Events;
        List<RavenEvent> moves = events.Where(e => e.Kind == EventKinds.Attachment && e.MessageId == sent.Id).ToList();
        CollectionAssert.AreEqual(
            new[] { AttachmentStates.Sending, AttachmentStates.Sending, AttachmentStates.Delivered },
            moves.Select(e => e.State).ToArray());
        Assert.AreEqual(jpeg.Length, moves[^1].BytesDone);
        RavenEvent receipt = events.Single(e => e.Kind == EventKinds.Receipt && e.Id == sent.Id);
        Assert.IsTrue(receipt.Seq < moves[^1].Seq, "the receipt first");
        Message row = (await engine.MessagesHistoryAsync(MockRaven.AliAddress, null, 100)).Single(m => m.Id == sent.Id);
        Assert.AreEqual(MessageStates.Delivered, row.State);
        Assert.AreEqual(AttachmentStates.Delivered, row.Attachment!.State);

        // Refused: Rena is not verified; the staged file goes all the same.
        string again = await engine.AttachmentsStageAsync();
        await File.WriteAllBytesAsync(again, jpeg);
        RavenException refused = await Assert.ThrowsExactlyAsync<RavenException>(
            () => engine.AttachmentsSendPhotoAsync(MockRaven.RenaAddress, again, "", Convert.ToBase64String(preview), 1200, 1600));
        Assert.AreEqual(RavenErrorCodes.BadRequest, refused.Code);
        Assert.AreEqual("Verify Rena first to send photos", refused.Message);
        Assert.IsFalse(File.Exists(again));
        // A file that is not one the engine staged is not read.
        string elsewhere = Path.Combine(Path.GetTempPath(), "not-staged-" + Guid.NewGuid().ToString("N"));
        RavenException outside = await Assert.ThrowsExactlyAsync<RavenException>(
            () => engine.AttachmentsSendPhotoAsync(MockRaven.AliAddress, elsewhere, "", Convert.ToBase64String(preview), 1200, 1600));
        Assert.AreEqual(RavenErrorCodes.BadRequest, outside.Code);
        // Too big.
        string big = await engine.AttachmentsStageAsync();
        await File.WriteAllBytesAsync(big, new byte[1_048_577]);
        RavenException tooBig = await Assert.ThrowsExactlyAsync<RavenException>(
            () => engine.AttachmentsSendPhotoAsync(MockRaven.AliAddress, big, "", Convert.ToBase64String(preview), 1200, 1600));
        Assert.AreEqual(RavenErrorCodes.AttachmentTooBig, tooBig.Code);
    }

    /// <summary>Review W1, L6: a staged path the mock cannot read or delete is an engine error, never a bare exception.</summary>
    [TestMethod]
    public async Task AStagedPathThatCannotBeRead_IsAnEngineError()
    {
        (MockRaven engine, _) = Media();
        byte[] preview = MockRaven.DemoImage("demo-photo-1-preview.jpg");
        string path = await engine.AttachmentsStageAsync();
        File.Delete(path);
        Directory.CreateDirectory(path); // a folder where the file was: reading and deleting it fail
        try
        {
            RavenException refused = await Assert.ThrowsExactlyAsync<RavenException>(
                () => engine.AttachmentsSendPhotoAsync(MockRaven.AliAddress, path, "", Convert.ToBase64String(preview), 1200, 1600));
            Assert.AreEqual(RavenErrorCodes.AttachmentTooBig, refused.Code, "nothing was read");
        }
        finally
        {
            Directory.Delete(path);
        }
    }

    /// <summary>The demo's photo from Ali: offered, three pieces, ready; a right to left caption.</summary>
    [TestMethod]
    public async Task AFriendsPhoto_IsOffered_ComesInPieces_AndTurnsReady()
    {
        (MockRaven engine, ManualTimeProvider clock) = Media(demoEvents: true);
        long after = (await engine.EventsPollAsync(0)).Seq;
        clock.Advance(4100);
        List<RavenEvent> seen = (await engine.EventsPollAsync(after)).Events;
        RavenEvent incoming = seen.Single(e => e.Kind == EventKinds.Incoming && e.Message?.Attachment is not null);
        Message photo = incoming.Message!;
        Assert.AreEqual(MockRaven.AliAddress, photo.Address);
        Assert.AreEqual("غروب الشمس", photo.Text);
        Assert.AreEqual(AttachmentStates.Offered, photo.Attachment!.State);
        Assert.AreEqual(0, photo.Attachment.BytesDone);
        RavenException notYet = await Assert.ThrowsExactlyAsync<RavenException>(() => engine.AttachmentsReadAllAsync(photo.Attachment.Id));
        Assert.AreEqual(RavenErrorCodes.BadRequest, notYet.Code);
        Assert.AreEqual(2, (await ContactOf(engine, MockRaven.AliAddress)).Unread, "Ali's words at 1.2 s and his photo");

        after = seen.Max(e => e.Seq);
        clock.Advance(3300); // 7.4 s: 25, 60 and 100 percent at 5.5, 6.4 and 7.3 s
        List<RavenEvent> moves = (await engine.EventsPollAsync(after)).Events
            .Where(e => e.Kind == EventKinds.Attachment && e.MessageId == photo.Id).ToList();
        CollectionAssert.AreEqual(
            new[] { AttachmentStates.Downloading, AttachmentStates.Downloading, AttachmentStates.Ready },
            moves.Select(e => e.State).ToArray());
        Assert.AreEqual(photo.Attachment.Bytes / 4, moves[0].BytesDone);
        Assert.AreEqual(photo.Attachment.Bytes, moves[^1].BytesDone);
        Assert.IsTrue(moves.All(e => e.Id == photo.Attachment.Id && e.Address == MockRaven.AliAddress));
        CollectionAssert.AreEqual(MockRaven.DemoImage("demo-photo-2.jpg"), await engine.AttachmentsReadAllAsync(photo.Attachment.Id));
    }

    [TestMethod]
    public async Task WithThePhotoGateShut_NoAttachButton_AndPhotosStayAsTheyCame()
    {
        (MockRaven engine, _) = Media(photosOff: true);
        AttachmentsCanSend ali = await engine.AttachmentsCanSendAsync(MockRaven.AliAddress);
        Assert.IsFalse(ali.Photos);
        Assert.AreEqual(Loc.Get("error.notAvailableYet"), ali.Why);
        RavenException off = await Assert.ThrowsExactlyAsync<RavenException>(() => engine.AttachmentsStageAsync());
        Assert.AreEqual(RavenErrorCodes.NotAvailableYet, off.Code);
        Message kept = await Row(engine, MockRaven.AliAddress, "Ali sent a photo. Update Raven to see it.");
        Assert.AreEqual(AttachmentStates.NeedsUpdate, kept.Attachment!.State);
        Assert.IsFalse(kept.IsOutgoing);
        // Yours is the word alone, as the engine gives it: never "Ali sent a photo".
        Message yours = (await engine.MessagesHistoryAsync(MockRaven.AliAddress, null, 100))
            .Single(m => m.IsOutgoing && m.Attachment is not null);
        Assert.AreEqual("Photo", yours.Text);
        Assert.AreEqual(AttachmentStates.NeedsUpdate, yours.Attachment!.State);
        Assert.AreEqual(RowContent.Plain("Photo"), RowContent.Of(yours));
    }

    /// <summary>A lock: neither a photo nor a picture is read.</summary>
    [TestMethod]
    public async Task WhileLocked_NoPhotoOrPictureIsRead()
    {
        (MockRaven engine, _) = Media(lab: true);
        Message lake = await Row(engine, MockRaven.AliAddress, "The lake this morning");
        await engine.LockNowAsync();
        RavenException photo = await Assert.ThrowsExactlyAsync<RavenException>(() => engine.AttachmentsReadAllAsync(lake.Attachment!.Id));
        Assert.AreEqual(RavenErrorCodes.ProfileLocked, photo.Code);
        RavenException picture = await Assert.ThrowsExactlyAsync<RavenException>(() => engine.PictureReadAsync(MockRaven.AliAddress));
        Assert.AreEqual(RavenErrorCodes.ProfileLocked, picture.Code);
        // The poll says so, with no events.
        EventsPage page = await engine.EventsPollAsync(0);
        Assert.IsTrue(page.Locked);
        Assert.AreEqual(0, page.Events.Count);
    }

    [TestMethod]
    public async Task FriendsPicturesGoByTheRows()
    {
        (MockRaven engine, ManualTimeProvider clock) = Media(demoEvents: true);
        Contact ali = await ContactOf(engine, MockRaven.AliAddress);
        Assert.AreEqual(PictureStates.Ready, ali.Picture?.State);
        Assert.AreEqual(PictureStates.Preview, (await ContactOf(engine, MockRaven.MinaAddress)).Picture?.State);
        Assert.IsNull((await ContactOf(engine, MockRaven.RenaAddress)).Picture, "Rena is not verified");
        Assert.IsNull(ali.MyPicture, "no picture was ever chosen");
        Assert.IsNotNull(CheckedJpeg.From(await engine.PictureReadAsync(MockRaven.AliAddress), JpegLimits.Picture, out _));
        Assert.IsNotNull(CheckedJpeg.From(await engine.PictureReadAsync(MockRaven.MinaAddress, preview: true), JpegLimits.PicturePreview, out _));
        RavenException notHere = await Assert.ThrowsExactlyAsync<RavenException>(() => engine.PictureReadAsync(MockRaven.MinaAddress));
        Assert.AreEqual(RavenErrorCodes.NoPicture, notHere.Code);
        RavenException notVerified = await Assert.ThrowsExactlyAsync<RavenException>(() => engine.PictureReadAsync(MockRaven.RenaAddress, preview: true));
        Assert.AreEqual(RavenErrorCodes.NotVerified, notVerified.Code);

        // Mina's comes once the demo runs.
        long after = (await engine.EventsPollAsync(0)).Seq;
        clock.Advance(7500);
        RavenEvent arrived = (await engine.EventsPollAsync(after)).Events.Single(e => e.Kind == EventKinds.Picture && e.Address == MockRaven.MinaAddress);
        Assert.AreEqual(PictureStates.Ready, arrived.Picture?.State);
        Assert.IsNotNull(CheckedJpeg.From(await engine.PictureReadAsync(MockRaven.MinaAddress), JpegLimits.Picture, out _));
    }

    [TestMethod]
    public async Task YourPicture_ThreeTimesADay_RemovingAlways()
    {
        (MockRaven engine, ManualTimeProvider clock) = Media();
        PictureMine mine = await engine.PictureMineAsync();
        Assert.IsFalse(mine.Set);
        Assert.AreEqual((3, 2, 0), (mine.ChangesLeft, mine.Friends, mine.HaveIt));
        RavenException none = await Assert.ThrowsExactlyAsync<RavenException>(() => engine.PictureReadAsync(null));
        Assert.AreEqual(RavenErrorCodes.NoPicture, none.Code);

        byte[] jpeg = MockRaven.DemoImage("demo-picture-rena.jpg");
        byte[] preview = MockRaven.DemoImage("demo-picture-rena-preview.jpg");
        // Not a picture (a photo, not square): refused, and no change of the day is used.
        RavenException bad = await Assert.ThrowsExactlyAsync<RavenException>(() => engine.PictureSetAsync(JpegFixtures.Glycin, preview));
        Assert.AreEqual(RavenErrorCodes.PictureBad, bad.Code);
        byte[] heavy = new byte[60_001];
        jpeg.CopyTo(heavy, 0);
        RavenException tooBig = await Assert.ThrowsExactlyAsync<RavenException>(() => engine.PictureSetAsync(heavy, preview));
        Assert.AreEqual(RavenErrorCodes.PictureTooBig, tooBig.Code);

        long after = (await engine.EventsPollAsync(0)).Seq;
        mine = await engine.PictureSetAsync(jpeg, preview);
        Assert.IsTrue(mine.Set);
        Assert.AreEqual((2, 2, 0), (mine.ChangesLeft, mine.Waiting, mine.HaveIt));
        CollectionAssert.AreEqual(jpeg, await engine.PictureReadAsync(null));
        CollectionAssert.AreEqual(preview, await engine.PictureReadAsync(null, preview: true));

        // Ali is in touch: he has it a moment later; Mina is away.
        clock.Advance(1000);
        List<RavenEvent> events = (await engine.EventsPollAsync(after)).Events;
        Assert.IsTrue(events.Any(e => e.Kind == EventKinds.PictureMine && e.Mine is { HaveIt: 1, Waiting: 1 }));
        Assert.AreEqual(MyPictureStates.Has, (await ContactOf(engine, MockRaven.AliAddress)).MyPicture);
        Assert.AreEqual(MyPictureStates.Waiting, (await ContactOf(engine, MockRaven.MinaAddress)).MyPicture);
        Assert.IsNull((await ContactOf(engine, MockRaven.RenaAddress)).MyPicture, "Rena is not verified");

        await engine.PictureSetAsync(jpeg, preview);
        PictureMine third = await engine.PictureSetAsync(jpeg, preview);
        Assert.AreEqual(0, third.ChangesLeft);
        RavenException limit = await Assert.ThrowsExactlyAsync<RavenException>(() => engine.PictureSetAsync(jpeg, preview));
        Assert.AreEqual(RavenErrorCodes.ChangeLimit, limit.Code);
        PictureMine cleared = await engine.PictureClearAsync();
        Assert.IsFalse(cleared.Set);
        none = await Assert.ThrowsExactlyAsync<RavenException>(() => engine.PictureReadAsync(null));
        Assert.AreEqual(RavenErrorCodes.NoPicture, none.Code);
    }
}
#endif
