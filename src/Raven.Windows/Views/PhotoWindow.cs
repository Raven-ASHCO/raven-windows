using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Raven.Windows.Core.Media;
using Raven.Windows.Core.Text;
using Raven.Windows.Core.ViewModels;
using Raven.Windows.Helpers;
using Raven.Windows.Services;
using FileIO = Windows.Storage.FileIO;
using FileSavePicker = Windows.Storage.Pickers.FileSavePicker;
using PickerLocationId = Windows.Storage.Pickers.PickerLocationId;
using RectInt32 = Windows.Graphics.RectInt32;
using SoftwareBitmap = Windows.Graphics.Imaging.SoftwareBitmap;
using StorageDeleteOption = Windows.Storage.StorageDeleteOption;
using StorageFile = Windows.Storage.StorageFile;
using UISettings = Windows.UI.ViewManagement.UISettings;
using VirtualKey = Windows.System.VirtualKey;
using VirtualKeyModifiers = Windows.System.VirtualKeyModifiers;
using WinPoint = Windows.Foundation.Point;

namespace Raven.Windows.Views;

/// <summary>
/// The photo viewer: a window of its own over the main one (owned by it), with the whole photo as
/// large as the window allows and never larger than its pixels, who and when, the caption (its
/// direction from its text, in a box that scrolls past 120 points), Save and Close. Its first size
/// fits the screen's work area with its buttons on it, at any text size (PhotoRules.ViewerWindow);
/// the photo grows and shrinks with the window. Escape closes it and Ctrl+S saves.
/// <para>
/// The photo reaches the decoder only checked (PhotoBubbleViewModel.ReadAsync), and only the JPEG
/// decoder sees it, at most 2,048 px on its long side. It opens with a motion of its own
/// (Motion.Develop): the sharp photo comes in over its soft preview; with reduced motion it is
/// there at once.
/// </para>
/// <para>
/// Save writes only a copy drawn again from the photo's pixels (decoded, encoded anew at quality
/// 92, made bare), named Photo; the lock is checked when Save is pressed, after the file is
/// chosen and right before the file is written, so a lock at any moment of it writes nothing, and
/// the empty file the save dialog made goes again. A lock (MediaKeeper.Dropped) closes the window
/// and its pixels go.
/// </para>
/// </summary>
internal sealed class PhotoWindow
{
    private readonly Window _window = new();
    private readonly RavenSession _session;
    private readonly PhotoBubbleViewModel _vm;
    private readonly Action _refused;
    private readonly long _generation;
    private readonly IntPtr _hwnd;
    private readonly Image _soft = new() { Stretch = Stretch.Uniform };
    private readonly Image _sharp = new() { Stretch = Stretch.Uniform, Opacity = 0 };
    private readonly ScaleTransform _settle = new();
    private readonly TextBlock _problem;
    private readonly Button _save;
    private readonly Button _close;
    private CheckedJpeg? _jpeg;
    private bool _saving;

