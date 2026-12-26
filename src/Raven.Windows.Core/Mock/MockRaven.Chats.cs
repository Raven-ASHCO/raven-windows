#if DEBUG
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json.Nodes;
using Raven.Windows.Core.Engine;

namespace Raven.Windows.Core.Mock;

/// <summary>
/// The mock's chat controls (API.md, "Chat controls"): block, remove verification, clear, delete, pin
/// and looks. As the engine: a clear keeps what still waits to be sent (but never a waiting photo) unless
/// include_pending stops it, and a deleted chat is hidden until a newer message.
/// </summary>
public sealed partial class MockRaven
{
    private JsonNode ChatControlsDispatch(string op, JsonObject a)
    {
        if (op == RavenOps.ChatsPin || op == RavenOps.ChatsDelete)
        {
            string? address = OptString(a, "address");
            string? group = OptString(a, "group");
            if ((address is null) == (group is null)) throw Bad("name one chat: \"address\" (a friend) or \"group\"");
            if (group is not null) return GroupsDispatch(op, a);
        }
        Friend friend = FindFriend(ReqString(a, "address"));
        Contact contact = friend.Contact;
        switch (op)
        {
            case RavenOps.ChatsPin:
                contact.Pinned = OptBool(a, "pinned") ?? throw Bad("\"pinned\" is required (true or false)");
                return Obj(("pinned", contact.Pinned));

            case RavenOps.MessagesClear:
                return ClearChat(friend, OptBool(a, "include_pending") ?? false);

            case RavenOps.ChatsDelete:
            {
                JsonObject cleared = ClearChat(friend, includePending: false);
                friend.HiddenAtMs = NowMs;
                cleared["deleted"] = true;
                return cleared;
            }

            case RavenOps.ContactsBlock:
                contact.Blocked = true;
                break;
            case RavenOps.ContactsUnblock:
                contact.Blocked = false;
                break;
            case RavenOps.ContactsUnverify:
                contact.Verified = false;
                break;
            default:
                throw Bad($"unknown op '{op}'");
        }
        SetPictureMembers(friend);
        SetHidden(friend);
        return new JsonObject { ["contact"] = ToNode(contact) };
    }

    /// <summary>contacts.set_looks (API.md, "Looks"): everything is read before anything changes.</summary>
    private JsonObject SetLooks(JsonObject a)
    {
        bool ifNone = OptBool(a, "if_none") ?? throw Bad("\"if_none\" is required (true or false)");
        if (a["looks"] is not JsonArray asked) throw Bad("\"looks\" is required: a list of {\"address\", \"look\"}");
        var changes = new List<(string Address, int? Look)>();
        foreach (JsonNode? item in asked)
        {
            if (item is not JsonObject one || !one.TryGetPropertyValue("look", out JsonNode? given))
                throw Bad("each of \"looks\" needs an \"address\" and a \"look\" (a number, or null to forget it)");
            int? look = null;
            if (given is not null)
            {
                if (!ushort.TryParse(given.ToJsonString(), NumberStyles.None, CultureInfo.InvariantCulture, out ushort number))
                    throw Bad("a \"look\" must be a whole number from 0 to 65535, or null");
                look = number;
            }
            changes.Add((ReqString(one, "address"), look));
        }

        var named = new List<Contact>();
        var notContacts = new JsonArray();
        foreach ((string address, int? look) in changes)
        {
            Contact? contact = _friends.FirstOrDefault(f => f.Contact.Address == address)?.Contact;
            if (contact is null)
            {
                notContacts.Add((JsonNode)address);
                continue;
            }
            if (look is null || !ifNone || contact.Look is null) contact.Look = look;
            if (!named.Contains(contact)) named.Add(contact);
        }
        var looks = new JsonArray();
        foreach (Contact contact in named) looks.Add(ToNode(new FriendLook { Address = contact.Address, Look = contact.Look }));
        return new JsonObject { ["looks"] = looks, ["not_contacts"] = notContacts };
    }

    private static void SetHidden(Friend friend)
    {
        long newest = friend.Messages.Count == 0 ? 0 : friend.Messages.Max(m => m.AtMs);
        friend.Contact.Hidden = friend.HiddenAtMs is long at && newest <= at;
    }

    private JsonObject ClearChat(Friend friend, bool includePending)
    {
        static bool Waits(Message m) => m.IsOutgoing && m.State is MessageStates.Sending or MessageStates.Sent or MessageStates.Waiting;
        foreach (Message m in friend.Messages.Where(m => Waits(m) && (includePending || m.Attachment is not null)))
            m.State = MessageStates.Failed;
        int cleared = friend.Messages.RemoveAll(m => !Waits(m));
        RecomputeWaiting(friend);
        CountUnread(friend, NowMs);
        return Obj(("cleared", cleared), ("pending_kept", friend.Messages.Count));
    }

    private JsonObject ClearGroup(MockGroup group, bool includePending)
    {
        bool Waits(GroupMessage m) => !includePending && m.Mine
            && m.Receipts.Any(r => r.State is GroupReceiptStates.Waiting or GroupReceiptStates.Sent);
        int cleared = group.Messages.RemoveAll(m => !Waits(m));
        group.Unread = 0;
        GroupChanged(group, NowMs);
        return Obj(("cleared", cleared), ("pending_kept", group.Messages.Count));
    }
}
#endif
