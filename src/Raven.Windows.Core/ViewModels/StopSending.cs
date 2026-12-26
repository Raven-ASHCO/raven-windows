using System.Threading.Tasks;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Media;
using Raven.Windows.Core.Text;

namespace Raven.Windows.Core.ViewModels;

/// <summary>Stops a message of yours that has not arrived yet.</summary>
public static class StopSending
{
    /// <summary>
    /// A photo on its way stops with attachments.cancel, which also stops its message when that has
    /// not gone yet; anything else with messages.stop. Returns the message as it is then.
    /// </summary>
    public static async Task<Message> StopAsync(IRavenEngine engine, Message message)
    {
        if (!PhotoRules.CanStop(message)) return await engine.MessagesStopAsync(message.Id);
        await engine.AttachmentsCancelAsync(message.Attachment!.Id);
        return (await engine.MessagesDetailsAsync(message.Id)).Message;
    }
}

/// <summary>The buttons under Message details: what can be done with a message of yours as it stands.</summary>
/// <param name="Again">Try now, or Send again (messages.retry); null: nothing to try.</param>
/// <param name="Stop">Stop trying, or Stop sending for a photo on its way; null: nothing to stop.</param>
public readonly record struct MessageButtons(string? Again, string? Stop)
{
    public static MessageButtons For(Message message) => !message.IsOutgoing ? default : PhotoRules.ShownState(message) switch
    {
        MessageStates.Waiting => new MessageButtons(Loc.Get("message.tryNow"), Loc.Get("message.stopTrying")),
        MessageStates.TimeRanOut or MessageStates.Failed or MessageStates.NotSentMeetFirst => new MessageButtons(Loc.Get("message.sendAgain"), null),
        _ => new MessageButtons(null, PhotoRules.CanStop(message) ? WindowsText.Get("windows.photo.stop") : null),
    };
}
