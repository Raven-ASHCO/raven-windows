using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Raven.Windows.Core.Engine;

/// <summary>
/// Typed wrappers over <see cref="IRavenEngine.CallAsync"/>, one per operation of
/// desktop/api/API.md. They only shape arguments and results; all logic stays in the engine.
/// </summary>
public static class RavenApi
{
    /// <summary>Calls <paramref name="op"/> and deserialises the result into <typeparamref name="T"/>.</summary>
    public static async Task<T> CallAsync<T>(this IRavenEngine engine, string op, JsonObject? args = null, CancellationToken ct = default)
        where T : class, new()
    {
        JsonObject result = await engine.CallAsync(op, args, ct).ConfigureAwait(false);
        try
        {
            return result.Deserialize<T>(RavenJson.Options) ?? new T();
        }
        catch (JsonException ex)
        {
            throw RavenException.Protocol($"{op}: result has an unexpected shape ({ex.Message})", ex);
        }
    }

    // ---- app and profile ------------------------------------------------------------

    public static Task<AppInfo> AppInfoAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<AppInfo>(RavenOps.AppInfo, null, ct);

    public static Task<ProfileState> ProfileStateAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<ProfileState>(RavenOps.ProfileState, null, ct);

    public static Task<IdentityCreated> IdentityCreateAsync(this IRavenEngine e, string? displayName, CancellationToken ct = default)
    {
        var args = new JsonObject();
        if (!string.IsNullOrWhiteSpace(displayName)) args["display_name"] = displayName.Trim();
        return e.CallAsync<IdentityCreated>(RavenOps.IdentityCreate, args, ct);
    }

    public static Task<Me> IdentityMeAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<Me>(RavenOps.IdentityMe, null, ct);

    // ---- cards ----------------------------------------------------------------------

    /// <summary>
    /// Your card: your key and your Tor address, never the network address of this computer. A
    /// card is shared in plain text, so include_address is always false, whatever an engine's
    /// default: friends you verified learn where to reach you inside your encrypted link.
    /// </summary>
    public static Task<CardMade> CardMakeAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<CardMade>(RavenOps.CardMake, new JsonObject { ["include_address"] = false }, ct);

    /// <summary>Reads a friend's invite or card. Never returns the friend's security words.</summary>
    public static Task<CardParsed> CardParseAsync(this IRavenEngine e, string text, CancellationToken ct = default)
        => e.CallAsync<CardParsed>(RavenOps.CardParse, new JsonObject { ["text"] = text }, ct);

    // ---- contacts -------------------------------------------------------------------

    public static async Task<IReadOnlyList<Contact>> ContactsListAsync(this IRavenEngine e, CancellationToken ct = default)
        => (await e.CallAsync<ContactsResult>(RavenOps.ContactsList, null, ct).ConfigureAwait(false)).Contacts;

    /// <summary>Adds a friend from an invite or card; the friend is saved as not verified.</summary>
    public static async Task<Contact> ContactsAddAsync(this IRavenEngine e, string text, string name, CancellationToken ct = default)
        => (await e.CallAsync<ContactResult>(RavenOps.ContactsAdd, new JsonObject { ["text"] = text, ["name"] = name }, ct).ConfigureAwait(false)).Contact;

    public static async Task<Contact> ContactsRenameAsync(this IRavenEngine e, string address, string name, CancellationToken ct = default)
        => (await e.CallAsync<ContactResult>(RavenOps.ContactsRename, new JsonObject { ["address"] = address, ["name"] = name }, ct).ConfigureAwait(false)).Contact;

    public static async Task ContactsRemoveAsync(this IRavenEngine e, string address, CancellationToken ct = default)
        => await e.CallAsync(RavenOps.ContactsRemove, new JsonObject { ["address"] = address }, ct).ConfigureAwait(false);

    public static async Task<Contact> ContactsSetAddressAsync(this IRavenEngine e, string address, string lan, CancellationToken ct = default)
        => (await e.CallAsync<ContactResult>(RavenOps.ContactsSetAddress, new JsonObject { ["address"] = address, ["lan"] = lan }, ct).ConfigureAwait(false)).Contact;

