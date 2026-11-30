using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Raven.Windows.Core.Media;
using Raven.Windows.Core.Text;
using Raven.Windows.Core.ViewModels;
using Raven.Windows.Dialogs;
using Raven.Windows.Helpers;
using Raven.Windows.Services;
using FileOpenPicker = Windows.Storage.Pickers.FileOpenPicker;
using PickerLocationId = Windows.Storage.Pickers.PickerLocationId;
using PickerViewMode = Windows.Storage.Pickers.PickerViewMode;
using StorageFile = Windows.Storage.StorageFile;
using VirtualKey = Windows.System.VirtualKey;
using WinSize = Windows.Foundation.Size;

namespace Raven.Windows.Controls;

/// <summary>
/// Settings, General, Your picture (the Linux app's YourPicture card), bound to
/// RavenSession.Picture (YourPictureViewModel): your avatar large, what a picture is and who sees
/// it, Choose photo (resting at the day's limit, which a line then says) and Remove picture, asked
/// first in the card ("Remove your picture?", Cancel and Remove picture; Escape is Cancel), how many
/// friends have it, and why the last change did not happen. A line that comes or changes is said.
/// Hidden where the engine has no pictures. Choose photo opens Windows' open dialog, then Move and
/// zoom (<see cref="ChooseAsync"/>). The page draws a new card each time it draws General; the old
/// one is detached.
/// </summary>
internal sealed class YourPictureCard
{
    private const double AvatarSize = 64;
    private const double ButtonSpacing = 8;

    /// <summary>Choose photo is under way (the open dialog, the photo made ready, Move and zoom): one at a time.</summary>
    private static bool _choosing;

    private readonly RavenSession _session;
    private readonly YourPictureViewModel _vm;
    private readonly Avatar _avatar = new(AvatarSize, withDot: false);
    private readonly Grid _avatarHost;
    private readonly ProgressRing _spinner;
    private readonly StackPanel _texts;
    private readonly StackPanel _buttons;
    private readonly Button _choose;
    private readonly Button _remove;
    private readonly StackPanel _question;
    private readonly Button _keep;
    private readonly TextBlock _haveIt;
    private readonly TextBlock _limit;
    private readonly TextBlock _problem;
    /// <summary>The question was shown and the keyboard went to its Cancel.</summary>
    private bool _asked;

    public YourPictureCard(RavenSession session)
    {
        _session = session;
        _vm = session.Picture;
        var items = new StackPanel();
        Root = new Border { Style = Ui.Style("RavenGroupStyle"), Child = items };

        // Your avatar large (the spinner over it while a picture is made ready or set), the title,
        // what a picture is, and the two buttons.
        var top = new Grid { Padding = new Thickness(16, 13, 16, 13), ColumnSpacing = 16 };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _avatar.SetYou(Loc.Get("you.title"));
        _spinner = new ProgressRing
        {
            Width = 32,
            Height = 32,
            IsActive = false,
            Visibility = Visibility.Collapsed,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetAccessibilityView(_spinner, AccessibilityView.Raw);
        _avatarHost = new Grid { Width = AvatarSize, Height = AvatarSize, VerticalAlignment = VerticalAlignment.Top };
        _avatarHost.Children.Add(_avatar.Root);
        _avatarHost.Children.Add(_spinner);
        top.Children.Add(_avatarHost);

        _texts = new StackPanel { Spacing = 3 };
        Grid.SetColumn(_texts, 1);
        TextBlock title = Ui.Text(_vm.Title, "RavenLabelWrapTextStyle");
        title.FontWeight = FontWeights.Medium;
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level2);
        _texts.Children.Add(title);
        _texts.Children.Add(Ui.Text(_vm.Explain, "RavenCaptionTextStyle"));
        _choose = new Button { Content = _vm.ChooseText };
        AutomationProperties.SetName(_choose, _vm.ChooseText);
        _remove = new Button { Content = _vm.RemoveText };
        AutomationProperties.SetName(_remove, _vm.RemoveText);
        _buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = ButtonSpacing, Margin = new Thickness(0, 8, 0, 0) };
        _buttons.Children.Add(_choose);
        _buttons.Children.Add(_remove);
        _texts.Children.Add(_buttons);
        // Side by side while they fit, one under the other when they do not (large text, a narrow window).
        _texts.SizeChanged += (_, e) => FitButtons(e.NewSize.Width);
        top.Children.Add(_texts);
        items.Children.Add(top);

