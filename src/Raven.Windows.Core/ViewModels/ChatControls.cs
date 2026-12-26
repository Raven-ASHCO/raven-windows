using System;
using System.Threading.Tasks;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Presentation;

namespace Raven.Windows.Core.ViewModels;

/// <summary>
/// The calls behind a chat's menu (API.md, "Chat controls"). All of it is local to this computer:
/// the other person is never told. The app asked first where <see cref="ChatQuestion"/> has a question.
/// </summary>
public sealed class ChatControls
{
    private readonly IRavenEngine _engine;

    public ChatControls(IRavenEngine engine) => _engine = engine;

    /// <summary>Does it for a friend. An action that only opens a window is not the engine's.</summary>
    public async Task FriendAsync(ChatAction action, string address)
    {
        switch (action)
        {
            case ChatAction.Pin:
            case ChatAction.Unpin:
                await _engine.ChatsPinAsync(address, action == ChatAction.Pin);
                break;
            case ChatAction.Clear:
                // What still waits to be sent stays and goes out (the question says so).
                await _engine.MessagesClearAsync(address, includePending: false);
                break;
            case ChatAction.Delete:
                // chats.delete alone would leave waiting messages on their way, out of sight.
                await _engine.MessagesClearAsync(address, includePending: true);
                await _engine.ChatsDeleteAsync(address);
                break;
            case ChatAction.Unverify:
                await _engine.ContactsUnverifyAsync(address);
                break;
            case ChatAction.Block:
                await _engine.ContactsBlockAsync(address);
                break;
            case ChatAction.Unblock:
                await _engine.ContactsUnblockAsync(address);
                break;
            case ChatAction.Remove:
                // contacts.remove keeps the history (it would come back with the friend): the chat goes first.
                await _engine.MessagesClearAsync(address, includePending: true);
                await _engine.ContactsRemoveAsync(address);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, "not a call of the engine for a friend");
        }
    }

    /// <summary>Does it for a group. You stay a member whatever is chosen here.</summary>
    public async Task GroupAsync(ChatAction action, string group)
    {
        switch (action)
        {
            case ChatAction.Pin:
            case ChatAction.Unpin:
                await _engine.GroupChatsPinAsync(group, action == ChatAction.Pin);
                break;
            case ChatAction.Clear:
                await _engine.GroupsClearAsync(group, includePending: false);
                break;
            case ChatAction.Delete:
                await _engine.GroupsClearAsync(group, includePending: true);
                await _engine.GroupChatsDeleteAsync(group);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(action), action, "not a call of the engine for a group");
        }
    }
}