    /// <summary>Their messages are dropped and nothing goes to them; the contact and the chat stay.</summary>
    public static async Task<Contact> ContactsBlockAsync(this IRavenEngine e, string address, CancellationToken ct = default)
        => (await e.CallAsync<ContactResult>(RavenOps.ContactsBlock, new JsonObject { ["address"] = address }, ct).ConfigureAwait(false)).Contact;

    public static async Task<Contact> ContactsUnblockAsync(this IRavenEngine e, string address, CancellationToken ct = default)
        => (await e.CallAsync<ContactResult>(RavenOps.ContactsUnblock, new JsonObject { ["address"] = address }, ct).ConfigureAwait(false)).Contact;

    /// <summary>Not verified any more, until the words are checked again; the contact, the chat and the routes stay.</summary>
    public static async Task<Contact> ContactsUnverifyAsync(this IRavenEngine e, string address, CancellationToken ct = default)
        => (await e.CallAsync<ContactResult>(RavenOps.ContactsUnverify, new JsonObject { ["address"] = address }, ct).ConfigureAwait(false)).Contact;

    /// <summary>
    /// contacts.set_looks: keeps each friend's look (<see cref="Contact.Look"/>), null forgets it. With
    /// <paramref name="ifNone"/> a friend who has one keeps it, so two apps on one profile agree.
    /// </summary>
    public static Task<LooksAnswer> ContactsSetLooksAsync(this IRavenEngine e, IEnumerable<(string Address, ushort? Look)> looks, bool ifNone, CancellationToken ct = default)
    {
        var list = new JsonArray();
        foreach ((string address, ushort? look) in looks) list.Add((JsonNode)new JsonObject { ["address"] = address, ["look"] = look });
        return e.CallAsync<LooksAnswer>(RavenOps.ContactsSetLooks, new JsonObject { ["looks"] = list, ["if_none"] = ifNone }, ct);
    }

    /// <summary>Readies the way over Tor to a verified friend before a message goes; <paramref name="why"/> is one of <see cref="WarmReasons"/>.</summary>
    public static Task<WarmAnswer> ContactsWarmAsync(this IRavenEngine e, string address, string why, CancellationToken ct = default)
        => e.CallAsync<WarmAnswer>(RavenOps.ContactsWarm, new JsonObject { ["address"] = address, ["why"] = why }, ct);

    // ---- verification ---------------------------------------------------------------

    /// <summary>
    /// Compares the 10 words a friend read aloud. Returns "match", "typo" or "mismatch"
    /// (<see cref="CheckResults"/>); the friend's words are never returned.
    /// </summary>
    public static async Task<string> VerifyCheckWordsAsync(this IRavenEngine e, string address, IReadOnlyList<string> words, CancellationToken ct = default)
    {
        var list = new JsonArray(words.Select(w => (JsonNode?)JsonValue.Create(w)).ToArray());
        var args = new JsonObject { ["address"] = address, ["words"] = list };
        return (await e.CallAsync<CheckWordsResult>(RavenOps.VerifyCheckWords, args, ct).ConfigureAwait(false)).Result;
    }

    /// <summary>
    /// Compares the old letters-and-digits code a friend with an older Raven read aloud.
    /// Returns "match" or "mismatch" (<see cref="CheckResults"/>); on a match the engine
    /// saves the friend as verified, exactly as with the words.
    /// </summary>
    public static async Task<string> VerifyCheckOldCodeAsync(this IRavenEngine e, string address, string code, CancellationToken ct = default)
    {
        var args = new JsonObject { ["address"] = address, ["code"] = code };
        return (await e.CallAsync<CheckWordsResult>(RavenOps.VerifyCheckOldCode, args, ct).ConfigureAwait(false)).Result;
    }

    /// <summary>Completes a word from Raven's list after 3 letters; null when there is no single word.</summary>
    public static async Task<string?> VerifyWordHintAsync(this IRavenEngine e, string prefix, CancellationToken ct = default)
        => (await e.CallAsync<WordHintResult>(RavenOps.VerifyWordHint, new JsonObject { ["prefix"] = prefix }, ct).ConfigureAwait(false)).Word;

    // ---- messages -------------------------------------------------------------------

