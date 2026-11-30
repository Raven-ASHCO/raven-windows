using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Text;

namespace Raven.Windows.Core.Media;

/// <summary>
/// How a photo to send is made and sent, without WinUI: the window's encoder draws the picked
/// picture at a long side and a quality (upright, no metadata), and this picks the first of the
/// iPhone's steps whose JPEG, made ready to travel, passes the receivers' own check within the
/// friend's limit; the same for the preview. Then it stages, writes and sends, and deletes the
/// staged file itself when anything fails before the engine took it (the Linux review's L3).
/// </summary>
public static class PhotoSender
{
    /// <summary>Draws the picked picture with its long side at most <c>side</c> px at JPEG quality <c>quality</c>; null when it could not.</summary>
    public delegate Task<byte[]?> Encode(int side, int quality, CancellationToken ct);

    /// <summary>The photo that travels: the first step that fits <paramref name="limit"/> and passes the check; null when none does.</summary>
    public static async Task<CheckedJpeg?> MakePhotoAsync(Encode encode, int limit, CancellationToken ct = default)
    {
        foreach ((int side, int quality) in PhotoRules.SendSteps)
        {
            ct.ThrowIfCancellationRequested();
            byte[]? encoded = await encode(side, quality, ct).ConfigureAwait(false);
            if (encoded is null) return null;
            byte[]? ready = JpegCheck.ForSending(encoded);
            if (ready is null || ready.Length > limit) continue;
            CheckedJpeg? photo = CheckedJpeg.From(ready, JpegLimits.Photo, out _);
            if (photo is not null) return photo;
        }
        return null;
    }

    /// <summary>The preview: 32 px on its long side at qualities 40 down to 1, then 16 px; null when none passes the preview check.</summary>
    public static async Task<CheckedJpeg?> MakePreviewAsync(Encode encode, CancellationToken ct = default)
    {
        foreach (int side in PhotoRules.PreviewSides)
        {
            foreach (int quality in PhotoRules.PreviewQualities)
            {
                ct.ThrowIfCancellationRequested();
                byte[]? encoded = await encode(side, quality, ct).ConfigureAwait(false);
                if (encoded is null) return null;
                byte[]? ready = JpegCheck.ForSending(encoded);
                if (ready is null) continue;
                CheckedJpeg? preview = CheckedJpeg.From(ready, JpegLimits.PhotoPreview, out _);
                if (preview is not null) return preview;
            }
        }
        return null;
    }

    /// <summary>
    /// Your picture made to travel (the iPhone's and Mac's PicturePrep, the Linux app's
    /// make_picture): the square under Move and zoom's round window drawn at each of
    /// <see cref="PictureRules.Steps"/> until its JPEG, made ready to travel, fits 60,000 bytes; that
    /// one must pass the check its friends' apps make, and so must its preview (32 px, then 16, at
    /// falling qualities). Null when it could not be drawn, or none passes.
    /// </summary>
    public static async Task<(CheckedJpeg Picture, CheckedJpeg Preview)?> MakePictureAsync(Encode encode, CancellationToken ct = default)
    {
        foreach ((int side, int quality) in PictureRules.Steps())
        {
            ct.ThrowIfCancellationRequested();
            byte[]? encoded = await encode(side, quality, ct).ConfigureAwait(false);
            if (encoded is null) return null;
            byte[]? ready = JpegCheck.ForSending(encoded);
            if (ready is null) return null;
            if (ready.Length > PictureRules.PictureMaxBytes) continue;
            CheckedJpeg? picture = PictureRules.CheckPicture(ready, out _);
            if (picture is null) return null;
            foreach (int previewSide in PhotoRules.PreviewSides)
            {
                foreach (int previewQuality in PhotoRules.PreviewQualities)
                {
                    ct.ThrowIfCancellationRequested();
                    byte[]? small = await encode(previewSide, previewQuality, ct).ConfigureAwait(false);
                    if (small is null) return null;
                    byte[]? smallReady = JpegCheck.ForSending(small);
                    if (smallReady is null) continue;
                    CheckedJpeg? preview = PictureRules.CheckPreview(smallReady, out _);
                    if (preview is not null) return (picture, preview);
                }
            }
            return null;
        }
        return null;
    }

    /// <summary>
    /// Sends the photo with what was typed as its caption (trimmed, cut at 2,000 UTF-8 bytes): it
    /// stages a file, writes the photo there and calls attachments.send. The row comes back at once.
    /// </summary>
    public static async Task<Message> SendAsync(IRavenEngine engine, string address, CheckedJpeg photo, CheckedJpeg preview, string typedCaption,
        CancellationToken ct = default)
    {
        string path = await engine.AttachmentsStageAsync(ct).ConfigureAwait(false);
        try
        {
            await File.WriteAllBytesAsync(path, photo.ToArray(), ct).ConfigureAwait(false);
            return await engine.AttachmentsSendPhotoAsync(address, path, PhotoRules.Caption(typedCaption),
                Convert.ToBase64String(preview.ToArray()), photo.Shape.Width, photo.Shape.Height, ct).ConfigureAwait(false);
        }
        catch
        {
            // The engine deletes it in every outcome of attachments.send; a failure before that is ours.
            TryDelete(path);
            throw;
        }
    }

    /// <summary>The words when no step made a photo: Raven could not read this photo. Try another one.</summary>
    public static string NotReadableText => WindowsText.Get("windows.photo.notReadableTry");

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Gone already, or held: the engine's staging folder is cleared by the engine.
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
