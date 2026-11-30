using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Media;
using Raven.Windows.Core.Text;
using Raven.Windows.Helpers;
using Raven.Windows.Services;
using WinPoint = Windows.Foundation.Point;

namespace Raven.Windows.Dialogs;

/// <summary>
/// The send sheet: "Photo for {name}", the photo as it will go (made ready already: upright, a
/// JPEG drawn anew that passes every Raven's check, within the friend's limit), a caption box and
/// Send. Nothing goes before Send. The caption's words take the direction of what is typed; a
/// file dropped on the box never becomes its path in words (the box takes no drop). It comes in
/// with a motion of its own (Motion.Settle); with reduced motion it is simply there. A lock
/// closes it (Ui.CloseAll), and nothing is sent after a lock.
/// </summary>
internal sealed class PhotoSendDialog : ContentDialog
{
    /// <summary>The photo's room in the sheet, in points.</summary>
    private const int SheetWidth = 360;
    private const int SheetHeight = 280;

    private readonly RavenSession _session;
    private readonly string _address;
    private readonly CheckedJpeg _photo;
    private readonly CheckedJpeg _preview;
    private readonly long _generation;
    private readonly Image _image = new() { Stretch = Stretch.Uniform, Opacity = 0 };
    private readonly RotateTransform _turn = new();
    private readonly TextBox _caption;
    private readonly InfoBar _error;
    /// <summary>The sheet closed (Send, Cancel, Escape or a lock): a photo still being decoded is not shown.</summary>
    private bool _closed;

    public PhotoSendDialog(RavenSession session, string address, string name, CheckedJpeg photo, CheckedJpeg preview, long generation)
    {
        _session = session;
        _address = address;
        _photo = photo;
        _preview = preview;
        _generation = generation;
        string title = WindowsText.Format("windows.photo.for", ("name", name));
        Title = title;

        (int width, int height) = PhotoRules.ViewerSize(photo.Shape.Width, photo.Shape.Height, SheetWidth, SheetHeight);
        _image.Width = width;
        _image.Height = height;
        _image.HorizontalAlignment = HorizontalAlignment.Center;
        _image.RenderTransform = _turn;
        _image.RenderTransformOrigin = new WinPoint(0.5, 0.5);
        AutomationProperties.SetName(_image, title);

        string captionText = WindowsText.Get("windows.photo.caption");
        _caption = new TextBox
        {
            PlaceholderText = captionText,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 120,
            // The direction of what is typed, and its side with it (right to left words start and
            // sit on the right): both follow the one content, and nothing sets a side.
            TextReadingOrder = TextReadingOrder.DetectFromContent,
            TextAlignment = TextAlignment.DetectFromContent,
            // A dropped file never becomes its path in the caption.
            AllowDrop = false,
        };
        AutomationProperties.SetName(_caption, captionText);
        _error = new InfoBar { IsClosable = false, IsOpen = false };

        var panel = new StackPanel { Spacing = 12, MinWidth = SheetWidth };
        panel.Children.Add(_image);
        panel.Children.Add(_caption);
        panel.Children.Add(_error);
        Content = panel;
        PrimaryButtonText = Loc.Get("home.send");
        CloseButtonText = Loc.Get("common.cancel");
        DefaultButton = ContentDialogButton.Primary;
        Opened += (_, _) =>
        {
            _caption.Focus(FocusState.Programmatic);
            _ = ShowPhotoAsync();
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _image.Source = null; // its pixels go with it
        };
        // An async handler that throws would end the app: all of it is inside the catch.
        PrimaryButtonClick += async (_, args) =>
        {
            try
            {
                ContentDialogButtonClickDeferral deferral = args.GetDeferral();
                try
                {
                    args.Cancel = !await SendAsync();
                }
                finally
                {
                    deferral.Complete();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Raven: the send sheet: " + ex.Message);
            }
        };
    }

    /// <summary>The new row, once the engine took the photo; null when nothing was sent.</summary>
    public Message? Sent { get; private set; }

    /// <summary>The photo as it will go, decoded by the JPEG decoder at the sheet's size; it settles in.</summary>
    private async Task ShowPhotoAsync()
    {
        (int width, int height) = PhotoRules.DecodeSize(_photo.Shape.Width, _photo.Shape.Height,
            (int)_image.Width, (int)_image.Height, Pixels.Scale(XamlRoot));
        Pixels.Shown? shown = await Pixels.JpegAsync(_photo, width, height);
        if (shown is null || _closed || !_session.Media.StillCurrent(_generation)) return;
        _image.Source = shown.Source;
        Motion.Settle(_image, _turn);
    }

    private async Task<bool> SendAsync()
    {
        // Nothing goes after a lock (the sheet closes too).
        if (!_session.Media.StillCurrent(_generation)) return true;
        IsPrimaryButtonEnabled = false;
        try
        {
            Sent = await PhotoSender.SendAsync(_session.Engine, _address, _photo, _preview, _caption.Text);
            return true;
        }
        catch (Exception ex)
        {
            Ui.ShowError(_error, ex);
            return false;
        }
        finally
        {
            IsPrimaryButtonEnabled = true;
        }
    }
}
