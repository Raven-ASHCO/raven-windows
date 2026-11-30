using System;
using System.Threading.Tasks;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Text;

namespace Raven.Windows.Core.ViewModels;

/// <summary>
/// The Locked screen, for both locks (API.md, "Security, Lock and updates"):
/// <list type="bullet">
/// <item>`raven lock` stopped Raven (profile.state "locked"): Unlock is privacy.unlock.</item>
/// <item>Lock v2 holds it (profile.state "locked" with lock_v2, or lock.state locked): the
/// background program keeps running without its keys; Unlock is lock.unlock, with the Raven
/// passphrase when the profile has one. The passphrase goes only to the engine.</item>
/// </list>
/// The window shows the screen at once with what it knew when the lock was seen, before any
/// further engine call; <see cref="LearnAsync"/> then asks the engine which lock it is, so a
/// Lock v2 lock seen at start or as a bare PROFILE_LOCKED still gets the Unlock that opens it.
/// </summary>
public sealed class LockedViewModel
{
    private readonly IRavenEngine _engine;
    private bool _busy;

    /// <param name="lockV2">The Lock v2 state when the window knew Lock v2 holds Raven; null for a
    /// `raven lock`, or when the window did not know which lock it is.</param>
    public LockedViewModel(IRavenEngine engine, LockState? lockV2)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        LockV2 = lockV2;
    }

    /// <summary>What the window knows when Lock v2 holds Raven and lock.state was not read yet.</summary>
    public static LockState Held() => new() { Available = true, Supported = true, Locked = true };

    public event Action? Changed;

    /// <summary>The Lock v2 state; null while the lock is a `raven lock` (or not known yet).</summary>
    public LockState? LockV2 { get; private set; }

    public bool IsLockV2 => LockV2 is not null;

    /// <summary>Lock v2 asks for the Raven passphrase unless the engine says the profile has none.</summary>
    public bool AsksPassphrase => LockV2 is { HasPassphrase: not false };

    /// <summary>Why the last Unlock did not open Raven; null after a good one.</summary>
    public ErrorInfo? Error { get; private set; }

    /// <summary>
    /// Asks which lock holds Raven: profile.state (lock_v2) when the window did not know, then
    /// lock.state, for whether the profile has a Raven passphrase. A failure keeps what the window
    /// knew; Unlock then says what is wrong.
    /// </summary>
    public async Task LearnAsync()
    {
        try
        {
            if (LockV2 is null)
            {
                ProfileState profile = await _engine.ProfileStateAsync();
                if (profile.State != ProfileStates.Locked || !profile.LockV2) return;
                LockV2 = Held();
            }
            LockState state = await _engine.LockStateAsync();
            if (state.Locked) LockV2 = state;
        }
        catch (RavenException)
        {
            // Keep what the window knew.
        }
        finally
        {
            Changed?.Invoke();
        }
    }

    /// <summary>
    /// Unlock: lock.unlock for Lock v2, else privacy.unlock. True when Raven is open afterwards.
    /// Otherwise <see cref="Error"/> says why: the engine's words (a wrong or missing passphrase,
    /// too many tries), or error.profileLocked when the lock stayed. privacy.unlock clears only a
    /// `raven lock`: when it answers that Lock v2 still holds Raven, the screen turns to Lock v2's
    /// Unlock.
    /// </summary>
    public async Task<bool> UnlockAsync(string? passphrase)
    {
        if (_busy) return false;
        _busy = true;
        Error = null;
        try
        {
            if (LockV2 is not null)
            {
                LockState state = await _engine.LockUnlockAsync(string.IsNullOrEmpty(passphrase) ? null : passphrase);
                LockV2 = state;
                if (!state.Locked) return true;
                Error = StillLocked("lock.unlock answered locked");
                return false;
            }

            ProfileState profile = await _engine.PrivacyUnlockAsync();
            if (profile.State == ProfileStates.Ready) return true;
            if (profile.State == ProfileStates.Locked)
            {
                if (profile.LockV2) LockV2 = await LockStateOrHeldAsync();
                Error = StillLocked(profile.LockV2 ? "privacy.unlock: Lock v2 holds the profile" : "privacy.unlock answered locked");
                return false;
            }
            Error = new ErrorInfo(RavenErrorCodes.ProfileUnreadable,
                string.IsNullOrWhiteSpace(profile.Reason) ? Loc.Get("error.badResponse") : profile.Reason,
                "privacy.unlock = " + profile.State);
            return false;
        }
        catch (Exception ex)
        {
            Error = ErrorInfo.From(ex);
            return false;
        }
        finally
        {
            _busy = false;
            Changed?.Invoke();
        }
    }

    private async Task<LockState> LockStateOrHeldAsync()
    {
        try
        {
            LockState state = await _engine.LockStateAsync();
            return state.Locked ? state : Held();
        }
        catch (RavenException)
        {
            return Held();
        }
    }

    private static ErrorInfo StillLocked(string detail)
        => new(RavenErrorCodes.ProfileLocked, Loc.Get("error.profileLocked"), detail);
}