    public static async Task<IReadOnlyList<Message>> MessagesHistoryAsync(this IRavenEngine e, string address, string? before, int limit, CancellationToken ct = default)
    {
        var args = new JsonObject { ["address"] = address, ["limit"] = limit };
        if (!string.IsNullOrEmpty(before)) args["before"] = before;
        return (await e.CallAsync<MessagesResult>(RavenOps.MessagesHistory, args, ct).ConfigureAwait(false)).Messages;
    }

    public static async Task<Message> MessagesSendAsync(this IRavenEngine e, string address, string text, CancellationToken ct = default)
        => (await e.CallAsync<MessageResult>(RavenOps.MessagesSend, new JsonObject { ["address"] = address, ["text"] = text }, ct).ConfigureAwait(false)).Message;

    public static async Task<Message> MessagesRetryAsync(this IRavenEngine e, string id, CancellationToken ct = default)
        => (await e.CallAsync<MessageResult>(RavenOps.MessagesRetry, new JsonObject { ["id"] = id }, ct).ConfigureAwait(false)).Message;

    public static async Task<Message> MessagesStopAsync(this IRavenEngine e, string id, CancellationToken ct = default)
        => (await e.CallAsync<MessageResult>(RavenOps.MessagesStop, new JsonObject { ["id"] = id }, ct).ConfigureAwait(false)).Message;

    /// <summary>messages.delete: an ended message of yours (not sent, failed, time ran out) leaves the chat for good.</summary>
    public static async Task MessagesDeleteAsync(this IRavenEngine e, string id, CancellationToken ct = default)
        => await e.CallAsync(RavenOps.MessagesDelete, new JsonObject { ["id"] = id }, ct).ConfigureAwait(false);

    /// <summary>
    /// messages.clear: this computer's messages of the chat go for good. Yours that still wait stay
    /// and are sent, unless <paramref name="includePending"/> stops them first (a waiting photo is
    /// stopped either way).
    /// </summary>
    public static Task<ClearedChat> MessagesClearAsync(this IRavenEngine e, string address, bool includePending, CancellationToken ct = default)
        => e.CallAsync<ClearedChat>(RavenOps.MessagesClear, new JsonObject { ["address"] = address, ["include_pending"] = includePending }, ct);

    /// <summary>chats.delete: cleared, and out of the list until a new message comes; the friend stays.</summary>
    public static Task<ClearedChat> ChatsDeleteAsync(this IRavenEngine e, string address, CancellationToken ct = default)
        => e.CallAsync<ClearedChat>(RavenOps.ChatsDelete, new JsonObject { ["address"] = address }, ct);

    /// <summary>chats.pin: first in the list, or no longer.</summary>
    public static async Task ChatsPinAsync(this IRavenEngine e, string address, bool pinned, CancellationToken ct = default)
        => await e.CallAsync(RavenOps.ChatsPin, new JsonObject { ["address"] = address, ["pinned"] = pinned }, ct).ConfigureAwait(false);

    /// <summary>
    /// messages.mark_read: the friend's chat is read up to <paramref name="upTo"/> (default its
    /// newest message), here and in the terminal app; never moved back. Returns the friend's
    /// unread count afterwards.
    /// </summary>
    public static async Task<int> MessagesMarkReadAsync(this IRavenEngine e, string address, string? upTo = null, CancellationToken ct = default)
    {
        var args = new JsonObject { ["address"] = address };
        if (!string.IsNullOrEmpty(upTo)) args["id"] = upTo;
        return (await e.CallAsync<MarkReadResult>(RavenOps.MessagesMarkRead, args, ct).ConfigureAwait(false)).Unread;
    }

    public static Task<MessageDetails> MessagesDetailsAsync(this IRavenEngine e, string id, CancellationToken ct = default)
        => e.CallAsync<MessageDetails>(RavenOps.MessagesDetails, new JsonObject { ["id"] = id }, ct);

    // ---- node -----------------------------------------------------------------------

    public static Task<NodeStatus> NodeStatusAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<NodeStatus>(RavenOps.NodeStatus, null, ct);

    public static Task<NodeStatus> NodeStartAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<NodeStatus>(RavenOps.NodeStart, null, ct);

    public static Task<NodeStatus> NodeStopAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<NodeStatus>(RavenOps.NodeStop, null, ct);

