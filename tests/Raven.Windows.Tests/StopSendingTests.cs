using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Media;
#if DEBUG
using Raven.Windows.Core.Mock;
#endif
using Raven.Windows.Core.Text;
using Raven.Windows.Core.ViewModels;

namespace Raven.Windows.Tests;

/// <summary>A message or a photo of yours that has not arrived can be stopped, and Message details offers what fits.</summary>
[TestClass]
public sealed class StopSendingTests
{
    private const string PhotoId = "00112233445566778899aabbccddeeff";

    private static Message Mine(string state, string? photo = null, long done = 10) => new()
    {
        Id = "m1",
        Direction = Directions.Out,
        State = state,
        Attachment = photo is null ? null : new Attachment { Id = PhotoId, Kind = AttachmentKinds.Photo, State = photo, Bytes = 100, BytesDone = done },
    };

    [TestMethod]
    public void APhotoCanBeStopped_UntilItIsAllThere()
    {
        foreach (string state in new[] { AttachmentStates.Sending, AttachmentStates.Sent, AttachmentStates.Waiting })
            Assert.IsTrue(PhotoRules.CanStop(Mine(MessageStates.Sent, state)), state);
        foreach (string state in new[] { AttachmentStates.Delivered, AttachmentStates.Failed, AttachmentStates.NeedsUpdate, "a newer state" })
            Assert.IsFalse(PhotoRules.CanStop(Mine(MessageStates.Sent, state)), state);
        Assert.IsFalse(PhotoRules.CanStop(Mine(MessageStates.Sending, AttachmentStates.Sending, done: 100)), "only the receipt is missing");
        Assert.IsFalse(PhotoRules.CanStop(Mine(MessageStates.Delivered, AttachmentStates.Sending)));
        Assert.IsFalse(PhotoRules.CanStop(Mine(MessageStates.Sending)), "words have no photo");
        Message theirs = Mine(MessageStates.Delivered, AttachmentStates.Downloading);
        theirs.Direction = Directions.In;
        Assert.IsFalse(PhotoRules.CanStop(theirs));
    }

    [TestMethod]
    public void TheDetailsOfferWhatFits()
    {
        string stopTrying = Loc.Get("message.stopTrying"), tryNow = Loc.Get("message.tryNow"), sendAgain = Loc.Get("message.sendAgain");
        Assert.AreEqual(new MessageButtons(tryNow, stopTrying), MessageButtons.For(Mine(MessageStates.Waiting)));
        Assert.AreEqual(new MessageButtons(tryNow, stopTrying), MessageButtons.For(Mine(MessageStates.Waiting, AttachmentStates.Waiting)));
        foreach (string ended in new[] { MessageStates.Failed, MessageStates.TimeRanOut, MessageStates.NotSentMeetFirst })
            Assert.AreEqual(new MessageButtons(sendAgain, null), MessageButtons.For(Mine(ended)), ended);
        Assert.AreEqual(new MessageButtons(null, WindowsText.Get("windows.photo.stop")), MessageButtons.For(Mine(MessageStates.Sending, AttachmentStates.Sending)));
        Assert.AreEqual(new MessageButtons(sendAgain, null), MessageButtons.For(Mine(MessageStates.Sent, AttachmentStates.Failed)), "its photo did not go");
        foreach (string state in new[] { MessageStates.Sending, MessageStates.Sent, MessageStates.Delivered, "a newer state" })
            Assert.AreEqual(default(MessageButtons), MessageButtons.For(Mine(state)), state);
        Message theirs = Mine(MessageStates.Waiting);
        theirs.Direction = Directions.In;
        Assert.AreEqual(default(MessageButtons), MessageButtons.For(theirs));
    }

    [TestMethod]
    public async Task APhotoStopsWithItsOwnCall_AndWordsWithTheirs()
    {
        const string row = """{"message":{"id":"m1","direction":"out","state":"failed"}}""";
        var engine = new RecordingEngine(new StubEngine()
            .Answer(RavenOps.AttachmentsCancel, "{}")
            .Answer(RavenOps.MessagesDetails, row)
            .Answer(RavenOps.MessagesStop, row));
        Message stopped = await StopSending.StopAsync(engine, Mine(MessageStates.Waiting, AttachmentStates.Waiting));
        Assert.AreEqual(MessageStates.Failed, stopped.State);
        CollectionAssert.AreEqual(new[] { RavenOps.AttachmentsCancel, RavenOps.MessagesDetails }, engine.Ops.ToArray());
        Assert.AreEqual(PhotoId, (string?)engine.ArgsOf(RavenOps.AttachmentsCancel)[0]["id"]);

        await StopSending.StopAsync(engine, Mine(MessageStates.Waiting));
        Assert.AreEqual(RavenOps.MessagesStop, engine.Ops[^1]);
    }

#if DEBUG
    [TestMethod]
    public async Task TheDemosPhotoStops_AndStaysStopped()
    {
        ManualTimeProvider clock = ManualTimeProvider.StartingAt2026();
        var engine = new MockRaven(clock, startReady: true, demoEvents: false);
        string path = await engine.AttachmentsStageAsync();
        await File.WriteAllBytesAsync(path, MockRaven.DemoImage("demo-photo-1.jpg"));
        Message sent = await engine.AttachmentsSendPhotoAsync(MockRaven.AliAddress, path, "", Convert.ToBase64String(MockRaven.DemoImage("demo-photo-1-preview.jpg")), 1200, 1600);
        clock.Advance(800);
        await engine.EventsPollAsync(0);

        Message stopped = await StopSending.StopAsync(engine, sent);
        Assert.AreEqual(AttachmentStates.Failed, stopped.Attachment!.State);
        Assert.AreEqual(MessageStates.Failed, stopped.State);
        clock.Advance(5000);
        await engine.EventsPollAsync(0);
        Assert.AreEqual(MessageStates.Failed, (await engine.MessagesDetailsAsync(sent.Id)).Message.State, "it does not arrive later");
    }
#endif
}
