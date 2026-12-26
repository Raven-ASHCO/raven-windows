using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Presentation;

namespace Raven.Windows.Tests;

/// <summary>When a new message shows a notice, and that the notice names no one and quotes nothing.</summary>
[TestClass]
public sealed class NoticesTests
{
    [TestMethod]
    public void OnlySomeoneElsesMessageCounts()
    {
        Assert.IsTrue(Notices.IsForYou(new RavenEvent { Kind = EventKinds.Incoming, Message = new Message { Direction = Directions.In } }));
        Assert.IsFalse(Notices.IsForYou(new RavenEvent { Kind = EventKinds.Incoming, Message = new Message { Direction = Directions.Out } }));
        Assert.IsFalse(Notices.IsForYou(new RavenEvent { Kind = EventKinds.Outgoing, Message = new Message { Direction = Directions.Out } }));
        Assert.IsTrue(Notices.IsForYou(new RavenEvent { Kind = EventKinds.GroupMessage, GroupMessage = new GroupMessage { Mine = false } }));
        Assert.IsFalse(Notices.IsForYou(new RavenEvent { Kind = EventKinds.GroupMessage, GroupMessage = new GroupMessage { Mine = true } }));
        foreach (string kind in new[] { EventKinds.StatusOk, EventKinds.Receipt, EventKinds.Unread, EventKinds.GroupChanged, EventKinds.Attachment, "a newer kind" })
            Assert.IsFalse(Notices.IsForYou(new RavenEvent { Kind = kind }), kind);
    }

    [TestMethod]
    public void InFrontOrSwitchedOff_ThereIsNone()
    {
        var gate = new NoticeGate();
        Assert.IsFalse(gate.Message(on: true, inFront: true, 1_000));
        Assert.IsFalse(gate.Message(on: false, inFront: false, 1_000));
        Assert.IsFalse(gate.Seen(), "nothing was shown, nothing to take away");
        Assert.IsTrue(gate.Message(on: true, inFront: false, 1_001), "a message read in front does not start the gap");
    }

    [TestMethod]
    public void ABurstIsOneNotice_AndTheNextComesAfterTheGap()
    {
        var gate = new NoticeGate();
        Assert.IsTrue(gate.Message(true, false, 0));
        foreach (long at in new long[] { 1, 5_000, NoticeGate.GapMs - 1 }) Assert.IsFalse(gate.Message(true, false, at), $"{at}");
        Assert.IsTrue(gate.Message(true, false, NoticeGate.GapMs));
    }

    [TestMethod]
    public void ComingBackTakesItAway_AndTheNextOneIsNotHeldBack()
    {
        var gate = new NoticeGate();
        Assert.IsTrue(gate.Message(true, false, 100));
        Assert.IsTrue(gate.Seen());
        Assert.IsFalse(gate.Seen(), "taken away once");
        Assert.IsTrue(gate.Message(true, false, 101));
    }

    [TestMethod]
    public void TheNoticeNamesNoOneAndQuotesNothing()
    {
        Assert.AreEqual("New message in Raven", Notices.Text);
        // One place shows it, and it is given that text and nothing else.
        string app = File.ReadAllText(Path.Combine(RepoPaths.RequireWindowsRoot(), "src", "Raven.Windows", "App.xaml.cs"));
        Assert.AreEqual(2, app.Split("ShowNotice(").Length, "one call");
        StringAssert.Contains(app, "ShowNotice(Notices.Text)");
        foreach (string file in Directory.EnumerateFiles(Path.Combine(RepoPaths.RequireWindowsRoot(), "src", "Raven.Windows"), "*.cs", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file) is "App.xaml.cs" or "TrayIcon.cs") continue;
            Assert.IsFalse(File.ReadAllText(file).Contains("ShowNotice(", StringComparison.Ordinal), Path.GetFileName(file));
        }
    }
}