    // ---- settings -------------------------------------------------------------------

    public static Task<RavenSettings> SettingsGetAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<RavenSettings>(RavenOps.SettingsGet, null, ct);

    /// <summary>
    /// Changes some settings. Only the fields present in <paramref name="partial"/> change;
    /// <c>"keep_chats_days": null</c> means "Always".
    /// </summary>
    public static Task<RavenSettings> SettingsSetAsync(this IRavenEngine e, JsonObject partial, CancellationToken ct = default)
        => e.CallAsync<RavenSettings>(RavenOps.SettingsSet, partial, ct);

    // ---- events and privacy ----------------------------------------------------------

    /// <summary>
    /// events.poll. A group_message event's "message" is a GroupMessage, which the typed
    /// <see cref="RavenEvent.Message"/> (a chat message) can't hold: it is read into
    /// <see cref="RavenEvent.GroupMessage"/> here.
    /// </summary>
    public static async Task<EventsPage> EventsPollAsync(this IRavenEngine e, long afterSeq, CancellationToken ct = default)
    {
        JsonObject result = await e.CallAsync(RavenOps.EventsPoll, new JsonObject { ["after_seq"] = afterSeq }, ct).ConfigureAwait(false);
        try
        {
            EventsPage page = result.Deserialize<EventsPage>(RavenJson.Options) ?? new EventsPage();
            if (result["events"] is JsonArray raw)
            {
                for (int i = 0; i < page.Events.Count && i < raw.Count; i++)
                {
                    RavenEvent ev = page.Events[i];
                    if (ev.Kind != EventKinds.GroupMessage) continue;
                    ev.Message = null; // not a chat message
                    if (raw[i] is JsonObject o && o["message"] is JsonObject m)
                        ev.GroupMessage = m.Deserialize<GroupMessage>(RavenJson.Options);
                }
            }
            return page;
        }
        catch (JsonException ex)
        {
            throw RavenException.Protocol($"{RavenOps.EventsPoll}: result has an unexpected shape ({ex.Message})", ex);
        }
    }

    /// <summary>Whether the privacy actions exist yet (available) and their state.</summary>
    public static Task<PrivacyState> PrivacyStateAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<PrivacyState>(RavenOps.PrivacyState, null, ct);

    /// <summary>NOT_AVAILABLE_YET until the privacy pack lands.</summary>
    public static Task<ProfileState> PrivacyLockAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<ProfileState>(RavenOps.PrivacyLock, null, ct);

    /// <summary>NOT_AVAILABLE_YET until the privacy pack lands.</summary>
    public static Task<ProfileState> PrivacyUnlockAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<ProfileState>(RavenOps.PrivacyUnlock, null, ct);

    /// <summary>Encrypts everything Raven stores on this computer (NOT_AVAILABLE_YET until the privacy pack lands).</summary>
    public static Task<ProfileState> PrivacyEncryptAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<ProfileState>(RavenOps.PrivacyEncrypt, null, ct);

    /// <summary>
    /// Removes Raven's data from this computer; afterwards profile.state is "new"
    /// (NOT_AVAILABLE_YET until the privacy pack lands). The app asks the user to type
    /// "erase" first; the engine checks the same word.
    /// </summary>
    public static async Task PrivacyEraseAsync(this IRavenEngine e, CancellationToken ct = default)
        => await e.CallAsync(RavenOps.PrivacyErase, new JsonObject { ["confirm"] = EraseConfirmation.Word }, ct).ConfigureAwait(false);

    // ---- network (API.md, "Network") --------------------------------------------------

    /// <summary>Every way to reach friends and what the background program does.</summary>
    public static Task<NetworkStatus> NetworkStatusAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<NetworkStatus>(RavenOps.NetworkStatus, null, ct);

    /// <summary>
    /// Changes network settings; <paramref name="partial"/> uses the wire names, e.g.
    /// <c>{"store": false}</c> or <c>{"carry_for_friends": true, "agreed": true}</c>. A held way
    /// turned on is NOT_AVAILABLE_YET; a setting without the person's yes is CONSENT_NEEDED.
    /// </summary>
    public static Task<NetworkSetResult> NetworkSetAsync(this IRavenEngine e, JsonObject partial, CancellationToken ct = default)
        => e.CallAsync<NetworkSetResult>(RavenOps.NetworkSet, partial, ct);

