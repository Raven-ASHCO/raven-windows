using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Raven.Windows.Core.Media;
using Raven.Windows.Core.Text;
using Raven.Windows.Helpers;
using Raven.Windows.Services;
using VirtualKey = Windows.System.VirtualKey;
using WinPoint = Windows.Foundation.Point;
using WinRect = Windows.Foundation.Rect;

namespace Raven.Windows.Dialogs;

/// <summary>
/// Move and zoom (the iPhone's, the Mac's and the Linux app's): the photo chosen for your picture
/// under a round window. Drag it to move it, the wheel or the Zoom slider to look closer; with the
/// keyboard the arrow keys move it 10 points and plus and minus look closer and wider (a line under
/// the slider says so, and a ring shows round the photo while it has the keyboard), and the slider
/// moves 5 percent a key, 25 a page. It never leaves any of the window uncovered (PictureCrop).
/// Nothing is set before Use this picture: it cuts the square under the window and draws your
/// picture anew from its pixels (Pixels.PictureAsync), then picture.set, and closes; Cancel or
/// Escape puts the photo away, never while the picture is being set. The line under the window says
/// who will see it. It opens with a motion of its own, the iris (Motion.Iris); with reduced motion
/// the window is open at once. A lock closes it (Ui.CloseAll), and nothing is set after one.
/// </summary>
internal sealed partial class MoveAndZoomDialog : ContentDialog
{
    /// <summary>The square the photo is shown in (the window and the room round it), and the window's radius, in points.</summary>
    private const double Frame = PictureCrop.Diameter + PictureCrop.Margin * 2;
    private const double Radius = PictureCrop.Diameter / 2;
    /// <summary>The focus ring sits this far outside the photo.</summary>
    private const double RingGap = 3;

    private readonly RavenSession _session;
    private readonly Pixels.CropPhoto _photo;
    private readonly long _generation;
    private readonly long _epoch;
    /// <summary>The photo's own size in pixels.</summary>
    private readonly (double W, double H) _pixels;
    private readonly ContentControl _area;
    private readonly Border _focusRing;
    private readonly Image _image;
    private readonly EllipseGeometry _hole = new() { Center = new WinPoint(Frame / 2, Frame / 2), RadiusX = Radius, RadiusY = Radius };
    private readonly EllipseGeometry _edge = new() { Center = new WinPoint(Frame / 2, Frame / 2), RadiusX = Radius - 0.75, RadiusY = Radius - 0.75 };
    private readonly Slider _zoomSlider;
    private readonly ProgressRing _spinner;
    private double _zoom = 1.0;
    private (double X, double Y) _offset;
    /// <summary>Where a drag began, and the offset then.</summary>
    private (WinPoint At, (double X, double Y) Offset)? _drag;
    /// <summary>The slider follows a change made elsewhere: not a change of its own.</summary>
    private bool _syncing;
    private bool _busy;

