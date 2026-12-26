using System;
using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Media;
using Raven.Windows.Core.Presentation;
using Raven.Windows.Core.ViewModels;
using Raven.Windows.Helpers;

namespace Raven.Windows.Services;

/// <summary>
/// The app's connection to the engine: cached settings, node status and privacy state, and
/// the event pump (events.poll every 500 ms while the window is shown, every 5 s when only
/// the tray icon is left; API.md).
/// <para>
/// The engine calls themselves run off the UI thread (<see cref="Engine"/> is a
/// <see cref="BackgroundEngine"/>); every <c>await</c> here and in the pages resumes on the
/// UI thread (the DispatcherQueue synchronization context set in Program.Main), so the
/// cached state, the events and the change notifications all happen on the UI thread.
/// </para>
/// </summary>
public sealed class RavenSession
{
    private readonly DispatcherQueueTimer _pollTimer;
    private readonly DispatcherQueue _dispatcher;
    private long _afterSeq;
    private bool _polling;

    public RavenSession(IRavenEngine engine, DispatcherQueue dispatcher)
    {
        _dispatcher = dispatcher;
        // Any call answered PROFILE_LOCKED is a lock, whichever page or photo made it.
        Engine = new LockWatchEngine(engine, OnLockAnswer);
        _pollTimer = dispatcher.CreateTimer();
        _pollTimer.Interval = TimeSpan.FromMilliseconds(MotionTokens.PollWindowMs);
        _pollTimer.IsRepeating = true;
        _pollTimer.Tick += (_, _) => _ = PollOnceAsync();
        Picture = new YourPictureViewModel(Engine);
        Warm = new WarmUps(Engine);
        Chats = new ChatControls(Engine);
        // A lock: what Settings knew of your picture goes, and answers from before it are dropped.
        Media.Dropped += Picture.Lock;
        Avatars = new AvatarPictures(this);
    }

    public IRavenEngine Engine { get; }

    /// <summary>Readies the way over Tor to a friend when their chat opens and when the person writes.</summary>
    public WarmUps Warm { get; }

    /// <summary>Pin, clear, delete, remove the verification, block and remove (a row's menu; it asked first).</summary>
    public ChatControls Chats { get; }

    /// <summary>
    /// Every decoded photo and picture the window holds, in memory only (the bubbles, the viewer,
    /// the avatars). Owned by the UI thread. MainWindow.ShowLocked drops them all at every lock,
    /// whatever its source, and the unlock lets the screens decode again.
    /// </summary>
    public MediaKeeper<ImageSource> Media { get; } = new();

    /// <summary>The pictures in the avatars, friends' and yours (they hold only what <see cref="Media"/> holds).</summary>
    public AvatarPictures Avatars { get; }

    /// <summary>
    /// Your picture (picture.mine and its changes): Settings' card shows it, and your avatars follow
    /// it (<see cref="AvatarPictures"/>). Asked when the chats load, when Settings opens, and again at
    /// the next rows after a failure; the picture_mine event keeps it current.
    /// </summary>
    public YourPictureViewModel Picture { get; }

    public RavenSettings Settings { get; private set; } = new();

    public NodeStatus? Node { get; private set; }

    /// <summary>privacy.state as last read; Available is false until the privacy pack lands, and its rows are not shown then.</summary>
    public PrivacyState Privacy { get; private set; } = new();

    /// <summary>lock.state (Lock v2) as last read; null before the first answer or when it failed.</summary>
    public LockState? LockV2 { get; private set; }

    /// <summary>Lock now works through Lock v2: this build has it and the running background program serves it.</summary>
    public bool CanLockV2 => LockV2 is { Available: true, Supported: true, Locked: false };

    /// <summary>This build can lock at all: without it the tray has no "Lock now".</summary>
    public bool OffersLock => PrivacyPresenter.OffersLock(Privacy, LockV2);

    /// <summary>"Lock now" works at this moment.</summary>
    public bool CanLock => PrivacyPresenter.CanLockNow(Privacy, LockV2);

    /// <summary>When the last real status check succeeded (status_ok), engine clock.</summary>
    public long LastOkMs { get; private set; }

    /// <summary>True when the engine says the background program does not answer.</summary>
    public bool NodeDown { get; private set; }

    public bool IsPolling => _pollTimer.IsRunning;

    /// <summary>One engine event, on the UI thread, in sequence order.</summary>
    public event Action<RavenEvent>? EventReceived;

    /// <summary>Node status or reachability changed.</summary>
    public event Action? NodeChanged;

    /// <summary>The engine dropped events (events.poll answered reset): reload what is on screen.</summary>
    public event Action? Resynced;

    /// <summary>Settings changed (for example Reduced motion).</summary>
    public event Action? SettingsChanged;

    /// <summary>
    /// The profile was found locked while Raven ran: events.poll said so (true: Lock v2, from the
    /// terminal app or the tray), or an op answered PROFILE_LOCKED (false: the Locked page asks
    /// which lock it is). The window shows the Locked screen at once, before any further engine
    /// call, and every chat, dialog, photo and picture on screen goes with it.
    /// </summary>
    public event Action<bool>? LockSeen;

    /// <summary>A page's op answered PROFILE_LOCKED: the same as the poll seeing it.</summary>
    public void ReportLocked() => LockSeen?.Invoke(false);