    /// <summary>raven doctor's summary and network rows; router also asks the router (read-only, about 4 s).</summary>
    public static Task<NetworkCheck> NetworkCheckAsync(this IRavenEngine e, bool router = false, CancellationToken ct = default)
        => e.CallAsync<NetworkCheck>(RavenOps.NetworkCheck, new JsonObject { ["router"] = router }, ct);

    public static Task<ContactRoutes> ContactsRoutesAsync(this IRavenEngine e, string address, CancellationToken ct = default)
        => e.CallAsync<ContactRoutes>(RavenOps.ContactsRoutes, new JsonObject { ["address"] = address }, ct);

    /// <summary>
    /// Sets one friend's routes; <paramref name="changes"/> uses the wire names (internet, p2p,
    /// via, clear, custodians, hide_ip).
    /// </summary>
    public static Task<SetRoutesResult> ContactsSetRoutesAsync(this IRavenEngine e, string address, JsonObject changes, CancellationToken ct = default)
    {
        var args = new JsonObject { ["address"] = address };
        foreach (var kv in changes) args[kv.Key] = kv.Value?.DeepClone();
        return e.CallAsync<SetRoutesResult>(RavenOps.ContactsSetRoutes, args, ct);
    }

    public static Task<SecurityStatus> SecurityStatusAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<SecurityStatus>(RavenOps.SecurityStatus, null, ct);

    public static Task<LockState> LockStateAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<LockState>(RavenOps.LockState, null, ct);

    /// <summary>Lock v2: the background program keeps running without its keys.</summary>
    public static Task<LockState> LockNowAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<LockState>(RavenOps.LockNow, null, ct);

    /// <summary>Lock v2's unlock; the passphrase goes only to the background program.</summary>
    public static Task<LockState> LockUnlockAsync(this IRavenEngine e, string? passphrase = null, CancellationToken ct = default)
    {
        var args = new JsonObject();
        if (passphrase is not null) args["passphrase"] = passphrase;
        return e.CallAsync<LockState>(RavenOps.LockUnlock, args, ct);
    }

    /// <summary>raven update status; installing stays in the CLI.</summary>
    public static Task<UpdatesStatus> UpdatesStatusAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<UpdatesStatus>(RavenOps.UpdatesStatus, null, ct);

    // ---- groups (API.md, "Groups") ----------------------------------------------------

    /// <summary>groups.list: available is false in a release build (then no Groups section shows).</summary>
    public static Task<GroupsList> GroupsListAsync(this IRavenEngine e, CancellationToken ct = default)
        => e.CallAsync<GroupsList>(RavenOps.GroupsList, null, ct);

    public static Task<GroupView> GroupsGetAsync(this IRavenEngine e, string group, CancellationToken ct = default)
        => e.CallAsync<GroupView>(RavenOps.GroupsGet, new JsonObject { ["group"] = group }, ct);

    /// <summary>Creates a group with friends (you are its admin).</summary>
    public static Task<GroupView> GroupsCreateAsync(this IRavenEngine e, string name, IReadOnlyList<string> members, CancellationToken ct = default)
        => e.CallAsync<GroupView>(RavenOps.GroupsCreate, new JsonObject { ["name"] = name, ["members"] = Addresses(members) }, ct);

    /// <summary>Adds friends to a group (admin only).</summary>
    public static Task<GroupView> GroupsAddAsync(this IRavenEngine e, string group, IReadOnlyList<string> members, CancellationToken ct = default)
        => e.CallAsync<GroupView>(RavenOps.GroupsAdd, new JsonObject { ["group"] = group, ["members"] = Addresses(members) }, ct);

    /// <summary>Removes one member (admin only).</summary>
    public static Task<GroupView> GroupsRemoveAsync(this IRavenEngine e, string group, string member, CancellationToken ct = default)
        => e.CallAsync<GroupView>(RavenOps.GroupsRemove, new JsonObject { ["group"] = group, ["member"] = member }, ct);

