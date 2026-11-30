using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Media;
using Raven.Windows.Core.ViewModels;
#if DEBUG
using Raven.Windows.Core.Mock;
#endif

namespace Raven.Windows.Tests;

/// <summary>
/// The photo bubble and Your picture without WinUI, the one place a lock drops every image
/// (MediaKeeper), and how a photo to send is made and sent (PhotoSender), with engine doubles.
/// </summary>
[TestClass]
public sealed class MediaViewModelTests
{
    private const string Caption = "at the lake";

    private static Message FriendsPhoto(string state, long bytesDone = 1_000)
    {
        Attachment a = PhotoRulesTests.Photo(state);
        a.Width = 1200;
        a.Height = 1600;
        a.BytesDone = bytesDone;
        a.PreviewB64 = Convert.ToBase64String(JpegFixtures.IphonePreview);
        return PhotoRulesTests.Row(Directions.In, MessageStates.Delivered, a, Caption);
    }

    private static string Piece(byte[] bytes) => $$"""{"bytes_b64": "{{Convert.ToBase64String(bytes)}}", "eof": true}""";

    private static string Mine(bool set, int changesLeft, int friends = 3, int haveIt = 1, int needNewer = 0)
        => $$$"""{"mine": {"set": {{{(set ? "true" : "false")}}}, "seq": 3, "changed_ms": 1, "changes_left": {{{changesLeft}}}, "friends": {{{friends}}}, "have_it": {{{haveIt}}}, "waiting": 0, "need_newer": {{{needNewer}}}}}""";

    /// <summary>An answer as the envelope makes it from a success response.</summary>
    private static JsonObject Answer(string resultJson) => RavenEnvelope.ParseResponse(RavenEnvelope.Success(JsonNode.Parse(resultJson)));

    // ---------------------------------------------------------------- the photo bubble

    [TestMethod]
    public async Task AFriendsReadyPhoto_ShowsItsPreview_ThenReadsChecked()
    {
        var vm = new PhotoBubbleViewModel(FriendsPhoto(AttachmentStates.Ready), "Ali");
        Assert.IsTrue(vm.ShowsPhoto);
        Assert.IsFalse(vm.Mine);
        Assert.AreEqual(Caption, vm.Caption);
        Assert.IsFalse(vm.CaptionRightToLeft);
        Assert.AreEqual((255, 340), vm.Size);
        Assert.IsTrue(vm.CanRead);
        Assert.IsFalse(vm.IsMoving);
        Assert.AreEqual("Photo from Ali, at the lake", vm.Spoken);
        Assert.AreEqual("Photo · at the lake", vm.Quoted);
        Assert.AreEqual((24, 32), (vm.Preview!.Shape.Width, vm.Preview.Shape.Height));

        var engine = new RecordingEngine(new StubEngine().Answer(RavenOps.AttachmentsRead, Piece(JpegFixtures.IphonePhoto)));
        CheckedJpeg? photo = await vm.ReadAsync(engine);
        Assert.IsNotNull(photo);
        Assert.AreEqual((1200, 1600), (photo.Shape.Width, photo.Shape.Height));
        Assert.IsTrue(vm.ShowsPhoto);
        Assert.AreEqual(RavenOps.AttachmentsRead, engine.Ops.Single());
        Assert.AreEqual(PhotoRulesTests.PhotoId, (string?)engine.ArgsOf(RavenOps.AttachmentsRead)[0]["id"]);
    }

