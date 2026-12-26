using System;
using System.Collections.Generic;
using System.Linq;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Text;

namespace Raven.Windows.Core.Presentation;

/// <summary>What can be done with a friend or a chat from its row in the sidebar.</summary>
public enum ChatAction
{
    Pin,
    Unpin,
    Rename,
    CheckWords,
    Routes,
    Members,
    Clear,
    Delete,
    Unverify,
    Block,
    Unblock,
    Remove,
}

/// <summary>
/// The right click menu of a friend and of a group, in the names and the order of the Mac app: the
/// list and the friend first, then what goes for good, then who the friend is to you. Each inner
/// list is one part of the menu, with a line between two parts.
/// </summary>
public static class ChatMenu
{
    public readonly record struct Item(ChatAction Action, string Text);

    public static IReadOnlyList<IReadOnlyList<Item>> ForFriend(Contact friend)
    {
        string name = ContactPresenter.DisplayName(friend);
        var who = new List<Item>();
        if (friend.Verified) who.Add(new Item(ChatAction.Unverify, WindowsText.Get("windows.chat.unverify")));
        who.Add(friend.Blocked
            ? new Item(ChatAction.Unblock, WindowsText.Format("windows.chat.unblock", ("name", name)))
            : new Item(ChatAction.Block, WindowsText.Format("windows.chat.block", ("name", name))));
        who.Add(new Item(ChatAction.Remove, WindowsText.Get("windows.chat.remove")));
        return new IReadOnlyList<Item>[]
        {
            new[]
            {
                PinItem(friend.Pinned),
                new Item(ChatAction.Rename, Loc.Get("contact.rename")),
                new Item(ChatAction.CheckWords, Loc.Get("home.banner.notVerified.action")),
                new Item(ChatAction.Routes, Loc.Format("network.routes.title", ("name", name))),
            },
            Gone(),
            who,
        };
    }

    public static IReadOnlyList<IReadOnlyList<Item>> ForGroup(Group group) => new IReadOnlyList<Item>[]
    {
        new[] { PinItem(group.Pinned), new Item(ChatAction.Members, Loc.Get("group.membersButton")) },
        Gone(),
    };

    private static Item PinItem(bool pinned) => pinned
        ? new Item(ChatAction.Unpin, WindowsText.Get("windows.chat.unpin"))
        : new Item(ChatAction.Pin, WindowsText.Get("windows.chat.pin"));

    private static Item[] Gone() => new[]
    {
        new Item(ChatAction.Clear, WindowsText.Get("windows.chat.clear")),
        new Item(ChatAction.Delete, WindowsText.Get("windows.chat.delete")),
    };
}

/// <summary>
/// What is asked before something that cannot be taken back at once: what it does, what stays, and
/// the button that does it. Pin and unblock lose nothing: they are not asked.
/// </summary>
public sealed record ChatQuestion(string Title, string Body, string Button)
{
    /// <summary>The question before <paramref name="action"/>, or null when it is done at once.</summary>
    public static ChatQuestion? For(ChatAction action, string name, bool group) => action switch
    {
        ChatAction.Clear => Ask("windows.ask.clear", name, WindowsText.Get("windows.ask.clear.button"),
            group ? "windows.ask.clear.bodyGroup" : "windows.ask.clear.body"),
        ChatAction.Delete => Ask("windows.ask.delete", name, WindowsText.Get("windows.chat.delete"),
            group ? "windows.ask.delete.bodyGroup" : "windows.ask.delete.body"),
        ChatAction.Unverify => Ask("windows.ask.unverify", name, WindowsText.Get("windows.chat.unverify"), "windows.ask.unverify.body"),
        ChatAction.Block => Ask("windows.ask.block", name, WindowsText.Get("windows.ask.block.button"), "windows.ask.block.body"),
        ChatAction.Remove => Ask("windows.ask.remove", name, WindowsText.Get("windows.ask.remove.button"), "windows.ask.remove.body"),
        _ => null,
    };

    private static ChatQuestion Ask(string title, string name, string button, string body)
        => new(WindowsText.Format(title, ("name", name)), WindowsText.Format(body, ("name", name)), button);
}

/// <summary>Which chats the sidebar lists, and in which order.</summary>
public static class ChatList
{
    /// <summary>Pinned chats first; within both parts the engine's order stays.</summary>
    public static IReadOnlyList<Contact> Order(IEnumerable<Contact> friends) => friends.OrderBy(c => c.Pinned ? 0 : 1).ToList();

    public static IReadOnlyList<Group> Order(IEnumerable<Group> groups) => groups.OrderBy(g => g.Pinned ? 0 : 1).ToList();

    /// <summary>
    /// A deleted chat (hidden) is out of the list until a new message comes; a search by name finds
    /// it all the same, and the open one stays while it is open.
    /// </summary>
    public static bool Shows(bool hidden, bool open, string name, string query) => query.Length == 0
        ? !hidden || open
        : name.Contains(query, StringComparison.CurrentCultureIgnoreCase);
}