    /// <summary>Leaves a group (not the admin); its history stays on this computer.</summary>
    public static async Task<Group> GroupsLeaveAsync(this IRavenEngine e, string group, CancellationToken ct = default)
        => (await e.CallAsync<GroupResult>(RavenOps.GroupsLeave, new JsonObject { ["group"] = group }, ct).ConfigureAwait(false)).Group;

    /// <summary>The group's messages, oldest first.</summary>
    public static async Task<IReadOnlyList<GroupMessage>> GroupsHistoryAsync(this IRavenEngine e, string group, string? before, int limit, CancellationToken ct = default)
    {
        var args = new JsonObject { ["group"] = group, ["limit"] = limit };
        if (!string.IsNullOrEmpty(before)) args["before"] = before;
        return (await e.CallAsync<GroupMessagesResult>(RavenOps.GroupsHistory, args, ct).ConfigureAwait(false)).Messages;
    }

    /// <summary>Sends one message to the group; it returns at once and each copy goes out by itself.</summary>
    public static Task<GroupSent> GroupsSendAsync(this IRavenEngine e, string group, string text, CancellationToken ct = default)
        => e.CallAsync<GroupSent>(RavenOps.GroupsSend, new JsonObject { ["group"] = group, ["text"] = text }, ct);

    /// <summary>The group counts as read on this computer.</summary>
    public static async Task<int> GroupsMarkReadAsync(this IRavenEngine e, string group, CancellationToken ct = default)
        => (await e.CallAsync<MarkReadResult>(RavenOps.GroupsMarkRead, new JsonObject { ["group"] = group }, ct).ConfigureAwait(false)).Unread;

    /// <summary>groups.clear: as messages.clear, for a group.</summary>
    public static Task<ClearedChat> GroupsClearAsync(this IRavenEngine e, string group, bool includePending, CancellationToken ct = default)
        => e.CallAsync<ClearedChat>(RavenOps.GroupsClear, new JsonObject { ["group"] = group, ["include_pending"] = includePending }, ct);

    /// <summary>chats.delete for a group: you stay a member.</summary>
    public static Task<ClearedChat> GroupChatsDeleteAsync(this IRavenEngine e, string group, CancellationToken ct = default)
        => e.CallAsync<ClearedChat>(RavenOps.ChatsDelete, new JsonObject { ["group"] = group }, ct);

    /// <summary>chats.pin for a group.</summary>
    public static async Task GroupChatsPinAsync(this IRavenEngine e, string group, bool pinned, CancellationToken ct = default)
        => await e.CallAsync(RavenOps.ChatsPin, new JsonObject { ["group"] = group, ["pinned"] = pinned }, ct).ConfigureAwait(false);

    private static JsonArray Addresses(IReadOnlyList<string> members)
        => new(members.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray());

    // ---- photos (API.md, "Photos") ----------------------------------------------------

    /// <summary>attachments.read gives at most this many bytes a piece.</summary>
    public const int ReadPieceMaxBytes = 524_288;
    /// <summary>A photo has at most 1,048,576 bytes.</summary>
    public const int PhotoMaxBytes = 1_048_576;
    /// <summary>A picture has at most 60,000 bytes.</summary>
    public const int PictureMaxBytes = 60_000;
    /// <summary>A preview (a photo's or a picture's) has at most 1,536 bytes.</summary>
    public const int PreviewMaxBytes = 1_536;

    /// <summary>The base64 length of <paramref name="bytes"/> bytes: a longer text is refused before it is decoded.</summary>
    public static int Base64Length(int bytes) => (bytes + 2) / 3 * 4;

    /// <summary>
    /// Base64 from the engine, decoded only when it is no longer than <paramref name="maxBytes"/>
    /// bytes can be; anything else is a protocol error, never a partial result.
    /// </summary>
    internal static byte[] DecodeBase64(string op, string text, int maxBytes)
    {
        if (text.Length > Base64Length(maxBytes))
            throw RavenException.Protocol($"{op}: more than {maxBytes} bytes");
        try
        {
            byte[] bytes = Convert.FromBase64String(text);
            if (bytes.Length > maxBytes) throw RavenException.Protocol($"{op}: more than {maxBytes} bytes");
            return bytes;
        }
        catch (FormatException ex)
        {
            throw RavenException.Protocol($"{op}: the bytes are not base64", ex);
        }
    }