    [TestMethod]
    public async Task APhotoStillComing_IsNotRead_AndFollowsItsEvents()
    {
        var vm = new PhotoBubbleViewModel(FriendsPhoto(AttachmentStates.Downloading, 250), "Ali");
        int changed = 0;
        vm.Changed += () => changed++;
        Assert.IsTrue(vm.IsMoving);
        Assert.AreEqual(0.25, vm.Progress);
        Assert.AreEqual("Photo from Ali, at the lake, On its way, 25 percent", vm.Spoken);
        Assert.IsFalse(vm.CanRead);
        var engine = new RecordingEngine(new StubEngine());
        Assert.IsNull(await vm.ReadAsync(engine));
        Assert.AreEqual(0, engine.Calls.Count, "nothing is asked before the photo is ready");

        Assert.IsFalse(vm.Apply(new RavenEvent { Kind = EventKinds.Attachment, MessageId = "2", Id = PhotoRulesTests.PhotoId, State = AttachmentStates.Ready }));
        Assert.AreEqual(0, changed);
        Assert.IsTrue(vm.Apply(new RavenEvent { Kind = EventKinds.Attachment, MessageId = "1", Id = PhotoRulesTests.PhotoId, State = AttachmentStates.Ready, Bytes = 1_000, BytesDone = 1_000 }));
        Assert.AreEqual(1, changed);
        Assert.IsTrue(vm.CanRead);
        Assert.IsFalse(vm.IsMoving);
        Assert.AreEqual(1.0, vm.Progress);
    }

    [TestMethod]
    public async Task APhotoGoneOnRead_ShowsWords_AndSaysItWasAPhoto()
    {
        var vm = new PhotoBubbleViewModel(FriendsPhoto(AttachmentStates.Ready), "Ali");
        int changed = 0;
        vm.Changed += () => changed++;
        var engine = new StubEngine().Fail(RavenOps.AttachmentsRead, RavenErrorCodes.AttachmentGone, "This photo is no longer on this computer.");
        Assert.IsNull(await vm.ReadAsync(engine));
        Assert.IsFalse(vm.ShowsPhoto);
        Assert.AreEqual("No longer available", vm.Content.Words);
        Assert.AreEqual("Photo, No longer available, at the lake", vm.Spoken);
        Assert.IsNull(vm.Preview, "no preview stands for a photo that is gone");
        Assert.IsFalse(vm.CanRead);
        Assert.AreEqual(1, changed);
    }

    [TestMethod]
    public async Task BytesTheEngineCallsBad_OrThatFailTheCheck_AreShownAsWords()
    {
        var bad = new PhotoBubbleViewModel(FriendsPhoto(AttachmentStates.Ready), "Ali");
        Assert.IsNull(await bad.ReadAsync(new StubEngine().Fail(RavenOps.AttachmentsRead, RavenErrorCodes.AttachmentBad, "bad")));
        Assert.AreEqual("This photo could not be shown", bad.Content.Words);

        var progressive = new PhotoBubbleViewModel(FriendsPhoto(AttachmentStates.Ready), "Ali");
        Assert.IsNull(await progressive.ReadAsync(new StubEngine().Answer(RavenOps.AttachmentsRead, Piece(JpegFixtures.Progressive))));
        Assert.IsFalse(progressive.ShowsPhoto);
        Assert.AreEqual("This photo could not be shown · at the lake", progressive.Quoted);

        // The decoder said other sides than the check read: the view refuses it the same way.
        var decoded = new PhotoBubbleViewModel(FriendsPhoto(AttachmentStates.Ready), "Ali");
        decoded.Refuse();
        Assert.AreEqual(RowContentKind.NoPhoto, decoded.Content.Kind);
    }

    [TestMethod]
    public async Task ALockOnRead_IsThrownOn_AndOtherFailuresAskAgainLater()
    {
        var vm = new PhotoBubbleViewModel(FriendsPhoto(AttachmentStates.Ready), "Ali");
        RavenException locked = await Assert.ThrowsExactlyAsync<RavenException>(
            () => vm.ReadAsync(new StubEngine().Fail(RavenOps.AttachmentsRead, RavenErrorCodes.ProfileLocked, "locked")));
        Assert.AreEqual(RavenErrorCodes.ProfileLocked, locked.Code);
        Assert.IsTrue(MediaKeeper<object>.IsLockSignal(locked));

        Assert.IsNull(await vm.ReadAsync(new StubEngine().Fail(RavenOps.AttachmentsRead, RavenErrorCodes.Internal, "busy")));
        Assert.IsTrue(vm.ShowsPhoto, "the bubble keeps its preview");
        Assert.IsTrue(vm.CanRead);
    }

