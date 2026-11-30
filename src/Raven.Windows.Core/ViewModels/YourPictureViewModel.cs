using System;
using System.Threading;
using System.Threading.Tasks;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Media;
using Raven.Windows.Core.Text;

namespace Raven.Windows.Core.ViewModels;

/// <summary>
/// Settings, General, Your picture (API.md, "Your picture"), without WinUI; the Linux app's
/// Pictures service and its card. Only where the engine has pictures (picture.mine answered): off,
/// the card is hidden and avatars show only letters. What the card shows: your avatar large, what a
/// picture is and who sees it, Choose photo (resting at the day's limit), Remove picture (asked
/// first, in the card; always possible, also at the limit), how many friends have it, and why the
/// last change did not happen. A lock drops everything (<see cref="Lock"/>): answers from before it
/// are thrown away when they come. The UI thread owns it: its calls stay on the thread that made them.
/// </summary>
public sealed class YourPictureViewModel
{
    private readonly IRavenEngine _engine;
    private long _epoch;

    public YourPictureViewModel(IRavenEngine engine)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
    }

    /// <summary>Anything the card shows changed.</summary>
    public event Action? Changed;

    /// <summary>What picture.mine last said; null: pictures are off (or not known yet), and the card is hidden.</summary>
    public PictureMine? Mine { get; private set; }

    /// <summary>A failure other than "not in this engine": ask again at the next reload of the rows.</summary>
    public bool AskAgain { get; private set; }

    /// <summary>The chosen photo is being made ready for Move and zoom.</summary>
    public bool Preparing { get; private set; }

    /// <summary>picture.set or picture.clear is on its way.</summary>
    public bool Setting { get; private set; }

    /// <summary>"Remove your picture?" was asked.</summary>
    public bool Asking { get; private set; }

    /// <summary>Why the last change did not happen, in the engine's words (or the app's own, for a photo it could not use).</summary>
    public string? Problem { get; private set; }

    public bool On => Mine is not null;

    public bool CardVisible => On;

    public bool HasPicture => Mine?.Set == true;

    public bool Busy => Preparing || Setting;

    /// <summary>A picture can still be set today (three a day).</summary>
    public bool CanSet => Mine is { ChangesLeft: > 0 };

    /// <summary>The question in the card shows (only while a picture is set).</summary>
    public bool QuestionVisible => Asking && HasPicture;

    public bool ChooseEnabled => CanSet && !Busy && !QuestionVisible;

    public bool RemoveVisible => HasPicture;

    public bool RemoveEnabled => !Busy && !QuestionVisible;

    /// <summary>The spinner over your avatar.</summary>
    public bool SpinnerVisible => Busy;

    public string Title => WindowsText.Get("windows.picture.title");

    public string Explain => WindowsText.Get("windows.picture.explain");

    public string ChooseText => WindowsText.Get("windows.photo.choose");

    public string RemoveText => WindowsText.Get("windows.picture.remove");

    public string RemoveTitle => WindowsText.Get("windows.picture.removeTitle");

    public string RemoveBody => WindowsText.Get("windows.picture.removeBody");

    /// <summary>The cancel button of the question: the shared word.</summary>
    public string KeepText => Loc.Get("common.cancel");

    /// <summary>What a screen reader hears for your large avatar: that a picture is set; else nothing more than its letter.</summary>
    public string AvatarName => HasPicture ? Title : "";

    /// <summary>What a screen reader hears after Choose photo: the day's limit, when reached.</summary>
    public string ChooseDescription => LimitLine ?? "";

    public string? HaveItLine => Mine is null ? null : PictureRules.HaveItLine(Mine);

    public string? LimitLine => Mine is null ? null : PictureRules.LimitLine(Mine);

    /// <summary>Under the round window of Move and zoom.</summary>
    public string? WillBeSeenLine => Mine is null ? null : PictureRules.WillBeSeenLine(Mine);

    /// <summary>Your avatar's member: your picture once you set one.</summary>
    public ContactPicture? MyMember => Mine is null ? null : PictureRules.MyMember(Mine);

    /// <summary>
    /// Asks for your picture and its counts. Only an engine without pictures is a no
    /// (NOT_AVAILABLE_YET, or it does not know the operation); any other failure keeps the last
    /// answer and asks again later. A lock is thrown on, for the caller to drop every image.
    /// </summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        long epoch = _epoch;
        try
        {
            PictureMine mine = await _engine.PictureMineAsync(ct);
            if (epoch != _epoch) return;
            AskAgain = false;
            Adopt(mine);
        }
        catch (RavenException e) when (e.Code is RavenErrorCodes.NotAvailableYet or RavenErrorCodes.BadRequest)
        {
            if (epoch != _epoch) return;
            AskAgain = false;
            Adopt(null);
        }
        catch (RavenException e) when (!MediaKeeper<object>.IsLockSignal(e))
        {
            if (epoch != _epoch) return;
            AskAgain = true;
            Changed?.Invoke();
        }
    }

    /// <summary>A picture_mine event: true when it was one.</summary>
    public bool Apply(RavenEvent e)
    {
        if (e.Kind != EventKinds.PictureMine || e.Mine is null) return false;
        Adopt(e.Mine);
        return true;
    }

    /// <summary>Choose photo was pressed: the problem shown goes, and so does the question.</summary>
    public bool BeginChoosing()
    {
        if (!On || !CanSet || Busy) return false;
        Problem = null;
        Asking = false;
        Changed?.Invoke();
        return true;
    }

    /// <summary>The chosen photo is being made ready for Move and zoom; the number to pass back to <see cref="Prepared"/>.</summary>
    public long BeginPreparing()
    {
        Preparing = true;
        Changed?.Invoke();
        return _epoch;
    }

    /// <summary>
    /// The chosen photo was made ready (true) or could not be (false: it is no picture Raven can
    /// use). True back when Move and zoom may open: no lock came, and a picture can still be set.
    /// </summary>
    public bool Prepared(long epoch, bool made)
    {
        if (epoch != _epoch) return false;
        Preparing = false;
        bool open = made && CanSet;
        Problem = made ? null : WindowsText.Get("windows.picture.notUsable");
        Changed?.Invoke();
        return open;
    }

    /// <summary>
    /// Use this picture: what Move and zoom made goes to picture.set, if it passes the check its
    /// friends' apps make (else the app says it could not use the photo, and nothing is sent).
    /// True when the picture was set. A lock is thrown on.
    /// </summary>
    public async Task<bool> UseAsync(byte[] jpeg, byte[] preview, CancellationToken ct = default)
    {
        if (Setting || !On) return false;
        if (!PictureRules.Sendable(jpeg, preview))
        {
            Problem = WindowsText.Get("windows.picture.notUsable");
            Changed?.Invoke();
            return false;
        }
        long epoch = _epoch;
        Setting = true;
        Changed?.Invoke();
        PictureMine mine;
        try
        {
            mine = await _engine.PictureSetAsync(jpeg, preview, ct);
        }
        catch (RavenException e) when (!MediaKeeper<object>.IsLockSignal(e))
        {
            if (epoch != _epoch) return false;
            Setting = false;
            await FailedAsync(e, epoch, ct);
            return false;
        }
        catch (OperationCanceledException)
        {
            Settled(epoch);
            throw;
        }
        if (epoch != _epoch) return false;
        Setting = false;
        Problem = null;
        Adopt(mine);
        return mine.Set;
    }

    /// <summary>Remove picture: asks first, in the card.</summary>
    public void AskRemove()
    {
        if (!HasPicture || Busy) return;
        Problem = null;
        Asking = true;
        Changed?.Invoke();
    }

    /// <summary>Cancel on the question, or Escape: the picture stays (focus goes back to Remove picture).</summary>
    public void KeepPicture()
    {
        if (!Asking) return;
        Asking = false;
        Changed?.Invoke();
    }

    /// <summary>
    /// Remove picture, after its question: it goes from this computer, and each friend's Raven
    /// that has it is told to delete it. Always possible, also at the day's limit. A lock is thrown on.
    /// </summary>
    public async Task RemoveAsync(CancellationToken ct = default)
    {
        Asking = false;
        if (!HasPicture || Setting)
        {
            Changed?.Invoke();
            return;
        }
        long epoch = _epoch;
        Setting = true;
        Changed?.Invoke();
        PictureMine mine;
        try
        {
            mine = await _engine.PictureClearAsync(ct);
        }
        catch (RavenException e) when (!MediaKeeper<object>.IsLockSignal(e))
        {
            if (epoch != _epoch) return;
            Setting = false;
            await FailedAsync(e, epoch, ct);
            return;
        }
        catch (OperationCanceledException)
        {
            Settled(epoch);
            throw;
        }
        if (epoch != _epoch) return;
        Setting = false;
        Problem = null;
        Adopt(mine);
    }

    /// <summary>
    /// A lock: what the card knew goes (picture.mine is asked again after the unlock), and answers
    /// from before the lock are dropped when they come. The window closes Move and zoom and the
    /// chooser itself.
    /// </summary>
    public void Lock()
    {
        _epoch++;
        Mine = null;
        AskAgain = false;
        Preparing = false;
        Setting = false;
        Asking = false;
        Problem = null;
        Changed?.Invoke();
    }

    /// <summary>
    /// Why the engine refused, in its own words. At the day's limit the counts are read again and
    /// the card says the limit (its words then stand alone, unless a picture can still be set).
    /// </summary>
    private async Task FailedAsync(RavenException e, long epoch, CancellationToken ct)
    {
        if (e.Code == RavenErrorCodes.ChangeLimit)
        {
            Problem = null;
            Changed?.Invoke();
            await LoadAsync(ct);
            if (epoch != _epoch) return;
            if (CanSet) Problem = e.Message;
        }
        else
        {
            Problem = e.Message;
        }
        Changed?.Invoke();
    }

    /// <summary>A call given up (the window closed): nothing is on its way any more.</summary>
    private void Settled(long epoch)
    {
        if (epoch != _epoch) return;
        Setting = false;
        Changed?.Invoke();
    }

    private void Adopt(PictureMine? mine)
    {
        Mine = mine?.Clone();
        if (!HasPicture) Asking = false;
        Changed?.Invoke();
    }
}
