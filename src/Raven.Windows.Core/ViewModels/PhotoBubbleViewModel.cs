using System;
using System.Threading;
using System.Threading.Tasks;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Media;
using Raven.Windows.Core.Text;

namespace Raven.Windows.Core.ViewModels;

/// <summary>
/// One message row that carries an attachment, without WinUI: what the bubble shows (the photo,
/// its preview while it comes, or plain words), its caption and the caption's direction, the room
/// it takes, how far its bytes are, what a screen reader says, and reading its bytes, checked,
/// for the decoder. The view decodes the CheckedJpeg it gets here at the bubble's size, keeps the
/// pixels only in the MediaKeeper, and reads a photo only while its bubble is in sight. The UI
/// thread owns it: its calls stay on the thread that made them.
/// </summary>
public sealed class PhotoBubbleViewModel
{
    private readonly string _from;
    private CheckedJpeg? _preview;
    private bool _previewRead;

    /// <param name="message">The row (kept and updated by attachment events).</param>
    /// <param name="from">The friend's name, for "Photo from Ali"; empty for yours.</param>
    public PhotoBubbleViewModel(Message message, string from)
    {
        Message = message ?? throw new ArgumentNullException(nameof(message));
        _from = from ?? "";
        Content = RowContent.Of(message);
    }

    /// <summary>The row, its photo, its state or its progress changed.</summary>
    public event Action? Changed;

    public Message Message { get; }

    public bool Mine => Message.IsOutgoing;

    public Attachment? Attachment => Message.Attachment;

    public RowContent Content { get; private set; }

    /// <summary>The bubble shows a photo (or its preview); else plain words (<see cref="RowContent"/>).</summary>
    public bool ShowsPhoto => Content.Kind == RowContentKind.Photo;

    /// <summary>The caption under the photo, or the words in its place.</summary>
    public string Caption => Content.Caption;

    /// <summary>The caption reads from right to left: the view sets the text direction once, and nothing else.</summary>
    public bool CaptionRightToLeft => PhotoRules.RightToLeft(Caption);

    /// <summary>The room the photo takes in the chat, in points.</summary>
    public (int Width, int Height) Size => PhotoRules.BubbleSize(Attachment?.Width ?? 0, Attachment?.Height ?? 0);

    /// <summary>Its bytes are on their way: the progress ring shows.</summary>
    public bool IsMoving => ShowsPhoto && Attachment is not null && PhotoRules.IsMoving(Attachment.State);

    /// <summary>How far its bytes are, 0 to 1.</summary>
    public double Progress => Attachment is null ? 0.0 : PhotoRules.Fraction(Attachment);

    /// <summary>The state the row's status shows (not sent when its photo was not).</summary>
    public string ShownState => PhotoRules.ShownState(Message);

    /// <summary>The engine gives its bytes: yours always, a friend's once ready. Opening the viewer needs this.</summary>
    public bool CanRead => ShowsPhoto && Attachment is not null && PhotoRules.Readable(Mine, Attachment.State);

    /// <summary>What a screen reader says for the row, before its time and status.</summary>
    public string Spoken => Content.Spoken(Attachment, Mine, _from);

    /// <summary>The row as Message details quotes it.</summary>
    public string Quoted => Content.Quoted();

    /// <summary>The row's preview, checked (read from the row once); null when it has none that passes.</summary>
    public CheckedJpeg? Preview
    {
        get
        {
            if (!_previewRead && ShowsPhoto && Attachment is not null)
            {
                _preview = PhotoRules.PreviewOf(Attachment);
                _previewRead = true;
            }
            return _preview;
        }
    }

    /// <summary>An attachment event: true when it was this row's photo (then the bubble follows).</summary>
    public bool Apply(RavenEvent e)
    {
        if (!PhotoRules.ApplyEvent(Message, e)) return false;
        Content = RowContent.Of(Message);
        Changed?.Invoke();
        return true;
    }

    /// <summary>
    /// The photo's bytes, whole and checked, for the decoder; null when it is not readable now
    /// (the bubble keeps its preview and asks again when next in sight), or when they fail the
    /// check (the bubble then shows words instead, as it does for a photo that is gone). A lock
    /// (PROFILE_LOCKED) is thrown on, for the caller to drop every image.
    /// </summary>
    public async Task<CheckedJpeg?> ReadAsync(IRavenEngine engine, CancellationToken ct = default)
    {
        if (!CanRead) return null;
        string id = Attachment!.Id;
        byte[] bytes;
        try
        {
            bytes = await engine.AttachmentsReadAllAsync(id, PhotoRules.PhotoMaxBytes, ct);
        }
        catch (RavenException e) when (e.Code == RavenErrorCodes.AttachmentGone)
        {
            Show(RowContent.NoPhoto(WindowsText.Get("windows.photo.gone"), Message.Text));
            return null;
        }
        catch (RavenException e) when (e.Code == RavenErrorCodes.AttachmentBad)
        {
            Refuse();
            return null;
        }
        catch (RavenException e) when (!MediaKeeper<object>.IsLockSignal(e))
        {
            // Not readable now (the engine busy, more bytes than a photo has): asked again when next in sight.
            return null;
        }
        CheckedJpeg? photo = CheckedJpeg.From(bytes, JpegLimits.Photo, out _);
        if (photo is null) Refuse();
        return photo;
    }

    /// <summary>The photo failed the check or its decoder (or the decoder said other sides than the check read): words instead.</summary>
    public void Refuse() => Show(RowContent.Refused(Message.Text));

    /// <summary>A lock: the preview read from the row goes too.</summary>
    public void Drop()
    {
        _preview = null;
        _previewRead = false;
    }

    private void Show(RowContent content)
    {
        Content = content;
        _preview = null;
        _previewRead = true;
        Changed?.Invoke();
    }
}