    [TestMethod]
    public void ARightToLeftCaption_FollowsItsOwnDirection()
    {
        Message row = FriendsPhoto(AttachmentStates.Ready);
        row.Text = "غروب الشمس";
        Assert.IsTrue(new PhotoBubbleViewModel(row, "Ali").CaptionRightToLeft);
        Message mine = PhotoRulesTests.Row(Directions.Out, MessageStates.Sent, PhotoRulesTests.Photo(AttachmentStates.Failed));
        var yours = new PhotoBubbleViewModel(mine, "");
        Assert.IsTrue(yours.ShowsPhoto, "one of yours that was not sent still shows");
        Assert.IsTrue(yours.CanRead);
        Assert.AreEqual(MessageStates.Failed, yours.ShownState);
        Assert.AreEqual("Your photo", yours.Spoken);
    }

    // ---------------------------------------------------------------- Your picture

    [TestMethod]
    public async Task WithoutPicturesInTheEngine_TheCardIsHidden()
    {
        var off = new YourPictureViewModel(new StubEngine().Fail(RavenOps.PictureMine, RavenErrorCodes.NotAvailableYet, "Not in this release yet."));
        await off.LoadAsync();
        Assert.IsFalse(off.CardVisible);
        Assert.IsFalse(off.AskAgain);

        var busy = new YourPictureViewModel(new StubEngine().Fail(RavenOps.PictureMine, RavenErrorCodes.Internal, "busy"));
        await busy.LoadAsync();
        Assert.IsFalse(busy.CardVisible);
        Assert.IsTrue(busy.AskAgain, "asked again at the next reload of the rows");

        var locked = new YourPictureViewModel(new StubEngine().Fail(RavenOps.PictureMine, RavenErrorCodes.ProfileLocked, "locked"));
        await Assert.ThrowsExactlyAsync<RavenException>(() => locked.LoadAsync());
    }

    [TestMethod]
    public async Task TheCardSaysHowFarThePicture_AndRemovingAsksFirst()
    {
        var engine = new StubEngine()
            .Answer(RavenOps.PictureMine, Mine(set: true, changesLeft: 2))
            .Answer(RavenOps.PictureClear, Mine(set: false, changesLeft: 2, haveIt: 0));
        var vm = new YourPictureViewModel(engine);
        int changed = 0;
        vm.Changed += () => changed++;
        await vm.LoadAsync();
        Assert.IsTrue(vm.CardVisible && vm.HasPicture);
        Assert.AreEqual("Your picture", vm.Title);
        Assert.AreEqual("Your picture", vm.AvatarName);
        Assert.AreEqual("1 of 3 friends have it.", vm.HaveItLine);
        Assert.AreEqual("Your 3 verified friends will see this picture.", vm.WillBeSeenLine);
        Assert.IsNull(vm.LimitLine);
        Assert.AreEqual("", vm.ChooseDescription);
        Assert.IsTrue(vm.ChooseEnabled && vm.RemoveVisible && vm.RemoveEnabled);
        Assert.AreEqual(3L, vm.MyMember?.Seq);

        vm.AskRemove();
        Assert.IsTrue(vm.QuestionVisible);
        Assert.IsFalse(vm.ChooseEnabled || vm.RemoveEnabled);
        Assert.AreEqual("Remove your picture?", vm.RemoveTitle);
        Assert.AreEqual("Cancel", vm.KeepText);
        vm.KeepPicture();
        Assert.IsFalse(vm.QuestionVisible);
        Assert.IsTrue(vm.HasPicture);

        vm.AskRemove();
        await vm.RemoveAsync();
        Assert.IsFalse(vm.HasPicture || vm.RemoveVisible || vm.QuestionVisible || vm.Busy);
        Assert.AreEqual("", vm.AvatarName);
        Assert.IsNull(vm.HaveItLine);
        Assert.IsNull(vm.MyMember);
        Assert.IsTrue(changed >= 5);
    }

