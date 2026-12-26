using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Raven.Windows.Core.Presentation;
using Raven.Windows.Core.Text;
using Raven.Windows.Helpers;

namespace Raven.Windows.Dialogs;

/// <summary>
/// The question before a chat is cleared or deleted, a verification removed, or a friend blocked or
/// removed (<see cref="ChatQuestion"/>). Enter and Escape are Cancel; a lock closes it, and nothing is done.
/// </summary>
internal static class ChatQuestionDialog
{
    /// <summary>True when the person chose to do it.</summary>
    public static async Task<bool> AskAsync(ChatQuestion question, XamlRoot root)
    {
        var body = Ui.Text(question.Body);
        body.MaxWidth = 460;
        var dialog = new ContentDialog
        {
            Title = question.Title,
            Content = body,
            PrimaryButtonText = question.Button,
            CloseButtonText = Loc.Get("common.cancel"),
            DefaultButton = ContentDialogButton.Close,
        };
        return await Ui.ShowDialogAsync(dialog, root) == ContentDialogResult.Primary;
    }
}
