using System;
using System.Collections.Generic;
using Raven.Windows.Core.Engine;

namespace Raven.Windows.Core.Media;

/// <summary>
/// Every decoded photo and picture the app holds, in memory only, and the one place a lock drops
/// them. A lock from any source (Lock now here, the terminal app or the tray, a poll that says
/// <c>locked</c>, any call answered PROFILE_LOCKED, the profile found locked) calls
/// <see cref="Lock"/>: the bubbles' photos and the avatars' pictures go at once, every photo window
/// closes (<see cref="Dropped"/>), and a decode or a Save that began before the lock is thrown away
/// when it ends (<see cref="Generation"/>). The Linux reviews' M1 (the memory limit is a real
/// limit), M2 (a lock seen by the poll drops the images, the bubbles' too) and L2 (Save checks the
/// lock right before it writes). Not thread safe: the UI thread owns it.
/// </summary>
public sealed class MediaKeeper<TImage>
{
    public MediaKeeper(long bubbleLimit = PhotoRules.BubbleMemory, long pictureLimit = PictureRules.Memory)
    {
        Bubbles = new PhotoMemory<TImage>(bubbleLimit);
        Pictures = new PictureStore<TImage>(pictureLimit);
    }

    /// <summary>The chat bubbles' photos, decoded at the bubble's size, by attachment id.</summary>
    public PhotoMemory<TImage> Bubbles { get; }

    /// <summary>The avatars' pictures and previews, by owner and seq.</summary>
    public PictureStore<TImage> Pictures { get; }

    public bool IsLocked { get; private set; }

    /// <summary>Changes at every lock: work that began under another generation keeps nothing.</summary>
    public long Generation { get; private set; }

    /// <summary>Raised at each lock, after every image went: each photo window closes and each bubble shows its preview again.</summary>
    public event Action? Dropped;

    /// <summary>Drops every decoded image at once. Called again while locked it drops again (nothing should be there).</summary>
    public void Lock()
    {
        IsLocked = true;
        Generation++;
        Bubbles.Clear();
        Pictures.Clear();
        Dropped?.Invoke();
    }

    /// <summary>
    /// Unlocked again. The generation moves on here too, so work whose generation was read while
    /// locked keeps nothing after the unlock either (defence in depth: the engine refuses reads
    /// while locked).
    /// </summary>
    public void Unlock()
    {
        IsLocked = false;
        Generation++;
    }

    /// <summary>Not locked, and no lock came since <paramref name="generation"/> was read.</summary>
    public bool StillCurrent(long generation) => !IsLocked && generation == Generation;

    /// <summary>Keeps a bubble's decoded photo, unless a lock came while it was decoded. True when the memory holds it now.</summary>
    public bool KeepBubble(string id, TImage image, long cost, long generation) => KeepBubble(id, image, cost, generation, out _);

    /// <summary>
    /// Keeps a bubble's decoded photo (or preview), unless a lock came while it was decoded; true
    /// when the memory holds it now (one larger than the whole limit is not kept, and no bubble
    /// may show it). <paramref name="gone"/> names what the memory let go of to make room: every
    /// bubble that shows one of them lets go of it too, so the limit counts every image the
    /// bubbles hold (the Linux review's M1).
    /// </summary>
    public bool KeepBubble(string id, TImage image, long cost, long generation, out IReadOnlyList<string> gone)
    {
        gone = Array.Empty<string>();
        if (!StillCurrent(generation)) return false;
        gone = Bubbles.Insert(id, image, cost);
        return Bubbles.Contains(id);
    }

    /// <summary>Keeps an avatar's decoded picture, unless a lock came while it was decoded. True when the store holds it now.</summary>
    public bool KeepPicture(TImage image, PictureOwner owner, long seq, int side, long cost, long generation)
        => KeepPicture(image, owner, seq, side, cost, generation, out _);

    /// <summary>
    /// The same, and <paramref name="gone"/> names the owners whose pictures the store let go of
    /// to make room: their avatars show the preview or the letter again.
    /// </summary>
    public bool KeepPicture(TImage image, PictureOwner owner, long seq, int side, long cost, long generation,
        out IReadOnlyList<PictureOwner> gone)
    {
        gone = Array.Empty<PictureOwner>();
        if (!StillCurrent(generation)) return false;
        gone = Pictures.Insert(image, owner, seq, side, cost);
        return Pictures.TryImage(owner, seq, out _);
    }

    /// <summary>Keeps an avatar's decoded preview (its bytes of pixels counted), unless a lock came while it was decoded. True when the store holds it now.</summary>
    public bool KeepPicturePreview(TImage image, PictureOwner owner, long seq, long cost, long generation)
    {
        if (!StillCurrent(generation)) return false;
        Pictures.InsertPreview(image, owner, seq, cost);
        return Pictures.TryPreview(owner, seq, out _);
    }

    /// <summary>Save asks this right before it writes the copy: nothing is written while locked, or after a lock that came during the save.</summary>
    public bool MaySave(long generation) => StillCurrent(generation);

    /// <summary>The poll says Lock v2 holds the profile.</summary>
    public static bool IsLockSignal(EventsPage page) => page.Locked;

    /// <summary>Any call answered PROFILE_LOCKED.</summary>
    public static bool IsLockSignal(Exception error) => error is RavenException { Code: RavenErrorCodes.ProfileLocked };

    public static bool IsLockSignal(LockState state) => state.Locked;

    public static bool IsLockSignal(ProfileState state) => state.State == ProfileStates.Locked;
}