    [TestMethod]
    public async Task APictureThatFailsTheCheck_IsNeverSent()
    {
        var engine = new RecordingEngine(new StubEngine().Answer(RavenOps.PictureMine, Mine(set: false, changesLeft: 3)));
        var vm = new YourPictureViewModel(engine);
        await vm.LoadAsync();
        Assert.IsFalse(await vm.UseAsync(JpegFixtures.Glycin, JpegFixtures.IphonePreview));
        Assert.AreEqual("Raven could not use this picture.", vm.Problem);
        Assert.IsFalse(engine.Ops.Contains(RavenOps.PictureSet));
        // A photo the window could not make ready says the same, and Move and zoom does not open.
        long epoch = vm.BeginPreparing();
        Assert.IsTrue(vm.Busy && !vm.ChooseEnabled);
        Assert.IsFalse(vm.Prepared(epoch, made: false));
        Assert.AreEqual("Raven could not use this picture.", vm.Problem);
        Assert.IsTrue(vm.BeginChoosing());
        Assert.IsNull(vm.Problem, "choosing again clears it");
        Assert.IsTrue(vm.Prepared(vm.BeginPreparing(), made: true));
    }

    [TestMethod]
    public async Task ALockDropsWhatTheCardKnew_AndAnAnswerFromBeforeIt()
    {
        var gate = new TaskCompletionSource<JsonObject>(TaskCreationOptions.None);
        var engine = new RecordingEngine(new StubEngine()) { Intercept = (op, _) => op == RavenOps.PictureMine ? gate.Task : null };
        var vm = new YourPictureViewModel(engine);
        Task load = vm.LoadAsync();
        vm.Lock();
        gate.SetResult(Answer(Mine(set: true, changesLeft: 2)));
        await load;
        Assert.IsNull(vm.Mine, "an answer from before the lock is dropped");
        Assert.IsFalse(vm.CardVisible || vm.Busy || vm.QuestionVisible);
        Assert.IsNull(vm.Problem);
    }

#if DEBUG
    private static byte[] Ali => MockRaven.DemoImage("demo-picture-ali.jpg");

    private static byte[] AliPreview => MockRaven.DemoImage("demo-picture-ali-preview.jpg");

    [TestMethod]
    public async Task AtTheDaysLimit_TheCardSaysTheLimit_AndOtherRefusalsInTheEnginesWords()
    {
        const string limit = "You can set a picture 3 times a day. Try again tomorrow.";
        var engine = new RecordingEngine(new StubEngine().Answer(RavenOps.PictureMine, Mine(set: true, changesLeft: 1)));
        int asked = 0;
        engine.Intercept = (op, _) =>
        {
            if (op == RavenOps.PictureSet) return RecordingEngine.Failure(RavenErrorCodes.ChangeLimit, limit);
            if (op == RavenOps.PictureMine && asked++ > 0) return Task.FromResult(Answer(Mine(set: true, changesLeft: 0)));
            return null;
        };
        var vm = new YourPictureViewModel(engine);
        await vm.LoadAsync();
        Assert.IsTrue(vm.ChooseEnabled);
        Assert.IsFalse(await vm.UseAsync(Ali, AliPreview));
        Assert.AreEqual(2, engine.Ops.Count(op => op == RavenOps.PictureMine), "the counts are read again");
        Assert.IsNull(vm.Problem, "the limit line says it");
        Assert.AreEqual(limit, vm.LimitLine);
        Assert.AreEqual(limit, vm.ChooseDescription);
        Assert.IsFalse(vm.ChooseEnabled);
        Assert.IsTrue(vm.RemoveEnabled, "removing is always possible");
        Assert.IsFalse(vm.Busy);

        var tooBig = new YourPictureViewModel(new StubEngine()
            .Answer(RavenOps.PictureMine, Mine(set: false, changesLeft: 3))
            .Fail(RavenOps.PictureSet, RavenErrorCodes.PictureTooBig, "This picture is too big."));
        await tooBig.LoadAsync();
        Assert.IsFalse(await tooBig.UseAsync(Ali, AliPreview));
        Assert.AreEqual("This picture is too big.", tooBig.Problem);
        Assert.IsFalse(tooBig.Busy);
        Assert.IsTrue(tooBig.ChooseEnabled);
    }