    /// <summary>
    /// An engine call answered PROFILE_LOCKED (LockWatchEngine): on the UI thread at once, from
    /// another thread (a photo made off it) as soon as the UI thread is free.
    /// </summary>
    private void OnLockAnswer()
    {
        if (_dispatcher.HasThreadAccess) ReportLocked();
        else _dispatcher.TryEnqueue(ReportLocked);
    }

    public static long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public void StartPolling()
    {
        if (!_pollTimer.IsRunning) _pollTimer.Start();
    }

    public void StopPolling() => _pollTimer.Stop();

    /// <summary>Poll fast while the window is visible, slowly from the tray.</summary>
    public void SetWindowVisible(bool visible)
    {
        _pollTimer.Interval = TimeSpan.FromMilliseconds(visible ? MotionTokens.PollWindowMs : MotionTokens.PollTrayMs);
    }

    public async Task RefreshSettingsAsync()
    {
        Settings = await Engine.SettingsGetAsync();
        Motion.AppReducedMotion = Settings.ReducedMotion;
        SettingsChanged?.Invoke();
    }

    /// <summary>This app's own preferences changed (Show technical details): the screens re-render as for a settings change.</summary>
    public void NotifyPrefsChanged() => SettingsChanged?.Invoke();

    /// <summary>Changes some settings (only the given fields) and keeps the cache in step.</summary>
    public async Task<RavenSettings> UpdateSettingsAsync(JsonObject partial)
    {
        Settings = await Engine.SettingsSetAsync(partial);
        Motion.AppReducedMotion = Settings.ReducedMotion;
        SettingsChanged?.Invoke();
        return Settings;
    }

    /// <summary>
    /// Reads privacy.state. A failure counts as "not available", so the privacy actions are not
    /// shown rather than offering something that cannot work.
    /// </summary>
    public async Task<PrivacyState> RefreshPrivacyAsync()
    {
        try
        {
            Privacy = await Engine.PrivacyStateAsync();
        }
        catch (RavenException ex)
        {
            Debug.WriteLine($"Raven: privacy.state failed: {ex.Code} {ex.Detail}");
            Privacy = new PrivacyState();
        }
        return Privacy;
    }

    /// <summary>
    /// Reads lock.state. A failure (no profile yet, an older engine) counts as "no Lock v2", so
    /// Lock now stays with the privacy pack's rule.
    /// </summary>
    public async Task<LockState?> RefreshLockAsync()
    {
        try
        {
            LockV2 = await Engine.LockStateAsync();
        }
        catch (RavenException ex)
        {
            Debug.WriteLine($"Raven: lock.state failed: {ex.Code} {ex.Detail}");
            LockV2 = null;
        }
        return LockV2;
    }

    /// <summary>A lock.* answer the pages got (Lock now, Unlock).</summary>
    public void SetLock(LockState state) => LockV2 = state;

    /// <summary>After privacy.erase the engine starts over: forget the cached state and event position.</summary>
    public void ResetAfterErase()
    {
        StopPolling();
        _afterSeq = 0;
        Node = null;
        LastOkMs = 0;
        NodeDown = false;
        Privacy = new PrivacyState();
        LockV2 = null;
    }

    public async Task RefreshNodeAsync()
    {
        try
        {
            SetNode(await Engine.NodeStatusAsync());
        }
        catch (RavenException ex)
        {
            Debug.WriteLine($"Raven: node.status failed: {ex.Code} {ex.Detail}");
            NodeDown = true;
            NodeChanged?.Invoke();
        }
    }

    public void SetNode(NodeStatus status)
    {
        Node = status;
        NodeDown = !status.Running;
        if (status.LastOkMs > LastOkMs) LastOkMs = status.LastOkMs;
        NodeChanged?.Invoke();
    }

    private async Task PollOnceAsync()
    {
        if (_polling) return;
        _polling = true;
        try
        {
            EventsPage page = await Engine.EventsPollAsync(_afterSeq);
            // While Lock v2 holds the profile the poll brings no events and says so (API.md).
            if (page.Locked)
            {
                LockSeen?.Invoke(true);
                return;
            }
            // After a reset the engine's seq is the one to continue from (API.md, "Events").
            if (page.Seq > _afterSeq || page.Reset) _afterSeq = page.Seq;
            if (NodeDown && Node is { Running: true })
            {
                NodeDown = false;
                NodeChanged?.Invoke();
            }
            foreach (RavenEvent e in page.Events)
            {
                if (e.Seq <= 0) continue;
                Apply(e);
                EventReceived?.Invoke(e);
            }
            if (page.Reset) Resynced?.Invoke();
        }
        catch (RavenException ex)
        {
            Debug.WriteLine($"Raven: events.poll failed: {ex.Code} {ex.Detail}");
            if (ex.Code == RavenErrorCodes.ProfileLocked)
            {
                LockSeen?.Invoke(false);
                return;
            }
            if (ex.Code == RavenErrorCodes.NodeNotRunning && !NodeDown)
            {
                NodeDown = true;
                NodeChanged?.Invoke();
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Raven: events.poll failed: " + ex);
        }
        finally
        {
            _polling = false;
        }
    }

    private void Apply(RavenEvent e)
    {
        switch (e.Kind)
        {
            case EventKinds.StatusOk:
                LastOkMs = e.AtMs;
                if (NodeDown)
                {
                    NodeDown = false;
                    NodeChanged?.Invoke();
                }
                break;
            case EventKinds.Node when e.Status is not null:
                SetNode(e.Status);
                break;
        }
    }
}