    /// <summary>Whether photos go to this friend; <see cref="AttachmentsCanSend.Why"/> in plain words when not.</summary>
    public static Task<AttachmentsCanSend> AttachmentsCanSendAsync(this IRavenEngine e, string address, CancellationToken ct = default)
        => e.CallAsync<AttachmentsCanSend>(RavenOps.AttachmentsCanSend, new JsonObject { ["address"] = address }, ct);

    /// <summary>A new, empty file in the profile's staging folder; the app writes the photo there.</summary>
    public static async Task<string> AttachmentsStageAsync(this IRavenEngine e, CancellationToken ct = default)
        => (await e.CallAsync<PathResult>(RavenOps.AttachmentsStage, null, ct).ConfigureAwait(false)).Path;

    /// <summary>
    /// Sends the staged photo with its caption (may be empty), its preview and its sides. The row
    /// comes back at once; the staged file is deleted by the engine in every outcome.
    /// </summary>
    public static async Task<Message> AttachmentsSendPhotoAsync(this IRavenEngine e, string address, string stagedPath, string caption,
        string previewB64, int width, int height, CancellationToken ct = default)
    {
        var args = new JsonObject
        {
            ["address"] = address,
            ["path"] = stagedPath,
            ["kind"] = AttachmentKinds.Photo,
            ["mime"] = "image/jpeg",
            ["preview_b64"] = previewB64,
            ["width"] = width,
            ["height"] = height,
        };
        if (!string.IsNullOrEmpty(caption)) args["caption"] = caption;
        return (await e.CallAsync<MessageResult>(RavenOps.AttachmentsSend, args, ct).ConfigureAwait(false)).Message;
    }

    public static async Task<Attachment> AttachmentsGetAsync(this IRavenEngine e, string id, CancellationToken ct = default)
        => (await e.CallAsync<AttachmentResult>(RavenOps.AttachmentsGet, new JsonObject { ["id"] = id }, ct).ConfigureAwait(false)).Attachment;

    /// <summary>One piece of a photo's own bytes, decrypted in memory by the engine: at most <paramref name="length"/> bytes.</summary>
    public static async Task<(byte[] Bytes, bool Eof)> AttachmentsReadAsync(this IRavenEngine e, string id, long offset, int length, CancellationToken ct = default)
    {
        if (length <= 0 || length > ReadPieceMaxBytes) throw new ArgumentOutOfRangeException(nameof(length));
        if (offset < 0) throw new ArgumentOutOfRangeException(nameof(offset));
        var args = new JsonObject { ["id"] = id, ["offset"] = offset, ["length"] = length };
        AttachmentPiece piece = await e.CallAsync<AttachmentPiece>(RavenOps.AttachmentsRead, args, ct).ConfigureAwait(false);
        return (DecodeBase64(RavenOps.AttachmentsRead, piece.BytesB64, length), piece.Eof);
    }

    /// <summary>
    /// A photo's bytes, whole, read piece by piece: at most <paramref name="maxBytes"/> (a protocol
    /// error past that, before more is read). The caller checks them (CheckedJpeg) before any decoder.
    /// </summary>
    public static async Task<byte[]> AttachmentsReadAllAsync(this IRavenEngine e, string id, int maxBytes = PhotoMaxBytes, CancellationToken ct = default)
    {
        using var all = new MemoryStream();
        while (true)
        {
            int want = (int)Math.Min(ReadPieceMaxBytes, maxBytes - all.Length + 1);
            (byte[] bytes, bool eof) = await e.AttachmentsReadAsync(id, all.Length, want, ct).ConfigureAwait(false);
            all.Write(bytes, 0, bytes.Length);
            if (all.Length > maxBytes) throw RavenException.Protocol($"{RavenOps.AttachmentsRead}: more than {maxBytes} bytes");
            if (eof) return all.ToArray();
            if (bytes.Length == 0) throw RavenException.Protocol($"{RavenOps.AttachmentsRead}: an empty piece before the end");
        }
    }

    /// <summary>Asks for a friend's attachment that is not all here (photos come by themselves).</summary>
    public static Task AttachmentsDownloadAsync(this IRavenEngine e, string id, CancellationToken ct = default)
        => e.CallAsync(RavenOps.AttachmentsDownload, new JsonObject { ["id"] = id }, ct);