    [TestMethod]
    public async Task UseThisPicture_SetsIt()
    {
        var engine = new RecordingEngine(new StubEngine()
            .Answer(RavenOps.PictureMine, Mine(set: false, changesLeft: 3))
            .Answer(RavenOps.PictureSet, Mine(set: true, changesLeft: 2, haveIt: 0)));
        var vm = new YourPictureViewModel(engine);
        await vm.LoadAsync();
        Assert.IsTrue(await vm.UseAsync(Ali, AliPreview));
        Assert.IsTrue(vm.HasPicture && !vm.Busy);
        Assert.AreEqual("0 of 3 friends have it.", vm.HaveItLine);
        JsonObject args = engine.ArgsOf(RavenOps.PictureSet).Single();
        Assert.IsTrue(args.ContainsKey("jpeg_b64") && args.ContainsKey("preview_b64"));
    }
#endif

    // ---------------------------------------------------------------- the keeper of decoded images

    [TestMethod]
    public void ALockFromAnySource_DropsEveryImage_AndClosesEveryPhotoWindow()
    {
        var keeper = new MediaKeeper<string>(bubbleLimit: 100, pictureLimit: 100);
        int dropped = 0;
        keeper.Dropped += () => dropped++;
        long before = keeper.Generation;
        Assert.IsTrue(keeper.KeepBubble("p1", "photo", 40, before));
        Assert.IsTrue(keeper.KeepPicture("ali", PictureOwner.Friend("a"), 7, 192, 40, before));
        keeper.Pictures.InsertPreview("ali-small", PictureOwner.Friend("a"), 7);
        Assert.IsTrue(keeper.MaySave(before));

        keeper.Lock();
        Assert.AreEqual(1, dropped);
        Assert.IsTrue(keeper.IsLocked);
        Assert.AreEqual(0, keeper.Bubbles.Count);
        Assert.IsTrue(keeper.Pictures.IsEmpty, "the previews go too");
        Assert.IsFalse(keeper.MaySave(before), "Save writes nothing while locked");
        long whileLocked = keeper.Generation;
        Assert.IsFalse(keeper.KeepBubble("p1", "photo", 40, whileLocked), "nothing is kept while locked");

        keeper.Unlock();
        Assert.IsFalse(keeper.MaySave(whileLocked), "work that began while locked keeps nothing after the unlock either");
        Assert.IsFalse(keeper.KeepBubble("p1", "photo", 40, whileLocked));
        Assert.IsFalse(keeper.MaySave(before), "a save that began before the lock writes nothing");
        Assert.IsFalse(keeper.KeepBubble("p1", "photo", 40, before), "a decode that began before the lock keeps nothing");
        long now = keeper.Generation;
        Assert.IsTrue(keeper.MaySave(now));
        Assert.IsTrue(keeper.KeepBubble("p1", "photo", 40, now));
    }

    [TestMethod]
    public void EveryLockSignalIsKnown_AndTheMemoryLimitIsReal()
    {
        Assert.IsTrue(MediaKeeper<object>.IsLockSignal(new EventsPage { Locked = true }));
        Assert.IsFalse(MediaKeeper<object>.IsLockSignal(new EventsPage()));
        Assert.IsTrue(MediaKeeper<object>.IsLockSignal(new RavenException(RavenErrorCodes.ProfileLocked, "locked")));
        Assert.IsFalse(MediaKeeper<object>.IsLockSignal(new RavenException(RavenErrorCodes.Internal, "busy")));
        Assert.IsFalse(MediaKeeper<object>.IsLockSignal(new InvalidOperationException()));
        Assert.IsTrue(MediaKeeper<object>.IsLockSignal(new LockState { Locked = true }));
        Assert.IsTrue(MediaKeeper<object>.IsLockSignal(new ProfileState { State = ProfileStates.Locked }));
        Assert.IsFalse(MediaKeeper<object>.IsLockSignal(new ProfileState { State = ProfileStates.Ready }));

        var keeper = new MediaKeeper<int>(bubbleLimit: 100);
        for (int i = 0; i < 10; i++) keeper.KeepBubble("p" + i, i, 40, keeper.Generation);
        Assert.IsTrue(keeper.Bubbles.Used <= 100);
        Assert.AreEqual(2, keeper.Bubbles.Count);
        Assert.AreEqual(PhotoRules.BubbleMemory, 64L * 1_048_576);
        Assert.AreEqual(PictureRules.Memory, 16L * 1_048_576);
    }

