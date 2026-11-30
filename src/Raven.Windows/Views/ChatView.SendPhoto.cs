using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Media;
using Raven.Windows.Core.Presentation;
using Raven.Windows.Core.Text;
using Raven.Windows.Dialogs;
using Raven.Windows.Helpers;
using Clipboard = Windows.ApplicationModel.DataTransfer.Clipboard;
using DataPackageOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation;
using DataPackageView = Windows.ApplicationModel.DataTransfer.DataPackageView;
using FileOpenPicker = Windows.Storage.Pickers.FileOpenPicker;
using IRandomAccessStreamWithContentType = Windows.Storage.Streams.IRandomAccessStreamWithContentType;
using IStorageItem = Windows.Storage.IStorageItem;
using PickerLocationId = Windows.Storage.Pickers.PickerLocationId;
using PickerViewMode = Windows.Storage.Pickers.PickerViewMode;
using RandomAccessStreamReference = Windows.Storage.Streams.RandomAccessStreamReference;
using StandardDataFormats = Windows.ApplicationModel.DataTransfer.StandardDataFormats;
using StorageFile = Windows.Storage.StorageFile;

namespace Raven.Windows.Views;

/// <summary>
/// Sending a photo from the chat (the Linux app's send_photo): whether one can go to the open
/// friend (attachments.can_send; any failure is a no), the + button, a drop on the chat and a
/// paste in the composer. Only a file on this computer's own drives or image data is taken: a link
/// (a web address, a file with no path, a network place) is never fetched, and a dropped file never
/// becomes words in the message or the caption. What is taken is counted from its header before any
/// decoder sees it (CheckedImage: 100 MiB, 120,000,000 pixels), made ready (upright, a JPEG drawn
/// anew within the friend's limit, its preview) and shown in the send sheet; nothing goes before
/// Send. A lock meanwhile keeps nothing.
/// </summary>
public sealed partial class ChatView
{
    private enum PhotoOrigin
    {
        Chosen,
        Dropped,
        Pasted,
    }

    /// <summary>What the engine said about photos to the open friend; null until it answered.</summary>
    private AttachmentsCanSend? _photoSend;
    private string? _photoSendFor;

    /// <summary>A photo is being made ready: one at a time.</summary>
    private bool _preparing;

    /// <summary>The engine answered for the open friend.</summary>
    private bool PhotoAnswered => _contact is not null && _photoSend is not null && _photoSendFor == _contact.Address;

    /// <summary>A photo can go to the open friend now.</summary>
    private bool CanSendPhoto => PhotoAnswered && _photoSend!.Photos;

    /// <summary>
    /// The + button's name and tooltip ("Send a photo"), and a drop on the message box; called once
    /// by the constructor. The box takes no drop itself (AllowDrop off, so a file never becomes
    /// words), and its own drag handling may mark the events handled before they reach the chat:
    /// the photo handlers hear them on the box all the same. They mark them handled at once, so the
    /// chat's own handlers do not run a second time.
    /// </summary>
    private void SetUpPhotoSend()
    {
        string attach = WindowsText.Get("windows.photo.attach");
        AutomationProperties.SetName(AttachButton, attach);
        ToolTipService.SetToolTip(AttachButton, attach);
        Composer.AddHandler(UIElement.DragOverEvent, new DragEventHandler(OnPhotoDragOver), true);
        Composer.AddHandler(UIElement.DropEvent, new DragEventHandler(OnPhotoDrop), true);
    }

    /// <summary>Another friend: no answer yet, and the + button hides until it comes.</summary>
    private void ForgetPhotoSend()
    {
        _photoSend = null;
        _photoSendFor = null;
        UpdateAttach();
    }

