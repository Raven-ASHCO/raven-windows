using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Engine;
#if DEBUG
using Raven.Windows.Core.Mock;
#endif
using Raven.Windows.Core.Presentation;
using Raven.Windows.Core.Text;
using Raven.Windows.Core.ViewModels;

namespace Raven.Windows.Tests;

/// <summary>
/// A chat's menu: what it offers, what it asks first and says, the calls it makes, and what the
/// list shows afterwards.
/// </summary>
[TestClass]
public sealed class ChatControlsTests
{
    private static ChatAction[] Actions(IReadOnlyList<IReadOnlyList<ChatMenu.Item>> menu) => menu.SelectMany(p => p).Select(i => i.Action).ToArray();

    private static string TextOf(IReadOnlyList<IReadOnlyList<ChatMenu.Item>> menu, ChatAction action)
        => menu.SelectMany(p => p).Single(i => i.Action == action).Text;

    [TestMethod]
    public void AFriendsMenu_FollowsWhoTheyAre()
    {
        var friend = new Contact { Address = "a", Name = "Ali", Verified = true };
        IReadOnlyList<IReadOnlyList<ChatMenu.Item>> menu = ChatMenu.ForFriend(friend);
        Assert.AreEqual(3, menu.Count);
        CollectionAssert.AreEqual(new[]
        {
            ChatAction.Pin, ChatAction.Rename, ChatAction.CheckWords, ChatAction.Routes,
            ChatAction.Clear, ChatAction.Delete,
            ChatAction.Unverify, ChatAction.Block, ChatAction.Remove,
        }, Actions(menu));
        Assert.AreEqual("Block Ali", TextOf(menu, ChatAction.Block));

        menu = ChatMenu.ForFriend(new Contact { Address = "a", Name = "Ali", Pinned = true, Blocked = true });
        ChatAction[] actions = Actions(menu);
        Assert.AreEqual(ChatAction.Unpin, actions[0]);
        CollectionAssert.Contains(actions, ChatAction.Unblock);
        CollectionAssert.DoesNotContain(actions, ChatAction.Block);
        CollectionAssert.DoesNotContain(actions, ChatAction.Unverify, "nothing to remove");
        Assert.AreEqual("Unblock Ali", TextOf(menu, ChatAction.Unblock));
    }

    [TestMethod]
    public void AGroupsMenu_HasOnlyWhatIsForAGroup()
    {
        CollectionAssert.AreEqual(new[] { ChatAction.Pin, ChatAction.Members, ChatAction.Clear, ChatAction.Delete },
            Actions(ChatMenu.ForGroup(new Group { Id = "g", Name = "Trip" })));
        CollectionAssert.AreEqual(new[] { ChatAction.Unpin, ChatAction.Members, ChatAction.Clear, ChatAction.Delete },
            Actions(ChatMenu.ForGroup(new Group { Id = "g", Name = "Trip", Pinned = true })));
    }

    [TestMethod]
    public void WhatLosesSomething_IsAskedFirst_AndNothingElseIs()
    {
        var asked = new HashSet<ChatAction> { ChatAction.Clear, ChatAction.Delete, ChatAction.Unverify, ChatAction.Block, ChatAction.Remove };
        foreach (ChatAction action in Enum.GetValues<ChatAction>())
        {
            ChatQuestion? question = ChatQuestion.For(action, "Ali", group: false);
            Assert.AreEqual(asked.Contains(action), question is not null, action.ToString());
            if (question is null) continue;
            StringAssert.Contains(question.Title, "Ali");
            StringAssert.EndsWith(question.Title, "?");
            StringAssert.Contains(question.Body, "Ali");
            foreach (string text in new[] { question.Title, question.Body, question.Button })
            {
                Assert.IsFalse(text.Contains('{') || text.Contains('['), text);
                Assert.IsFalse(string.IsNullOrWhiteSpace(text), action.ToString());
            }
        }
    }

    [TestMethod]
    public void TheQuestionsSayWhatStays()
    {
        const string copy = "A sealed copy that a friend already holds";
        foreach (ChatAction action in new[] { ChatAction.Delete, ChatAction.Block, ChatAction.Remove })
            StringAssert.Contains(ChatQuestion.For(action, "Ali", group: false)!.Body, copy, action.ToString());
        StringAssert.Contains(ChatQuestion.For(ChatAction.Clear, "Ali", group: false)!.Body, "still wait stay and are still sent");
        StringAssert.Contains(ChatQuestion.For(ChatAction.Clear, "Trip", group: true)!.Body, "still wait stay and are still sent");
        StringAssert.Contains(ChatQuestion.For(ChatAction.Delete, "Trip", group: true)!.Body, "may still arrive");
        StringAssert.Contains(ChatQuestion.For(ChatAction.Block, "Ali", group: false)!.Body, "unblock");
        StringAssert.Contains(ChatQuestion.For(ChatAction.Unverify, "Ali", group: false)!.Body, "the chat stays");
    }

