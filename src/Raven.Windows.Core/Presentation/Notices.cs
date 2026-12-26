using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Text;

namespace Raven.Windows.Core.Presentation;

/// <summary>
/// The notice for a new message (DESIGN.md, "New message notice"), without WinUI. It says that a
/// message came in and nothing more: no name and no words, so nothing of a chat reaches Windows'
/// notification centre or the lock screen. The rule is the Linux and the Mac app's: one notice at a
/// time, at most one every 30 seconds, and none while Raven is in front.
/// </summary>
public static class Notices
{
    /// <summary>The whole notice.</summary>
    public static string Text => Loc.Get("notice.title");

    /// <summary>A message someone else wrote to you: a friend's, or a group's that is not yours (one of yours from the terminal app is none).</summary>
    public static bool IsForYou(RavenEvent e) => e.Kind switch
    {
        EventKinds.Incoming => e.Message is not { IsOutgoing: true },
        EventKinds.GroupMessage => e.GroupMessage is { Mine: false },
        _ => false,
    };
}

/// <summary>Decides when a notice is shown and when it is taken away. The time is any clock that only moves forward.</summary>
public sealed class NoticeGate
{
    /// <summary>The shortest time between two notices: a burst of messages is one.</summary>
    public const long GapMs = 30_000;

    private long? _last;
    private bool _shown;

    /// <summary>A message for you came in. True: show the notice now.</summary>
    /// <param name="on">Settings &gt; General &gt; Show a notice for new messages.</param>
    /// <param name="inFront">Raven's window is the one in front.</param>
    /// <param name="nowMs">The time.</param>
    public bool Message(bool on, bool inFront, long nowMs)
    {
        if (!on || inFront) return false;
        if (_last is long last && nowMs - last < GapMs) return false;
        _last = nowMs;
        _shown = true;
        return true;
    }

    /// <summary>Raven is in front, or notices were switched off. True: take the notice away. The next message is not held back.</summary>
    public bool Seen()
    {
        _last = null;
        bool shown = _shown;
        _shown = false;
        return shown;
    }
}