    /// <summary>Asks the engine whether a photo can go to this friend now (any failure is a no), then shows or hides the + button.</summary>
    private async Task AskPhotoSendAsync(string address)
    {
        try
        {
            AttachmentsCanSend answer = await _session.Engine.AttachmentsCanSendAsync(address);
            if (_contact?.Address != address) return;
            _photoSend = answer;
            _photoSendFor = address;
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Raven: attachments.can_send: " + ex.Message);
        }
        UpdateAttach();
    }

    private void UpdateAttach()
    {
        AttachButton.Visibility = CanSendPhoto ? Visibility.Visible : Visibility.Collapsed;
        AttachButton.IsEnabled = !_preparing;
    }

    private bool Still(string address, long generation) => _session.Media.StillCurrent(generation) && _contact?.Address == address;

    // ------------------------------------------------------------------ the + button

    private void OnAttachClick(object sender, RoutedEventArgs e) => _ = ChooseAsync();

    /// <summary>The + button: Windows' open dialog for one picture of this computer.</summary>
    private async Task ChooseAsync()
    {
        if (_contact is not Contact contact || !CanSendPhoto || _preparing || App.Current?.Main is not Window owner) return;
        string address = contact.Address;
        long generation = _session.Media.Generation;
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
        if (file is null || !Still(address, generation)) return; // nothing chosen, or locked meanwhile
        // A file on this computer only: a link is never fetched.
        if (!PhotoRules.LocalFile(file.Path))
        {
            NotReadable(PhotoOrigin.Chosen);
            return;
        }
        CheckedImage? image = await Pixels.ReadFileAsync(file.Path);
        if (!Still(address, generation)) return;
        if (image is null)
        {
            NotReadable(PhotoOrigin.Chosen);
            return;
        }
        await PrepareAsync(address, image, PhotoOrigin.Chosen, generation);
    }

    // ------------------------------------------------------------------ a drop on the chat

    /// <summary>
    /// A drag over the chat or the message box: a file or image data is taken where the engine
    /// answered for this friend; words and links never (the box itself takes no drop either).
    /// </summary>
    private void OnPhotoDragOver(object sender, DragEventArgs e)
    {
        DataPackageView data = e.DataView;
        bool offered = data.Contains(StandardDataFormats.StorageItems) || data.Contains(StandardDataFormats.Bitmap);
        bool taken = offered && PhotoAnswered && !_preparing;
        e.AcceptedOperation = taken ? DataPackageOperation.Copy : DataPackageOperation.None;
        if (taken && CanSendPhoto && e.DragUIOverride is not null) e.DragUIOverride.Caption = WindowsText.Get("windows.photo.attach");
        e.Handled = true;
    }

    /// <summary>
    /// A drop on the chat: a picture file on this computer or image data comes up in the send sheet.
    /// A link alone (a file with no path, a network place) is never fetched: it goes back with a
    /// sentence. Anything else goes back, and never into the composer. An async void handler that
    /// throws would end the app: all of it runs inside the catch.
    /// </summary>
    private async void OnPhotoDrop(object sender, DragEventArgs e)
    {
        try
        {
            await DropAsync(e);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Raven: a drop: " + ex.Message);
        }
    }