    /// <summary>Yours: stops sending it. A friend's: no longer asked for.</summary>
    public static Task AttachmentsCancelAsync(this IRavenEngine e, string id, CancellationToken ct = default)
        => e.CallAsync(RavenOps.AttachmentsCancel, new JsonObject { ["id"] = id }, ct);

    // ---- profile pictures (API.md, "Your picture") ------------------------------------

    public static async Task<PictureMine> PictureMineAsync(this IRavenEngine e, CancellationToken ct = default)
        => (await e.CallAsync<MineResult>(RavenOps.PictureMine, null, ct).ConfigureAwait(false)).Mine;

    /// <summary>Sets your picture: a square baseline JPEG of at most 60,000 bytes and its 32 px preview.</summary>
    public static async Task<PictureMine> PictureSetAsync(this IRavenEngine e, byte[] jpeg, byte[] preview, CancellationToken ct = default)
    {
        var args = new JsonObject { ["jpeg_b64"] = Convert.ToBase64String(jpeg), ["preview_b64"] = Convert.ToBase64String(preview) };
        return (await e.CallAsync<MineResult>(RavenOps.PictureSet, args, ct).ConfigureAwait(false)).Mine;
    }

    /// <summary>Your picture goes; the friends who have it are told. Never refused for the day's count.</summary>
    public static async Task<PictureMine> PictureClearAsync(this IRavenEngine e, CancellationToken ct = default)
        => (await e.CallAsync<MineResult>(RavenOps.PictureClear, null, ct).ConfigureAwait(false)).Mine;

    /// <summary>
    /// A picture's bytes: your own without <paramref name="address"/>, a friend's only while they
    /// are verified; its small preview with <paramref name="preview"/>. Refused before decoding
    /// when longer than a picture (or a preview) can be. The caller checks them (CheckedJpeg).
    /// </summary>
    public static async Task<byte[]> PictureReadAsync(this IRavenEngine e, string? address, bool preview = false, CancellationToken ct = default)
    {
        var args = new JsonObject();
        if (address is not null) args["address"] = address;
        if (preview) args["preview"] = true;
        JpegResult result = await e.CallAsync<JpegResult>(RavenOps.PictureRead, args, ct).ConfigureAwait(false);
        return DecodeBase64(RavenOps.PictureRead, result.JpegB64, preview ? PreviewMaxBytes : PictureMaxBytes);
    }

    // ---- result wrappers --------------------------------------------------------------

    private sealed class GroupResult
    {
        [JsonPropertyName("group")] public Group Group { get; set; } = new();
    }

    private sealed class GroupMessagesResult
    {
        [JsonPropertyName("messages")] public List<GroupMessage> Messages { get; set; } = new();
    }

    private sealed class ContactsResult
    {
        [JsonPropertyName("contacts")] public List<Contact> Contacts { get; set; } = new();
    }

    private sealed class ContactResult
    {
        [JsonPropertyName("contact")] public Contact Contact { get; set; } = new();
    }

    private sealed class MessagesResult
    {
        [JsonPropertyName("messages")] public List<Message> Messages { get; set; } = new();
    }

    private sealed class MessageResult
    {
        [JsonPropertyName("message")] public Message Message { get; set; } = new();
    }

    private sealed class MarkReadResult
    {
        [JsonPropertyName("unread")] public int Unread { get; set; }
    }

    private sealed class CheckWordsResult
    {
        [JsonPropertyName("result")] public string Result { get; set; } = "";
    }

    private sealed class WordHintResult
    {
        [JsonPropertyName("word")] public string? Word { get; set; }
    }

    private sealed class PathResult
    {
        [JsonPropertyName("path")] public string Path { get; set; } = "";
    }

    private sealed class AttachmentResult
    {
        [JsonPropertyName("attachment")] public Attachment Attachment { get; set; } = new();
    }

    private sealed class MineResult
    {
        [JsonPropertyName("mine")] public PictureMine Mine { get; set; } = new();
    }

    private sealed class JpegResult
    {
        [JsonPropertyName("jpeg_b64")] public string JpegB64 { get; set; } = "";
    }
}