    /// <summary>
    /// The memory names what it let go of, so the bubbles and avatars that showed it let go too
    /// (the Linux review's M1): the limit counts every image on screen. One larger than the whole
    /// limit is not kept, and the window shows it nowhere.
    /// </summary>
    [TestMethod]
    public void TheKeeperNamesWhatItLetGo_AndKeepsNothingLargerThanItsLimit()
    {
        var keeper = new MediaKeeper<string>(bubbleLimit: 100, pictureLimit: 100);
        long now = keeper.Generation;
        Assert.IsTrue(keeper.KeepBubble("a", "A", 40, now, out IReadOnlyList<string> gone));
        Assert.AreEqual(0, gone.Count);
        Assert.IsTrue(keeper.KeepBubble("b", "B", 40, now, out gone));
        Assert.AreEqual(0, gone.Count);
        Assert.IsTrue(keeper.KeepBubble("c", "C", 40, now, out gone));
        CollectionAssert.AreEqual(new[] { "a" }, gone.ToArray());
        Assert.IsFalse(keeper.KeepBubble("huge", "H", 101, now, out gone), "larger than the whole limit");
        Assert.AreEqual(0, gone.Count);
        Assert.IsFalse(keeper.Bubbles.Contains("huge"));

        PictureOwner ali = PictureOwner.Friend("a");
        PictureOwner mina = PictureOwner.Friend("m");
        Assert.IsTrue(keeper.KeepPicture("ali", ali, 1, 192, 60, now, out IReadOnlyList<PictureOwner> owners));
        Assert.AreEqual(0, owners.Count);
        Assert.IsTrue(keeper.KeepPicture("mina", mina, 2, 192, 60, now, out owners));
        CollectionAssert.AreEqual(new[] { ali }, owners.ToArray());
        Assert.IsFalse(keeper.KeepPicture("huge", ali, 3, 192, 101, now, out owners));
        Assert.AreEqual(0, owners.Count);

        keeper.Lock();
        Assert.IsFalse(keeper.KeepBubble("d", "D", 1, now, out gone));
        Assert.AreEqual(0, gone.Count);
    }

    /// <summary>
    /// Any call answered PROFILE_LOCKED tells the window (a page, a dialog, a photo read): the
    /// window shows the Locked screen and drops every image. The caller still gets the error;
    /// other errors and answers tell nothing.
    /// </summary>
    [TestMethod]
    public async Task AnyCallAnsweredLocked_TellsTheWindow()
    {
        int told = 0;
        var engine = new LockWatchEngine(new StubEngine()
            .Fail(RavenOps.MessagesHistory, RavenErrorCodes.ProfileLocked, "Raven is locked.")
            .Fail(RavenOps.NodeStatus, RavenErrorCodes.Internal, "busy")
            .Answer(RavenOps.ContactsList, "{\"contacts\":[]}"), () => told++);

        RavenException locked = await Assert.ThrowsExactlyAsync<RavenException>(() => engine.CallAsync(RavenOps.MessagesHistory));
        Assert.AreEqual(RavenErrorCodes.ProfileLocked, locked.Code);
        Assert.AreEqual(1, told);
        await Assert.ThrowsExactlyAsync<RavenException>(() => engine.CallAsync(RavenOps.NodeStatus));
        Assert.AreEqual(1, told, "another error is no lock");
        await engine.CallAsync(RavenOps.ContactsList);
        Assert.AreEqual(1, told);
    }