    [TestMethod]
    public void PinnedChatsComeFirst_AndTheEnginesOrderStays()
    {
        Contact[] friends = { new() { Address = "a" }, new() { Address = "b", Pinned = true }, new() { Address = "c" }, new() { Address = "d", Pinned = true } };
        CollectionAssert.AreEqual(new[] { "b", "d", "a", "c" }, ChatList.Order(friends).Select(c => c.Address).ToArray());
        Group[] groups = { new() { Id = "a" }, new() { Id = "b", Pinned = true } };
        CollectionAssert.AreEqual(new[] { "b", "a" }, ChatList.Order(groups).Select(g => g.Id).ToArray());
    }

    [TestMethod]
    public void ADeletedChatIsOutOfTheList_UntilItIsLookedForOrOpened()
    {
        Assert.IsTrue(ChatList.Shows(hidden: false, open: false, "Ali", ""));
        Assert.IsFalse(ChatList.Shows(hidden: true, open: false, "Ali", ""));
        Assert.IsTrue(ChatList.Shows(hidden: true, open: true, "Ali", ""));
        Assert.IsTrue(ChatList.Shows(hidden: true, open: false, "Ali", "al"));
        Assert.IsFalse(ChatList.Shows(hidden: false, open: true, "Ali", "mina"));
    }

    [TestMethod]
    public void ABlockedFriend_IsSaidSo()
    {
        var friend = new Contact { Address = "a", Name = "Ali", Verified = true, Blocked = true, Presence = Presences.InTouch, Waiting = new WaitingInfo { Count = 1, UntilMs = 10 } };
        Assert.AreEqual(WindowsText.Get("windows.chat.blocked"), ContactPresenter.StatusLine(friend, 1));
        Assert.AreEqual(Presences.None, ContactPresenter.DotPresence(friend));
        Assert.IsNull(AwayPresenter.For(friend, Array.Empty<Message>(), 1), "nothing goes to them, so nothing promises that it will");
    }

    // ------------------------------------------------------------------ the calls

    private static RecordingEngine Recorder()
    {
        const string cleared = """{"cleared":2,"pending_kept":0}""";
        const string contact = """{"contact":{"address":"a","name":"n"}}""";
        return new RecordingEngine(new StubEngine()
            .Answer(RavenOps.ChatsPin, """{"pinned":true}""")
            .Answer(RavenOps.MessagesClear, cleared)
            .Answer(RavenOps.GroupsClear, cleared)
            .Answer(RavenOps.ChatsDelete, """{"deleted":true,"cleared":0,"pending_kept":0}""")
            .Answer(RavenOps.ContactsBlock, contact)
            .Answer(RavenOps.ContactsUnblock, contact)
            .Answer(RavenOps.ContactsUnverify, contact)
            .Answer(RavenOps.ContactsRemove, "{}"));
    }

    private static string[] Calls(RecordingEngine engine)
        => engine.Calls.Select(c => c.Op + " " + string.Join(",", c.Args.Select(a => a.Key + "=" + a.Value?.ToJsonString().Trim('"')))).ToArray();

    [TestMethod]
    public async Task EveryActionMakesItsCalls()
    {
        foreach ((ChatAction action, string calls) in new[]
        {
            (ChatAction.Pin, "chats.pin address=a,pinned=true"),
            (ChatAction.Unpin, "chats.pin address=a,pinned=false"),
            (ChatAction.Clear, "messages.clear address=a,include_pending=false"),
            (ChatAction.Delete, "messages.clear address=a,include_pending=true|chats.delete address=a"),
            (ChatAction.Unverify, "contacts.unverify address=a"),
            (ChatAction.Block, "contacts.block address=a"),
            (ChatAction.Unblock, "contacts.unblock address=a"),
            (ChatAction.Remove, "messages.clear address=a,include_pending=true|contacts.remove address=a"),
        })
        {
            RecordingEngine engine = Recorder();
            await new ChatControls(engine).FriendAsync(action, "a");
            CollectionAssert.AreEqual(calls.Split('|'), Calls(engine), action.ToString());
        }
        foreach ((ChatAction action, string calls) in new[]
        {
            (ChatAction.Pin, "chats.pin group=g,pinned=true"),
            (ChatAction.Unpin, "chats.pin group=g,pinned=false"),
            (ChatAction.Clear, "groups.clear group=g,include_pending=false"),
            (ChatAction.Delete, "groups.clear group=g,include_pending=true|chats.delete group=g"),
        })
        {
            RecordingEngine engine = Recorder();
            await new ChatControls(engine).GroupAsync(action, "g");
            CollectionAssert.AreEqual(calls.Split('|'), Calls(engine), action.ToString());
        }
    }