    private PhotoWindow(Window owner, ElementTheme theme, RavenSession session, PhotoBubbleViewModel vm,
        string title, string time, Action refused)
    {
        _session = session;
        _vm = vm;
        _refused = refused;
        _generation = session.Media.Generation;

        // Who and when.
        TextBlock heading = Ui.Text(title, "RavenTitleTextStyle");
        AutomationProperties.SetHeadingLevel(heading, AutomationHeadingLevel.Level1);
        TextBlock when = Ui.Text(time, "RavenSecondaryTextStyle");
        when.TextWrapping = TextWrapping.Wrap;
        var head = new StackPanel { Spacing = 4 };
        head.Children.Add(heading);
        head.Children.Add(when);

        // The photo: its soft preview under it until it is there, both fitted to the room the
        // window gives, never larger than the photo's own pixels.
        (int width, int height) = (vm.Attachment?.Width ?? 0, vm.Attachment?.Height ?? 0);
        foreach (Image image in new[] { _soft, _sharp })
        {
            image.HorizontalAlignment = HorizontalAlignment.Center;
            image.VerticalAlignment = VerticalAlignment.Center;
            if (width > 0 && height > 0)
            {
                image.MaxWidth = width;
                image.MaxHeight = height;
            }
        }
        _sharp.RenderTransform = _settle;
        _sharp.RenderTransformOrigin = new WinPoint(0.5, 0.5);
        AutomationProperties.SetAccessibilityView(_soft, AccessibilityView.Raw);
        // Who, its caption and when, on the photo itself (an image Narrator reads).
        string caption = vm.Caption;
        AutomationProperties.SetName(_sharp, string.Join(", ", new[] { title, caption, time }.Where(s => s.Length > 0)));
        var frame = new Grid { Margin = new Thickness(0, PhotoRules.ViewerGap, 0, 0) };
        frame.Children.Add(_soft);
        frame.Children.Add(_sharp);

        _problem = Ui.Text(string.Empty, "RavenDangerTextStyle");
        _problem.TextWrapping = TextWrapping.Wrap;
        _problem.Margin = new Thickness(0, PhotoRules.ViewerGap, 0, 0);
        _problem.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(_problem, AutomationLiveSetting.Assertive);

        string saveText = WindowsText.Get("windows.photo.save");
        _save = new Button { Content = saveText, IsEnabled = false };
        AutomationProperties.SetName(_save, saveText);
        // Ctrl+S is Save (the Mac's Command S), once the photo is there; the tooltip says it.
        _save.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = VirtualKey.S, Modifiers = VirtualKeyModifiers.Control });
        _save.Click += (_, _) => _ = SaveAsync();
        string closeText = Loc.Get("common.close");
        _close = new Button { Content = closeText, Style = Ui.Style("AccentButtonStyle") };
        AutomationProperties.SetName(_close, closeText);
        // Escape closes it.
        _close.KeyboardAccelerators.Add(new KeyboardAccelerator { Key = VirtualKey.Escape });
        _close.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
        _close.Click += (_, _) => Close();
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, PhotoRules.ViewerGap, 0, 0),
        };
        buttons.Children.Add(_save);
        buttons.Children.Add(_close);

        var grid = new Grid { Padding = new Thickness(PhotoRules.ViewerMargin) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Place(grid, head, 0);
        Place(grid, frame, 1);
        if (caption.Length > 0)
        {
            TextBlock words = Ui.Text(caption, "RavenBodyTextStyle");
            words.TextWrapping = TextWrapping.Wrap;
            words.IsTextSelectionEnabled = true;
            // The direction once, from the caption's first letter; the alignment follows it by itself.
            words.FlowDirection = vm.CaptionRightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
            var box = new ScrollViewer
            {
                Content = words,
                MaxHeight = PhotoRules.ViewerCaptionMost,
                Margin = new Thickness(0, PhotoRules.ViewerGap, 0, 0),
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            Place(grid, box, 2);
        }
        Place(grid, _problem, 3);
        Place(grid, buttons, 4);

        // The window takes the theme chosen in Settings > Appearance, from the main window.
        var root = new Border { Style = Ui.Style("RavenPageStyle"), RequestedTheme = theme, Child = grid };
        root.Loaded += (_, _) => _close.Focus(FocusState.Programmatic); // focus on Close, not on the caption
        _window.Content = root;
        _window.Title = title;
        _window.Closed += (_, _) => OnClosed();
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
        IntPtr ownerHwnd = WinRT.Interop.WindowNative.GetWindowHandle(owner);
        NativeWindow.SetOwner(_hwnd, ownerHwnd);
        try
        {
            _window.AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Raven.ico"));
            if (_window.AppWindow.Presenter is OverlappedPresenter presenter) presenter.IsMinimizable = false;
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Raven: photo window: " + ex.Message);
        }
        PlaceWindow(owner, ownerHwnd, width, height, caption.Length > 0);
        session.Media.Dropped += OnDropped;
    }

    /// <summary>Open now (one at a time: the chat closes the one before).</summary>
    public bool IsOpen { get; private set; } = true;

    /// <summary>Raised once, when it closed (by its buttons, Escape, its own close button or a lock).</summary>
    public event Action? Closed;

    /// <summary>
    /// Opens the viewer for a photo that can be read (yours, or a friend's that is ready) and reads
    /// it; null when Raven is locked. <paramref name="refused"/>: the photo failed the check or the
    /// decoder, and its row shows words instead.
    /// </summary>
    public static PhotoWindow? Open(Window owner, ElementTheme theme, RavenSession session, PhotoBubbleViewModel vm,
        string title, string time, Action refused)
    {
        if (session.Media.IsLocked || !vm.CanRead) return null;
        var viewer = new PhotoWindow(owner, theme, session, vm, title, time, refused);
        viewer._window.Activate();
        _ = viewer.LoadAsync();
        return viewer;
    }

    /// <summary>Closes the window; its pixels go.</summary>
    public void Close()
    {
        if (!IsOpen) return;
        try
        {
            _window.Close();
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Raven: closing the photo window: " + ex.Message);
            OnClosed();
        }
    }

    private static void Place(Grid grid, FrameworkElement element, int row)
    {
        Grid.SetRow(element, row);
        grid.Children.Add(element);
    }

    /// <summary>The first size and place: centred on the main window's screen, within its work area less the screen room.</summary>
    private void PlaceWindow(Window owner, IntPtr ownerHwnd, int width, int height, bool caption)
    {
        try
        {
            double scale = NativeWindow.Scale(ownerHwnd);
            DisplayArea display = DisplayArea.GetFromWindowId(owner.AppWindow.Id, DisplayAreaFallback.Nearest);
            RectInt32 work = display.WorkArea;
            (int Width, int Height) screen = ((int)(work.Width / scale), (int)(work.Height / scale));
            double text = 1.0;
            try
            {
                text = new UISettings().TextScaleFactor;
            }
            catch (Exception)
            {
                // The normal text size.
            }
            (int w, int h) = PhotoRules.ViewerWindow(width, height, caption, text, screen);
            int pw = (int)Math.Round(w * scale);
            int ph = (int)Math.Round(h * scale);
            _window.AppWindow.MoveAndResize(new RectInt32(work.X + (work.Width - pw) / 2, work.Y + (work.Height - ph) / 2, pw, ph));
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Raven: photo window placement: " + ex.Message);
        }
    }

    /// <summary>The preview first, drawn soft; then the photo, read, checked and decoded for the viewer.</summary>
    private async Task LoadAsync()
    {
        if (_vm.Preview is CheckedJpeg preview)
        {
            Pixels.Shown? soft = await Pixels.JpegAsync(preview, preview.Shape.Width, preview.Shape.Height);
            if (soft is not null && Live()) _soft.Source = soft.Source;
        }
        if (!Live()) return;
        CheckedJpeg? jpeg;
        try
        {
            jpeg = await _vm.ReadAsync(_session.Engine);
        }
        catch (Exception)
        {
            // A lock closes the window (MediaKeeper.Dropped); anything else: it could not be shown.
            if (Live()) ShowProblem(WindowsText.Get("windows.photo.notShown"));
            return;
        }
        if (!Live()) return;
        if (jpeg is null)
        {
            // Gone, refused by the check, or not readable now: the row says which.
            if (_vm.Content == RowContent.Refused(_vm.Message.Text)) _refused();
            ShowProblem(WindowsText.Get("windows.photo.notShown"));
            return;
        }
        (int w, int h) = PhotoRules.ViewerSize(jpeg.Shape.Width, jpeg.Shape.Height, PhotoRules.ViewerMaxSide, PhotoRules.ViewerMaxSide);
        Pixels.Shown? shown = await Pixels.JpegAsync(jpeg, w, h);
        if (!Live()) return;
        if (shown is null)
        {
            // The JPEG decoder read other sides than the check did, or failed.
            _refused();
            ShowProblem(WindowsText.Get("windows.photo.notShown"));
            return;
        }
        foreach (Image image in new[] { _soft, _sharp })
        {
            image.MaxWidth = jpeg.Shape.Width;
            image.MaxHeight = jpeg.Shape.Height;
        }
        _jpeg = jpeg;
        _sharp.Source = shown.Source;
        Motion.Develop(_sharp, _settle, _soft);
        _save.IsEnabled = true;
    }

    /// <summary>Still open, and no lock came since it opened.</summary>
    private bool Live() => IsOpen && _session.Media.StillCurrent(_generation);

    /// <summary>
    /// Save: the photo drawn again from its pixels (the JPEG decoder's, encoded anew, bare), to a
    /// file the person chooses, named Photo. Nothing is written after a lock, and a file the save
    /// dialog made that was never written goes again (<see cref="RemoveEmptyAsync"/>).
    /// </summary>
    private async Task SaveAsync()
    {
        if (!IsOpen || _saving || _jpeg is not CheckedJpeg jpeg) return;
        MediaKeeper<ImageSource> media = _session.Media;
        long generation = media.Generation;
        if (!media.MaySave(generation)) return;
        _saving = true;
        _save.IsEnabled = false;
        _problem.Visibility = Visibility.Collapsed;
        // Before the save dialog opens: a file made from now on was made by it.
        DateTimeOffset asked = DateTimeOffset.Now;
        StorageFile? file = null;
        bool written = false;
        try
        {
            file = await PickAsync();
            if (file is null || !media.MaySave(generation)) return;
            byte[]? copy = await CopyAsync(jpeg);
            if (copy is null)
            {
                if (media.MaySave(generation)) ShowProblem(WindowsText.Get("windows.photo.notSaved"));
                return;
            }
            // Right before the file is written: a lock that came meanwhile writes nothing.
            if (!media.MaySave(generation)) return;
            await FileIO.WriteBytesAsync(file, copy);
            written = true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Raven: the photo was not saved: " + ex.Message);
            if (media.MaySave(generation)) ShowProblem(WindowsText.Get("windows.photo.notSaved"));
        }
        finally
        {
            if (file is not null && !written) await RemoveEmptyAsync(file, asked);
            _saving = false;
            if (IsOpen) _save.IsEnabled = _jpeg is not null;
        }
    }

    /// <summary>
    /// Nothing was written (a lock, a failed encode or write): the save dialog made the chosen file,
    /// empty, before it returned, and that file goes again. A file that was there before (the
    /// person chose to replace it) stays as it was: it still holds its bytes, or it was made before
    /// <paramref name="asked"/>. Where Windows does not let it go, the empty file stays.
    /// </summary>
    private static async Task RemoveEmptyAsync(StorageFile file, DateTimeOffset asked)
    {
        try
        {
            if ((await file.GetBasicPropertiesAsync()).Size != 0 || file.DateCreated < asked) return;
            await file.DeleteAsync(StorageDeleteOption.PermanentDelete);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Raven: the empty file stays: " + ex.Message);
        }
    }

    /// <summary>Where to save: Windows' save dialog over this window, named Photo, a JPEG.</summary>
    private async Task<StorageFile?> PickAsync()
    {
        var picker = new FileSavePicker
        {
            SuggestedStartLocation = PickerLocationId.PicturesLibrary,
            SuggestedFileName = Path.GetFileNameWithoutExtension(PhotoRules.SaveName),
        };
        picker.FileTypeChoices.Add(WindowsText.Get("windows.photo"), new List<string> { Path.GetExtension(PhotoRules.SaveName) });
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _hwnd);
        return await picker.PickSaveFileAsync();
    }

    /// <summary>The copy Save writes: the checked photo decoded whole by the JPEG decoder, encoded anew, holding nothing but the picture.</summary>
    private static async Task<byte[]?> CopyAsync(CheckedJpeg jpeg)
    {
        SoftwareBitmap? pixels = await Pixels.DecodeJpegAsync(jpeg, jpeg.Shape.Width, jpeg.Shape.Height);
        if (pixels is null) return null;
        using (pixels)
        {
            byte[]? encoded = await Pixels.EncodeJpegAsync(pixels, PhotoRules.SaveQuality);
            return encoded is null ? null : JpegCheck.Bare(encoded);
        }
    }

    private void ShowProblem(string text)
    {
        _problem.Text = text;
        _problem.Visibility = Visibility.Visible;
        try
        {
            AutomationPeer? peer = FrameworkElementAutomationPeer.FromElement(_problem) ?? FrameworkElementAutomationPeer.CreatePeerForElement(_problem);
            peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }
        catch (Exception)
        {
            // Narrator still reads the line when it gets there.
        }
    }

    /// <summary>A lock: the window closes at once.</summary>
    private void OnDropped() => Close();

    private void OnClosed()
    {
        if (!IsOpen) return;
        IsOpen = false;
        _session.Media.Dropped -= OnDropped;
        _sharp.Source = null;
        _soft.Source = null;
        _jpeg = null;
        Closed?.Invoke();
    }
}
