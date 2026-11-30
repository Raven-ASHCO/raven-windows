using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.ViewModels;
using Raven.Windows.Helpers;

namespace Raven.Windows.Controls;

/// <summary>
/// The photo in a chat bubble: a button the size of the photo's room (PhotoRules.BubbleSize, made
/// smaller to fit a narrow chat), its preview drawn soft (decoded at its own few pixels and shown
/// large) under the photo itself, a progress ring while its bytes move, and its caption under it.
/// The caption takes the direction of its text once (PhotoBubbleViewModel.CaptionRightToLeft) and
/// never a forced alignment, so right to left words start on the right. Narrator hears the row on
/// the button (PhotoBubbleViewModel.Spoken); the parts inside are hidden from it.
/// <para>
/// It shows only images the memory holds (MediaKeeper): each one is named by its memory key, so
/// whatever the memory lets go of goes from the bubble too (<see cref="LetGo"/>).
/// </para>
/// </summary>
public sealed class PhotoBubble
{
    private const double Radius = 12;

    private readonly ImageBrush _softBrush = new() { Stretch = Stretch.UniformToFill };
    private readonly ImageBrush _sharpBrush = new() { Stretch = Stretch.UniformToFill };
    private readonly Border _soft;
    private readonly Border _sharp;
    private readonly Grid _frame;
    private readonly ProgressRing _ring;
    private readonly TextBlock _caption;
    private string? _softKey;
    private string? _sharpKey;

    public PhotoBubble(bool outgoing)
    {
        var plain = new Border { CornerRadius = new CornerRadius(Radius), Background = (Brush)Ui.Resource("RavenSurfaceMutedBrush")! };
        _soft = new Border { CornerRadius = new CornerRadius(Radius), Background = _softBrush, Opacity = 0 };
        _sharp = new Border { CornerRadius = new CornerRadius(Radius), Background = _sharpBrush, Opacity = 0 };
        _ring = new ProgressRing
        {
            Width = 36,
            Height = 36,
            Minimum = 0,
            Maximum = 100,
            IsActive = false,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        _frame = new Grid();
        _frame.Children.Add(plain);
        _frame.Children.Add(_soft);
        _frame.Children.Add(_sharp);
        _frame.Children.Add(_ring);
        AutomationProperties.SetAccessibilityView(_frame, AccessibilityView.Raw);

        Button = new Button
        {
            Style = Ui.Style("RavenRowButtonStyle"),
            Content = _frame,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(Radius),
            HorizontalAlignment = outgoing ? HorizontalAlignment.Right : HorizontalAlignment.Left,
        };

        _caption = Ui.Text(string.Empty, outgoing ? "RavenBubbleOutTextStyle" : "RavenBubbleInTextStyle");
        _caption.Margin = new Thickness(8, 6, 8, 2);
        // The button says the caption already (Spoken).
        AutomationProperties.SetAccessibilityView(_caption, AccessibilityView.Raw);

        Root = new StackPanel { Spacing = 0 };
        Root.Children.Add(Button);
        Root.Children.Add(_caption);
    }

    /// <summary>The bubble's content: the photo's button and the caption.</summary>
    public StackPanel Root { get; }

    /// <summary>Opens the photo when it can be read; asks for one only offered again.</summary>
    public Button Button { get; }

    /// <summary>The room the photo takes now, in points.</summary>
    public (int Width, int Height) Room => ((int)_frame.Width, (int)_frame.Height);

    /// <summary>The bubble shows the photo kept under <paramref name="key"/>.</summary>
    public bool Shows(string key) => _sharpKey == key;

    /// <summary>The bubble shows a preview.</summary>
    public bool HasPreview => _softKey is not null;

    /// <summary>The row's room, caption, progress and what a screen reader hears.</summary>
    public void Render(PhotoBubbleViewModel vm, double width, double height, string help)
    {
        _frame.Width = width;
        _frame.Height = height;
        Root.Width = width;
        string caption = vm.Caption;
        _caption.Text = caption;
        _caption.Visibility = caption.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        // The direction once, from the caption's first letter; the alignment follows it by itself.
        _caption.FlowDirection = vm.CaptionRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

        bool moving = vm.IsMoving;
        bool counted = moving && vm.Attachment is { State: not AttachmentStates.Offered, Bytes: > 0 };
        _ring.Visibility = moving ? Visibility.Visible : Visibility.Collapsed;
        _ring.IsActive = moving;
        _ring.IsIndeterminate = moving && !counted;
        if (counted) _ring.Value = vm.Progress * 100.0;

        AutomationProperties.SetName(Button, vm.Spoken);
        AutomationProperties.SetHelpText(Button, help);
        ToolTipService.SetToolTip(Button, help.Length == 0 ? null : help);
    }

    /// <summary>The caption's text style follows the bubble's (a message of yours that waits is an outline).</summary>
    public void SetTextStyle(string styleKey) => _caption.Style = Ui.Style(styleKey);

    /// <summary>The preview, drawn soft until the photo is there.</summary>
    public void SetPreview(string key, ImageSource image)
    {
        _softKey = key;
        _softBrush.ImageSource = image;
        _soft.Opacity = 1;
    }

    /// <summary>The photo itself, over its preview.</summary>
    public void SetPhoto(string key, ImageSource image)
    {
        _sharpKey = key;
        _sharpBrush.ImageSource = image;
        _sharp.Opacity = 1;
    }

    /// <summary>The memory let go of these keys: the bubble lets go of them too.</summary>
    public void LetGo(IReadOnlySet<string> keys)
    {
        if (_sharpKey is not null && keys.Contains(_sharpKey)) ClearPhoto();
        if (_softKey is not null && keys.Contains(_softKey)) ClearPreview();
    }

    /// <summary>Out of sight, a lock, or words in the photo's place: the bubble holds no image.</summary>
    public void Clear()
    {
        ClearPhoto();
        ClearPreview();
    }

    private void ClearPhoto()
    {
        _sharpKey = null;
        _sharpBrush.ImageSource = null;
        _sharp.Opacity = 0;
    }

    private void ClearPreview()
    {
        _softKey = null;
        _softBrush.ImageSource = null;
        _soft.Opacity = 0;
    }
}