    /// <param name="willBeSeen">The line under the window (YourPictureViewModel.WillBeSeenLine); null: none.</param>
    /// <param name="generation">MediaKeeper.Generation when the photo was chosen: a lock since keeps nothing.</param>
    /// <param name="epoch">What YourPictureViewModel.BeginPreparing gave.</param>
    public MoveAndZoomDialog(RavenSession session, Pixels.CropPhoto photo, string? willBeSeen, long generation, long epoch)
    {
        _session = session;
        _photo = photo;
        _generation = generation;
        _epoch = epoch;
        _pixels = (photo.Width, photo.Height);
        Title = WindowsText.Get("windows.picture.moveAndZoom");

        // The photo, the room round the window dimmed, and the window's edge. A photo is never
        // mirrored for a right to left language, and the arrow keys move it as they point.
        _image = new Image { Source = photo.Source, Stretch = Stretch.Fill, IsHitTestVisible = false };
        AutomationProperties.SetAccessibilityView(_image, AccessibilityView.Raw);
        var room = new GeometryGroup
        {
            FillRule = FillRule.EvenOdd,
            Children = new GeometryCollection { new RectangleGeometry { Rect = new WinRect(0, 0, Frame, Frame) }, _hole },
        };
        var dim = new Path { Data = room, Fill = new SolidColorBrush(ColorHelper.FromArgb(148, 0, 0, 0)), IsHitTestVisible = false };
        var edge = new Path { Data = _edge, Stroke = new SolidColorBrush(ColorHelper.FromArgb(217, 255, 255, 255)), StrokeThickness = 1.5, IsHitTestVisible = false };
        var canvas = new Canvas
        {
            Width = Frame,
            Height = Frame,
            Background = new SolidColorBrush(Colors.Black),
            Clip = new RectangleGeometry { Rect = new WinRect(0, 0, Frame, Frame) },
            FlowDirection = FlowDirection.LeftToRight,
        };
        canvas.Children.Add(_image);
        canvas.Children.Add(dim);
        canvas.Children.Add(edge);

        string keys = WindowsText.Get("windows.picture.keys");
        _area = new ContentControl
        {
            Content = canvas,
            Width = Frame,
            Height = Frame,
            IsTabStop = true,
            UseSystemFocusVisuals = false,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch,
            // A touch drag moves the photo, not the dialog's scroller.
            ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY,
        };
        AutomationProperties.SetName(_area, WindowsText.Get("windows.picture.title"));
        AutomationProperties.SetHelpText(_area, keys);
        _area.PointerPressed += OnPointerPressed;
        _area.PointerMoved += OnPointerMoved;
        _area.PointerReleased += (_, e) => EndDrag(e.Pointer);
        _area.PointerCanceled += (_, e) => EndDrag(e.Pointer);
        _area.PointerCaptureLost += (_, _) => _drag = null;
        _area.PointerWheelChanged += OnWheel;
        _area.KeyDown += OnKeyDown;

        // The focus ring: drawn by the app, so it shows whenever the photo has the keyboard.
        _focusRing = new Border
        {
            Style = Ui.Style("RavenCropFocusStyle"),
            Width = Frame + RingGap * 2,
            Height = Frame + RingGap * 2,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };
        _area.GotFocus += (_, _) => _focusRing.Visibility = Visibility.Visible;
        _area.LostFocus += (_, _) => _focusRing.Visibility = Visibility.Collapsed;
        var frame = new Grid { Width = Frame + RingGap * 2, Height = Frame + RingGap * 2, HorizontalAlignment = HorizontalAlignment.Center };
        frame.Children.Add(_area);
        frame.Children.Add(_focusRing);

        // The Zoom slider between a small and a large magnifier, in percent (100: the photo just fills the window).
        _zoomSlider = new Slider
        {
            Minimum = 100,
            Maximum = Math.Max(100, Math.Round(PictureCrop.Closest(_pixels) * 100)),
            StepFrequency = PictureCrop.SliderStep * 100,
            SmallChange = PictureCrop.SliderStep * 100,
            LargeChange = PictureCrop.SliderPage * 100,
            Value = 100,
            VerticalAlignment = VerticalAlignment.Center,
            ThumbToolTipValueConverter = new PercentText(),
        };
        AutomationProperties.SetName(_zoomSlider, WindowsText.Get("windows.picture.zoom"));
        AutomationProperties.SetHelpText(_zoomSlider, Percent(100));
        _zoomSlider.ValueChanged += (_, e) =>
        {
            if (!_syncing && !_busy) Look(e.NewValue / 100);
        };
        var zoomRow = new Grid { Width = PictureCrop.Diameter, HorizontalAlignment = HorizontalAlignment.Center, ColumnSpacing = 8 };
        zoomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        zoomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        zoomRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var wider = new FontIcon { Glyph = "\uE71F", FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        var closer = new FontIcon { Glyph = "\uE8A3", FontSize = 18, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetAccessibilityView(wider, AccessibilityView.Raw);
        AutomationProperties.SetAccessibilityView(closer, AccessibilityView.Raw);
        Grid.SetColumn(_zoomSlider, 1);
        Grid.SetColumn(closer, 2);
        zoomRow.Children.Add(wider);
        zoomRow.Children.Add(_zoomSlider);
        zoomRow.Children.Add(closer);

        var panel = new StackPanel { Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(frame);
        panel.Children.Add(zoomRow);
        // How the keyboard moves it, and who will see it.
        panel.Children.Add(CaptionLine(keys));
        if (!string.IsNullOrEmpty(willBeSeen)) panel.Children.Add(CaptionLine(willBeSeen));
        _spinner = new ProgressRing { Width = 20, Height = 20, IsActive = false, Visibility = Visibility.Collapsed };
        AutomationProperties.SetAccessibilityView(_spinner, AccessibilityView.Raw);
        panel.Children.Add(_spinner);
        Content = panel;

        PrimaryButtonText = WindowsText.Get("windows.picture.use");
        CloseButtonText = Loc.Get("common.cancel");
        DefaultButton = ContentDialogButton.Primary;
        Place();

        Opened += (_, _) =>
        {
            _area.Focus(FocusState.Programmatic);
            Motion.Iris(_hole, _edge, _image, Radius);
        };
        // Cancel and Escape wait while the picture is being set (it may be with the engine
        // already); a lock closes it all the same.
        Closing += (_, args) =>
        {
            if (_busy && _session.Media.StillCurrent(_generation)) args.Cancel = true;
        };
        Closed += (_, _) => _image.Source = null; // the photo's pixels go with it (the caller disposes them)
        // An async handler that throws would end the app: all of it is inside the catch.
        PrimaryButtonClick += async (_, args) =>
        {
            try
            {
                ContentDialogButtonClickDeferral deferral = args.GetDeferral();
                try
                {
                    await UseAsync();
                }
                finally
                {
                    deferral.Complete();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine("Raven: Use this picture: " + ex.Message);
            }
        };
    }

    private static TextBlock CaptionLine(string text)
    {
        TextBlock line = Ui.Text(text, "RavenCaptionTextStyle");
        line.TextAlignment = TextAlignment.Center;
        line.HorizontalAlignment = HorizontalAlignment.Center;
        line.MaxWidth = Frame;
        return line;
    }

    private static string Percent(double percent) => WindowsText.Format("windows.photo.percent", ("n", (int)Math.Round(percent)));

    /// <summary>The Zoom slider's tooltip: "{n} percent".</summary>
    private sealed partial class PercentText : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language) => Percent(value is double d ? d : 100);

        public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
    }

    /// <summary>How large the photo is shown now, in points.</summary>
    private (double W, double H) Shown => PictureCrop.Shown(_pixels, PictureCrop.Diameter, _zoom);

    /// <summary>The photo at its size and offset, about the window's middle.</summary>
    private void Place()
    {
        (double w, double h) = Shown;
        _image.Width = w;
        _image.Height = h;
        Canvas.SetLeft(_image, Frame / 2 + _offset.X - w / 2);
        Canvas.SetTop(_image, Frame / 2 + _offset.Y - h / 2);
    }

    /// <summary>A closer or wider look about the window's middle; the slider follows.</summary>
    private void Look(double wanted)
    {
        (_zoom, _offset) = PictureCrop.Look(_zoom, _offset, wanted, _pixels, PictureCrop.Diameter);
        _syncing = true;
        try
        {
            _zoomSlider.Value = _zoom * 100;
        }
        finally
        {
            _syncing = false;
        }
        AutomationProperties.SetHelpText(_zoomSlider, Percent(_zoom * 100));
        Place();
    }

    private void MoveBy((double X, double Y) by)
    {
        _offset = PictureCrop.Moved(_offset, by, Shown, PictureCrop.Diameter);
        Place();
    }

    // ------------------------------------------------------------------ the mouse, a pen, a finger

    private void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_busy) return;
        _area.Focus(FocusState.Pointer);
        if (_area.CapturePointer(e.Pointer)) _drag = (e.GetCurrentPoint(_area).Position, _offset);
        e.Handled = true;
    }

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_drag is not { } drag) return;
        WinPoint at = e.GetCurrentPoint(_area).Position;
        // As far as the drag went, kept so that none of the window is uncovered.
        _offset = PictureCrop.Clamped((drag.Offset.X + at.X - drag.At.X, drag.Offset.Y + at.Y - drag.At.Y), Shown, PictureCrop.Diameter);
        Place();
        e.Handled = true;
    }

    private void EndDrag(Pointer pointer)
    {
        if (_drag is null) return;
        _drag = null;
        _area.ReleasePointerCapture(pointer);
    }

    /// <summary>The wheel looks closer (away from you) or wider, one step a notch.</summary>
    private void OnWheel(object sender, PointerRoutedEventArgs e)
    {
        PointerPointProperties wheel = e.GetCurrentPoint(_area).Properties;
        if (_busy || wheel.IsHorizontalMouseWheel || wheel.MouseWheelDelta == 0) return;
        Look(_zoom * Math.Pow(PictureCrop.ZoomStep, wheel.MouseWheelDelta / 120.0));
        e.Handled = true;
    }

    // ------------------------------------------------------------------ the keyboard

    /// <summary>
    /// The arrow keys move the photo 10 points; plus and minus (the main keys or the number pad's)
    /// look closer and wider. Enter is not taken here: it reaches the dialog, whose default button
    /// is Use this picture, as on the Mac (its default action) and Linux (Enter on the photo, and
    /// the default button); never while the picture is being set (the button is off then).
    /// </summary>
    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (_busy) return;
        (double X, double Y)? by = e.Key switch
        {
            VirtualKey.Up => (0.0, -PictureCrop.Step),
            VirtualKey.Down => (0.0, PictureCrop.Step),
            VirtualKey.Left => (-PictureCrop.Step, 0.0),
            VirtualKey.Right => (PictureCrop.Step, 0.0),
            _ => null,
        };
        if (by is { } step)
        {
            MoveBy(step);
            e.Handled = true;
            return;
        }
        switch ((int)e.Key)
        {
            case (int)VirtualKey.Add:
            case OemPlus:
                Look(_zoom * PictureCrop.ZoomStep);
                e.Handled = true;
                break;
            case (int)VirtualKey.Subtract:
            case OemMinus:
                Look(_zoom / PictureCrop.ZoomStep);
                e.Handled = true;
                break;
        }
    }

    /// <summary>The key of = and + (VK_OEM_PLUS), and of - (VK_OEM_MINUS): VirtualKey names neither.</summary>
    private const int OemPlus = 0xBB;
    private const int OemMinus = 0xBD;

    // ------------------------------------------------------------------ Use this picture

    /// <summary>
    /// The square under the window cut and drawn anew as your picture (the iPhone's steps), then
    /// picture.set; the card says why when it was not set. A lock meanwhile sets nothing.
    /// </summary>
    private async Task UseAsync()
    {
        if (_busy || !_session.Media.StillCurrent(_generation)) return;
        SetBusy(true);
        try
        {
            (int X, int Y, int Side)? cut = PictureCrop.Cut(PictureCrop.Square(_offset, Shown, _pixels, PictureCrop.Diameter), _photo.Width, _photo.Height);
            (CheckedJpeg Picture, CheckedJpeg Preview)? made = cut is { } square ? await Pixels.PictureAsync(_photo, square) : null;
            if (!_session.Media.StillCurrent(_generation)) return; // locked meanwhile: nothing is set
            if (made is not { } picture)
            {
                // No picture Raven can use came of it: the card says so (as for a photo it could not read).
                _session.Picture.Prepared(_epoch, made: false);
                return;
            }
            await _session.Picture.UseAsync(picture.Picture.ToArray(), picture.Preview.ToArray());
        }
        catch (Exception ex)
        {
            // A lock (the window closes and nothing more is set), or the call was given up.
            Debug.WriteLine("Raven: your picture: " + ex.Message);
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        IsPrimaryButtonEnabled = !busy;
        _zoomSlider.IsEnabled = !busy;
        _spinner.IsActive = busy;
        _spinner.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
    }
}