    [TestMethod]
    public async Task AFriendIsNotRemoved_WhenTheirChatCouldNotBeCleared()
    {
        RecordingEngine engine = Recorder();
        engine.Intercept = (op, _) => op == RavenOps.MessagesClear ? RecordingEngine.Failure(RavenErrorCodes.Internal, "no") : null;
        foreach (ChatAction action in new[] { ChatAction.Remove, ChatAction.Delete })
            await Assert.ThrowsExactlyAsync<RavenException>(() => new ChatControls(engine).FriendAsync(action, "a"));
        CollectionAssert.AreEqual(new[] { RavenOps.MessagesClear, RavenOps.MessagesClear }, engine.Ops.ToArray(), "a kept history never outlives its friend");
    }

    [TestMethod]
    public async Task WhatOnlyOpensAWindow_IsNoCall()
    {
        RecordingEngine engine = Recorder();
        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() => new ChatControls(engine).FriendAsync(ChatAction.Rename, "a"));
        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() => new ChatControls(engine).GroupAsync(ChatAction.Block, "g"));
        Assert.AreEqual(0, engine.Calls.Count);
    }

#if DEBUG
    // ------------------------------------------------------------------ the demo engine

    private static async Task<Contact> ContactAsync(IRavenEngine engine, string address)
        => (await engine.ContactsListAsync()).Single(c => c.Address == address);

    [TestMethod]
    public async Task TheDemo_ClearsDeletesAndRemovesAChat()
    {
        ManualTimeProvider clock = ManualTimeProvider.StartingAt2026();
        var engine = new MockRaven(clock, startReady: true, demoEvents: false);
        var chats = new ChatControls(engine);
        Message waits = await engine.MessagesSendAsync(MockRaven.MinaAddress, "Hello");

        await chats.FriendAsync(ChatAction.Clear, MockRaven.MinaAddress);
        IReadOnlyList<Message> left = await engine.MessagesHistoryAsync(MockRaven.MinaAddress, null, 100);
        Assert.IsTrue(left.Any(m => m.Id == waits.Id), "what still waits stays");
        Assert.IsTrue(left.All(m => m.IsOutgoing));
        Assert.AreEqual(0, (await ContactAsync(engine, MockRaven.MinaAddress)).Unread);

        await chats.FriendAsync(ChatAction.Delete, MockRaven.MinaAddress);
        Assert.AreEqual(0, (await engine.MessagesHistoryAsync(MockRaven.MinaAddress, null, 100)).Count);
        Contact mina = await ContactAsync(engine, MockRaven.MinaAddress);
        Assert.IsTrue(mina.Hidden);
        Assert.IsNull(mina.Waiting);

        clock.Advance(1000);
        await engine.MessagesSendAsync(MockRaven.MinaAddress, "Hello again");
        Assert.IsFalse((await ContactAsync(engine, MockRaven.MinaAddress)).Hidden, "a new message brings the chat back");

        await chats.FriendAsync(ChatAction.Remove, MockRaven.MinaAddress);
        Assert.IsFalse((await engine.ContactsListAsync()).Any(c => c.Address == MockRaven.MinaAddress));
    }

    [TestMethod]
    public async Task TheDemo_BlocksUnverifiesAndPins()
    {
        var engine = new MockRaven(ManualTimeProvider.StartingAt2026(), startReady: true, demoEvents: false);
        var chats = new ChatControls(engine);
        await chats.FriendAsync(ChatAction.Pin, MockRaven.AliAddress);
        await chats.FriendAsync(ChatAction.Block, MockRaven.AliAddress);
        Contact ali = await ContactAsync(engine, MockRaven.AliAddress);
        Assert.IsTrue(ali.Pinned && ali.Blocked);
        RavenException refused = await Assert.ThrowsExactlyAsync<RavenException>(() => engine.MessagesSendAsync(MockRaven.AliAddress, "Hi"));
        Assert.AreEqual(RavenErrorCodes.ContactBlocked, refused.Code);

        await chats.FriendAsync(ChatAction.Unblock, MockRaven.AliAddress);
        await chats.FriendAsync(ChatAction.Unverify, MockRaven.AliAddress);
        await chats.FriendAsync(ChatAction.Unpin, MockRaven.AliAddress);
        ali = await ContactAsync(engine, MockRaven.AliAddress);
        Assert.IsFalse(ali.Pinned || ali.Blocked || ali.Verified);
    }

    [TestMethod]
    public async Task TheDemo_ClearsAndHidesAGroup()
    {
        ManualTimeProvider clock = ManualTimeProvider.StartingAt2026();
        var engine = new MockRaven(clock, startReady: true, demoEvents: false, labNetwork: true);
        var chats = new ChatControls(engine);
        await chats.GroupAsync(ChatAction.Pin, MockRaven.DemoGroupId);
        await chats.GroupAsync(ChatAction.Delete, MockRaven.DemoGroupId);
        Group group = (await engine.GroupsListAsync()).Groups.Single(g => g.Id == MockRaven.DemoGroupId);
        Assert.IsTrue(group.Pinned && group.Hidden);
        Assert.AreEqual(0, (await engine.GroupsHistoryAsync(MockRaven.DemoGroupId, null, 100)).Count);
    }
#endif
}