        // The question is a group named by its title, and Cancel (where the keyboard goes as it
        // opens) carries the question as its help text: Narrator says it.
        _question = new StackPanel { Padding = new Thickness(16, 13, 16, 13), Spacing = 3, Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(_question, _vm.RemoveTitle);
        TextBlock ask = Ui.Text(_vm.RemoveTitle, "RavenLabelWrapTextStyle");
        ask.FontWeight = FontWeights.Medium;
        _question.Children.Add(ask);
        _question.Children.Add(Ui.Text(_vm.RemoveBody, "RavenCaptionTextStyle"));
        _keep = new Button { Content = _vm.KeepText };
        AutomationProperties.SetName(_keep, _vm.KeepText);
        AutomationProperties.SetHelpText(_keep, _vm.RemoveTitle + " " + _vm.RemoveBody);
        var go = new Button { Content = Ui.Text(_vm.RemoveText, "RavenDangerButtonTextStyle") };
        AutomationProperties.SetName(go, _vm.RemoveText);
        var answers = new StackPanel { Orientation = Orientation.Horizontal, Spacing = ButtonSpacing, Margin = new Thickness(0, 8, 0, 0) };
        answers.Children.Add(_keep);
        answers.Children.Add(go);
        _question.Children.Add(answers);
        items.Children.Add(_question);

        // A line that comes or changes is said (the problem at once).
        _haveIt = Note("RavenCaptionTextStyle", AutomationLiveSetting.Polite);
        _limit = Note("RavenCaptionWarningTextStyle", AutomationLiveSetting.Polite);
        _problem = Note("RavenSmallDangerTextStyle", AutomationLiveSetting.Assertive);
        _problem.TextWrapping = TextWrapping.Wrap;
        _problem.TextTrimming = TextTrimming.None;
        items.Children.Add(_haveIt);
        items.Children.Add(_limit);
        items.Children.Add(_problem);

        _choose.Click += (_, _) =>
        {
            if (Root.XamlRoot is XamlRoot root) _ = ChooseAsync(_session, root);
        };
        _remove.Click += (_, _) => _vm.AskRemove();
        _keep.Click += (_, _) =>
        {
            _vm.KeepPicture();
            FocusLater(_remove);
        };
        // An async handler that throws would end the app: all of it is inside the catch.
        go.Click += async (_, _) =>
        {
            try
            {
                await _vm.RemoveAsync();
                // After a removal the keyboard goes back to Choose photo.
                FocusLater(_choose);
            }
            catch (Exception ex)
            {
                // A lock: the Locked screen shows (the card knows nothing any more).
                Debug.WriteLine("Raven: picture.clear: " + ex.Message);
            }
        };
        _question.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Escape || !_vm.Asking) return;
            _vm.KeepPicture();
            FocusLater(_remove);
            e.Handled = true;
        };

        _vm.Changed += Update;
        // A lock (or an erase) ends this window's pages: the card lets go of the session.
        session.Media.Dropped += Detach;
        session.Avatars.ShowMine(_avatar);
        Update();
    }

    public Border Root { get; }

    /// <summary>The card left the page (another section, General drawn again, or a lock): it follows nothing any more.</summary>
    public void Detach()
    {
        _vm.Changed -= Update;
        _session.Media.Dropped -= Detach;
        _session.Avatars.Forget(_avatar);
    }

    private TextBlock Note(string style, AutomationLiveSetting live)
    {
        TextBlock note = Ui.Text(string.Empty, style);
        note.Margin = new Thickness(16, 0, 16, 13);
        note.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(note, live);
        return note;
    }

    /// <summary>The card shows what the view model says now.</summary>
    private void Update()
    {
        Root.Visibility = _vm.CardVisible ? Visibility.Visible : Visibility.Collapsed;
        if (!_vm.CardVisible) return;
        bool busy = _vm.Busy;
        bool asking = _vm.QuestionVisible;
        _spinner.IsActive = busy;
        _spinner.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        // Narrator hears that a picture is set; else the avatar is only its letter.
        if (_vm.AvatarName.Length > 0)
        {
            AutomationProperties.SetAccessibilityView(_avatarHost, AccessibilityView.Content);
            AutomationProperties.SetName(_avatarHost, _vm.AvatarName);
        }
        else
        {
            AutomationProperties.SetAccessibilityView(_avatarHost, AccessibilityView.Raw);
        }
        _choose.IsEnabled = _vm.ChooseEnabled;
        AutomationProperties.SetHelpText(_choose, _vm.ChooseDescription);
        // While it asks, the question's Remove picture is the only one.
        _remove.Visibility = _vm.RemoveVisible && !asking ? Visibility.Visible : Visibility.Collapsed;
        _remove.IsEnabled = _vm.RemoveEnabled;
        _question.Visibility = asking ? Visibility.Visible : Visibility.Collapsed;
        if (asking && !_asked)
        {
            _asked = true;
            FocusLater(_keep);
        }
        if (!asking) _asked = false;
        Say(_haveIt, _vm.HaveItLine);
        Say(_limit, _vm.LimitLine);
        Say(_problem, _vm.Problem);
        FitButtons(_texts.ActualWidth);
    }

    /// <summary>A line shows its text, and is said when it came or changed; no text: no line.</summary>
    private static void Say(TextBlock line, string? text)
    {
        text ??= string.Empty;
        line.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (line.Text == text) return;
        line.Text = text;
        if (text.Length == 0) return;
        try
        {
            AutomationPeer? peer = FrameworkElementAutomationPeer.FromElement(line) ?? FrameworkElementAutomationPeer.CreatePeerForElement(line);
            peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
        catch (Exception)
        {
            // Narrator still reads the line when it gets there.
        }
    }

    /// <summary>The keyboard goes to <paramref name="target"/> once it is laid out (it may have just come).</summary>
    private void FocusLater(Control target)
        => Root.DispatcherQueue.TryEnqueue(() =>
        {
            if (target.Visibility == Visibility.Visible && target.IsEnabled) target.Focus(FocusState.Programmatic);
        });

    private void FitButtons(double width)
    {
        if (width <= 0) return;
        double need = 0;
        foreach (UIElement child in _buttons.Children)
        {
            if (child.Visibility != Visibility.Visible) continue;
            child.Measure(new WinSize(double.PositiveInfinity, double.PositiveInfinity));
            need += child.DesiredSize.Width + (need > 0 ? ButtonSpacing : 0);
        }
        Orientation wanted = need > width ? Orientation.Vertical : Orientation.Horizontal;
        if (_buttons.Orientation != wanted) _buttons.Orientation = wanted;
    }

    // ------------------------------------------------------------------ Choose photo

    /// <summary>
    /// Choose photo (the Linux app's choose and crop_from): Windows' open dialog for one picture of
    /// this computer; a file elsewhere (no path, a network place) is a link and is never fetched. It
    /// is counted from its header before any decoder sees it (CheckedImage: 100 MiB, 120,000,000
    /// pixels), decoded once by the decoder of its kind, upright, at most 2,048 px on its long side,
    /// on white where it was clear, and then stands under Move and zoom's round window. Nothing is
    /// set before Use this picture. One it could not read: "Raven could not use this picture." A
    /// lock at any step keeps nothing.
    /// </summary>
    private static async Task ChooseAsync(RavenSession session, XamlRoot root)
    {
        YourPictureViewModel vm = session.Picture;
        if (_choosing || App.Current?.Main is not Window owner || !vm.BeginChoosing()) return;
        _choosing = true;
        try
        {
            long generation = session.Media.Generation;
            var picker = new FileOpenPicker
            {
                ViewMode = PickerViewMode.Thumbnail,
                SuggestedStartLocation = PickerLocationId.PicturesLibrary,
            };
            foreach (string type in PhotoRules.SendTypes) picker.FileTypeFilter.Add(type);
            StorageFile? file;
            try
            {
                WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(owner));
                file = await picker.PickSingleFileAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Raven: the open dialog: " + ex.Message);
                return;
            }
            if (file is null || !session.Media.StillCurrent(generation)) return; // nothing chosen, or locked meanwhile
            long epoch = vm.BeginPreparing();
            Pixels.CropPhoto? photo = null;
            try
            {
                // A file on this computer only: a link is never fetched.
                CheckedImage? image = PhotoRules.LocalFile(file.Path) ? await Pixels.ReadFileAsync(file.Path) : null;
                if (image is not null && session.Media.StillCurrent(generation))
                {
                    using Pixels.Upright? upright = await Pixels.UprightAsync(image, PictureRules.WorkSide);
                    if (upright is not null && session.Media.StillCurrent(generation)) photo = await upright.StandAsync();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Raven: a photo for your picture could not be made ready: " + ex.Message);
            }
            using (photo)
            {
                // Locked meanwhile (nothing shows), unreadable (the card says so), or no picture can
                // be set any more today.
                if (!session.Media.StillCurrent(generation) || !vm.Prepared(epoch, photo is not null) || photo is null) return;
                var dialog = new MoveAndZoomDialog(session, photo, vm.WillBeSeenLine, generation, epoch);
                await Ui.ShowDialogAsync(dialog, root);
            }
        }
        finally
        {
            _choosing = false;
        }
    }
}