    // ---------------------------------------------------------------- making and sending a photo

    /// <summary>An encoder that answers from a list, and remembers what it was asked.</summary>
    private sealed class FakeEncoder
    {
        private readonly Func<int, byte[]?> _answer;

        public FakeEncoder(Func<int, byte[]?> answer) => _answer = answer;

        public List<(int Side, int Quality)> Asked { get; } = new();

        public Task<byte[]?> Encode(int side, int quality, CancellationToken ct)
        {
            Asked.Add((side, quality));
            return Task.FromResult(_answer(Asked.Count - 1));
        }
    }

    [TestMethod]
    public async Task APhotoToSend_IsTheFirstStepThatFitsAndPassesTheCheck()
    {
        var fits = new FakeEncoder(_ => JpegFixtures.IphonePhoto);
        CheckedJpeg? photo = await PhotoSender.MakePhotoAsync(fits.Encode, PhotoRules.PhotoMaxBytes);
        Assert.IsNotNull(photo);
        CollectionAssert.AreEqual(new[] { (1600, 80) }, fits.Asked);

        var tooBig = new FakeEncoder(_ => JpegFixtures.IphonePhoto);
        Assert.IsNull(await PhotoSender.MakePhotoAsync(tooBig.Encode, 100_000));
        CollectionAssert.AreEqual(PhotoRules.SendSteps.ToArray(), tooBig.Asked);

        var progressiveFirst = new FakeEncoder(i => i == 0 ? JpegFixtures.Progressive : JpegFixtures.IphonePhoto);
        Assert.IsNotNull(await PhotoSender.MakePhotoAsync(progressiveFirst.Encode, PhotoRules.PhotoMaxBytes));
        Assert.AreEqual(2, progressiveFirst.Asked.Count, "what every Raven would refuse is not sent");

        var unreadable = new FakeEncoder(_ => null);
        Assert.IsNull(await PhotoSender.MakePhotoAsync(unreadable.Encode, PhotoRules.PhotoMaxBytes));
        Assert.AreEqual(1, unreadable.Asked.Count);
        Assert.AreEqual("Raven could not read this photo. Try another one.", PhotoSender.NotReadableText);
    }

    [TestMethod]
    public async Task ThePreview_Is32PixelsThen16_AtFallingQualities()
    {
        var small = new FakeEncoder(_ => JpegFixtures.IphonePreview);
        Assert.IsNotNull(await PhotoSender.MakePreviewAsync(small.Encode));
        CollectionAssert.AreEqual(new[] { (32, 40) }, small.Asked);

        var heavy = new FakeEncoder(_ => JpegFixtures.Glycin);
        Assert.IsNull(await PhotoSender.MakePreviewAsync(heavy.Encode));
        CollectionAssert.AreEqual(
            new[] { 32, 16 }.SelectMany(side => new[] { 40, 30, 20, 10, 1 }.Select(q => (side, q))).ToArray(),
            heavy.Asked);
    }

#if DEBUG
    private static MockRaven MediaMock() => new(ManualTimeProvider.StartingAt2026(), startReady: true, demoEvents: false, mediaDemo: true);

    [TestMethod]
    public async Task SendingStagesWritesAndSends_WithTheCaptionTrimmed()
    {
        var engine = new RecordingEngine(MediaMock());
        CheckedJpeg photo = PhotoRules.CheckPhoto(JpegFixtures.IphonePhoto, out _)!;
        CheckedJpeg preview = CheckedJpeg.From(JpegFixtures.IphonePreview, JpegLimits.PhotoPreview, out _)!;
        Message sent = await PhotoSender.SendAsync(engine, MockRaven.AliAddress, photo, preview, "  " + Caption + "  \n");
        Assert.IsNotNull(sent.Attachment);
        JsonObject args = engine.ArgsOf(RavenOps.AttachmentsSend).Single();
        Assert.AreEqual(Caption, (string?)args["caption"]);
        Assert.AreEqual(1200, (int?)args["width"]);
        Assert.AreEqual(1600, (int?)args["height"]);
        Assert.IsFalse(File.Exists((string?)args["path"]), "the engine took the staged file");
    }

