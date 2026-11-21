using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Raven.Windows.Core.Licences;
using Raven.Windows.Core.Text;
using Raven.Windows.Helpers;

namespace Raven.Windows.Dialogs;

/// <summary>
/// The texts of one piece of Settings &gt; About &gt; Open source licences, word for word, in a
/// sheet: its licence, where its source is, what the list says beside it, then each text, in a
/// scroll of its own. The texts can be selected and copied.
/// </summary>
public sealed class LicenceTextsDialog : ContentDialog
{
    /// <summary>The height of the texts' scroll: the sheet fits the smallest window the app is made for (tokens.json minWindow).</summary>
    private const double TextHeight = 300;

    /// <summary>A licence text is about 80 characters wide: wider than a ContentDialog's own 548.</summary>
    private const double TextWidth = 640;

    public LicenceTextsDialog(LicenceSheet sheet)
    {
        Title = sheet.Title;
        Resources["ContentDialogMaxWidth"] = TextWidth + 80;

        var panel = new StackPanel { Spacing = 6, MaxWidth = TextWidth };
        if (sheet.Licence.Length > 0) panel.Children.Add(Ui.Text(sheet.Licence, "RavenSecondaryTextStyle"));
        if (sheet.Source.Length > 0)
        {
            TextBlock source = Ui.Text(sheet.Source, "RavenCaptionTextStyle");
            source.IsTextSelectionEnabled = true;
            panel.Children.Add(source);
        }
        if (sheet.Note is string note) panel.Children.Add(Ui.Text(note, "RavenCaptionPrimaryTextStyle"));

        var texts = new StackPanel { Spacing = 12 };
        foreach (string text in sheet.Texts)
        {
            // One text in blocks of lines (LicenceSheet.Blocks), one under the other.
            var blocks = new StackPanel();
            foreach (string block in LicenceSheet.Blocks(text))
            {
                TextBlock t = Ui.Text(block, "RavenMonoTextStyle");
                t.IsTextSelectionEnabled = true;
                blocks.Children.Add(t);
            }
            texts.Children.Add(blocks);
        }
        panel.Children.Add(new ScrollViewer
        {
            Content = texts,
            Height = TextHeight,
            Margin = new Thickness(0, 6, 0, 0),
            Padding = new Thickness(0, 0, 14, 0),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        });

        Content = panel;
        CloseButtonText = Loc.Get("common.close");
        DefaultButton = ContentDialogButton.Close;
    }
}