    /// <summary>What a drop does; until its first wait it runs at once, so the drop is handled and its deferral taken before the handler returns.</summary>
    private async Task DropAsync(DragEventArgs e)
    {
        e.Handled = true;
        if (_contact is not Contact contact || !PhotoAnswered || _preparing) return;
        if (!CanSendPhoto)
        {
            WhyNoPhotos();
            return;
        }
        string address = contact.Address;
        long generation = _session.Media.Generation;
        DataPackageView data = e.DataView;
        DragOperationDeferral deferral = e.GetDeferral(); // Microsoft.UI.Xaml's: the data stays readable until it completes
        CheckedImage? image = null;
        bool tried = false;
        bool link = false;
        try
        {
            if (data.Contains(StandardDataFormats.StorageItems))
            {
                IReadOnlyList<IStorageItem> items = await data.GetStorageItemsAsync();
                if (items.FirstOrDefault() is StorageFile file)
                {
                    if (!PhotoRules.LocalFile(file.Path)) link = true;
                    else if (PhotoRules.IsPhotoName(file.Name))
                    {
                        tried = true;
                        image = await Pixels.ReadFileAsync(file.Path);
                    }
                }
            }
            if (image is null && data.Contains(StandardDataFormats.Bitmap))
            {
                tried = true;
                image = await ReadBitmapAsync(data);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Raven: a drop: " + ex.Message);
            tried = true;
        }
        finally
        {
            deferral.Complete();
        }
        if (!Still(address, generation)) return; // locked meanwhile: what was read goes
        if (image is not null) await PrepareAsync(address, image, PhotoOrigin.Dropped, generation);
        else if (tried || link) NotReadable(PhotoOrigin.Dropped);
    }

    // ------------------------------------------------------------------ a paste in the composer

    /// <summary>
    /// A paste in the composer (keys or its menu): taken here when the clipboard holds a file or
    /// image data and the engine answered for this friend; otherwise the composer pastes its words.
    /// </summary>
    private void OnComposerPaste(object sender, TextControlPasteEventArgs e)
    {
        if (_contact is not Contact contact || !PhotoAnswered) return;
        DataPackageView data;
        try
        {
            data = Clipboard.GetContent();
        }
        catch (Exception)
        {
            return;
        }
        if (!data.Contains(StandardDataFormats.StorageItems) && !data.Contains(StandardDataFormats.Bitmap)) return;
        e.Handled = true; // the composer pastes nothing itself
        _ = PasteAsync(data, contact.Address, _session.Media.Generation);
    }

    /// <summary>
    /// What a paste with a file or image data does: a picture file of this computer wins; image
    /// data goes only with no words beside it, or with one web address (a browser's Copy Image),
    /// never fetched; other words paste as words. A link to a picture alone is refused with a
    /// sentence.
    /// </summary>
    private async Task PasteAsync(DataPackageView data, string address, long generation)
    {
        try
        {
            bool link = false;
            string? words = null;
            if (data.Contains(StandardDataFormats.StorageItems))
            {
                IReadOnlyList<IStorageItem> items = await data.GetStorageItemsAsync();
                if (items.FirstOrDefault() is StorageFile file && PhotoRules.IsPhotoName(file.Name))
                {
                    if (PhotoRules.LocalFile(file.Path))
                    {
                        CheckedImage? fromFile = await Pixels.ReadFileAsync(file.Path);
                        if (Still(address, generation)) await PastedPhotoAsync(address, fromFile, generation);
                        return;
                    }
                    link = true;
                }
            }
            if (data.Contains(StandardDataFormats.Text))
            {
                string text = await data.GetTextAsync();
                if (!Still(address, generation)) return;
                if (text.Trim().Length > 0 && !PhotoRules.SingleLink(text))
                {
                    PasteWords(text);
                    return;
                }
                words = text;
            }
            if (data.Contains(StandardDataFormats.Bitmap))
            {
                CheckedImage? fromData = await ReadBitmapAsync(data);
                if (!Still(address, generation)) return;
                if (fromData is not null || words is null)
                {
                    await PastedPhotoAsync(address, fromData, generation);
                    return;
                }
            }
            if (!Still(address, generation)) return;
            if (link) NotReadable(PhotoOrigin.Pasted); // only a link to a picture: not fetched, not pasted
            else if (words is not null) PasteWords(words);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Raven: a paste: " + ex.Message);
        }
    }

    private async Task PastedPhotoAsync(string address, CheckedImage? image, long generation)
    {
        if (!CanSendPhoto)
        {
            WhyNoPhotos();
            return;
        }
        if (image is null)
        {
            NotReadable(PhotoOrigin.Pasted);
            return;
        }
        await PrepareAsync(address, image, PhotoOrigin.Pasted, generation);
    }

    /// <summary>Words the composer would have pasted, where its caret is.</summary>
    private void PasteWords(string words)
    {
        int at = Composer.SelectionStart;
        Composer.SelectedText = words;
        Composer.Select(at + words.Length, 0);
    }

    // ------------------------------------------------------------------ reading and making ready

    /// <summary>Image data of a drop or the clipboard (its bytes, never a link), counted from its header; null when it is no photo Raven makes ready.</summary>
    private static async Task<CheckedImage?> ReadBitmapAsync(DataPackageView data)
    {
        RandomAccessStreamReference reference = await data.GetBitmapAsync();
        using IRandomAccessStreamWithContentType stream = await reference.OpenReadAsync();
        using Stream bytes = stream.AsStreamForRead();
        return await CheckedImage.ReadAsync(bytes);
    }

    /// <summary>
    /// Made ready: decoded once (Pixels.UprightAsync), then the first of the send steps that fits
    /// the friend's limit and passes every Raven's check, and its preview; then the send sheet.
    /// Locked meanwhile, another friend, or this friend no longer takes a photo: nothing is shown.
    /// </summary>
    private async Task PrepareAsync(string address, CheckedImage image, PhotoOrigin origin, long generation)
    {
        if (_preparing || !CanSendPhoto) return;
        int limit = PhotoRules.SendLimit(_photoSend?.MaxBytes ?? 0);
        _preparing = true;
        UpdateAttach();
        CheckedJpeg? photo = null;
        CheckedJpeg? preview = null;
        try
        {
            using Pixels.Upright? upright = await Pixels.UprightAsync(image, PhotoRules.SendSteps[0].Side);
            if (upright is not null)
            {
                photo = await PhotoSender.MakePhotoAsync(upright.EncodeAsync, limit);
                if (photo is not null) preview = await PhotoSender.MakePreviewAsync(upright.EncodeAsync);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Raven: a photo could not be made ready: " + ex.Message);
        }
        finally
        {
            _preparing = false;
            UpdateAttach();
        }
        if (!Still(address, generation) || !CanSendPhoto) return;
        if (photo is null || preview is null)
        {
            NotReadable(origin);
            return;
        }
        await OpenSendSheetAsync(address, photo, preview, generation);
    }

    /// <summary>The send sheet; once the engine took the photo, its row comes into the chat.</summary>
    private async Task OpenSendSheetAsync(string address, CheckedJpeg photo, CheckedJpeg preview, long generation)
    {
        if (_contact is not Contact contact || XamlRoot is null) return;
        var sheet = new PhotoSendDialog(_session, address, ContactPresenter.DisplayName(contact), photo, preview, generation);
        await Ui.ShowDialogAsync(sheet, XamlRoot);
        if (sheet.Sent is not Message sent || !_session.Media.StillCurrent(generation)) return;
        ErrorBar.IsOpen = false;
        _shell.RegisterMessage(sent);
        if (sent.Address != _contact?.Address) return;
        bool isNew = !_bubbles.ContainsKey(sent.Id);
        BubbleView view = AddOrUpdate(sent);
        UpdateEmptyState();
        ScrollToEnd();
        if (isNew) LiftFromComposer(view);
    }

    /// <summary>The picture could not be read or made ready: "Choose another one" after the + button, "Try another one" after a drop or a paste.</summary>
    private void NotReadable(PhotoOrigin origin)
        => ShowToast(WindowsText.Get(origin == PhotoOrigin.Chosen ? "windows.photo.notReadable" : "windows.photo.notReadableTry"), Tone.Danger);

    /// <summary>No photo can go to this friend now: the engine's reason, else that it is not in this release.</summary>
    private void WhyNoPhotos()
    {
        string why = PhotoRules.AsSentence(_photoSend?.Why);
        ShowToast(why.Length > 0 ? why : WindowsText.Get("windows.photo.notHere"), Tone.Warning);
    }
}