    [TestMethod]
    public async Task AStagedFileIsDeleted_WhenTheSendFailsBeforeTheEngineTookIt()
    {
        var engine = new RecordingEngine(MediaMock())
        {
            Intercept = (op, _) => op == RavenOps.AttachmentsSend ? RecordingEngine.Failure(RavenErrorCodes.Internal, "busy") : null,
        };
        CheckedJpeg photo = PhotoRules.CheckPhoto(JpegFixtures.IphonePhoto, out _)!;
        CheckedJpeg preview = CheckedJpeg.From(JpegFixtures.IphonePreview, JpegLimits.PhotoPreview, out _)!;
        await Assert.ThrowsExactlyAsync<RavenException>(() => PhotoSender.SendAsync(engine, MockRaven.AliAddress, photo, preview, ""));
        string? path = (string?)engine.ArgsOf(RavenOps.AttachmentsSend).Single()["path"];
        Assert.IsFalse(string.IsNullOrEmpty(path));
        Assert.IsFalse(File.Exists(path), "the staged file went");
    }

    /// <summary>Your picture: the first of the iPhone's steps that fits 60,000 bytes, then its preview; what its friends would refuse never goes.</summary>
    [TestMethod]
    public async Task YourPicture_IsTheFirstStepThatFits_WithAPreviewThatPasses()
    {
        var fits = new FakeEncoder(i => i == 0 ? Ali : AliPreview);
        (CheckedJpeg Picture, CheckedJpeg Preview)? made = await PhotoSender.MakePictureAsync(fits.Encode);
        Assert.IsNotNull(made);
        Assert.AreEqual((384, 384), (made.Value.Picture.Shape.Width, made.Value.Picture.Shape.Height));
        Assert.AreEqual((32, 32), (made.Value.Preview.Shape.Width, made.Value.Preview.Shape.Height));
        CollectionAssert.AreEqual(new[] { (384, 70), (32, 40) }, fits.Asked);
        Assert.IsTrue(PictureRules.Sendable(made.Value.Picture.ToArray(), made.Value.Preview.ToArray()));

        byte[] heavy = Ali;
        Array.Resize(ref heavy, PictureRules.PictureMaxBytes + 1);
        var tooHeavy = new FakeEncoder(_ => heavy);
        Assert.IsNull(await PhotoSender.MakePictureAsync(tooHeavy.Encode));
        CollectionAssert.AreEqual(PictureRules.Steps().ToArray(), tooHeavy.Asked, "every step, then nothing");

        var fitsLater = new FakeEncoder(i => i < 3 ? heavy : i == 3 ? Ali : AliPreview);
        Assert.IsNotNull(await PhotoSender.MakePictureAsync(fitsLater.Encode));
        Assert.AreEqual((384, 55), fitsLater.Asked[3]);
        Assert.AreEqual(5, fitsLater.Asked.Count);

        var noPreview = new FakeEncoder(_ => Ali);
        Assert.IsNull(await PhotoSender.MakePictureAsync(noPreview.Encode), "a picture is no preview");
        Assert.AreEqual(1 + PhotoRules.PreviewSides.Count * PhotoRules.PreviewQualities.Count, noPreview.Asked.Count);

        var refused = new FakeEncoder(_ => JpegFixtures.Progressive);
        Assert.IsNull(await PhotoSender.MakePictureAsync(refused.Encode));
        Assert.AreEqual(1, refused.Asked.Count);

        var unreadable = new FakeEncoder(_ => null);
        Assert.IsNull(await PhotoSender.MakePictureAsync(unreadable.Encode));
        Assert.AreEqual(1, unreadable.Asked.Count);
    }
#endif
}
