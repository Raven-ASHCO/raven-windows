using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Raven.Windows.Core.Engine;

namespace Raven.Windows.Core.ViewModels;

/// <summary>
/// Readies the way over Tor to a friend before a message goes (contacts.warm; API.md, "Warm-ups"),
/// as the iPhone app does: when their chat opens (only this computer's side, the friend's Raven sees
/// nothing), and when the person writes to them (the link opens with no message on it, which tells
/// the friend's Raven that you are online). The first message then does not start from nothing.
/// Nothing is sent early. Verified friends only, and nobody waits for the answer.
/// </summary>
public sealed class WarmUps
{
    /// <summary>Writing asks at most this often for one friend (raven-node keeps the same limit).</summary>
    public const long TypingEveryMs = 20_000;

    private readonly IRavenEngine _engine;
    private readonly Dictionary<string, long> _typed = new(StringComparer.Ordinal);

    public WarmUps(IRavenEngine engine) => _engine = engine;

    /// <summary>A friend whose way is readied: the words were checked, and they are not blocked.</summary>
    public static bool For(Contact contact) => contact.Verified && !contact.Blocked;

    /// <summary>Their chat opened (raven-node does it once per 6 minutes).</summary>
    public Task OpenedAsync(Contact contact) => For(contact) ? AskAsync(contact.Address, WarmReasons.Open) : Task.CompletedTask;

    /// <summary>The words in the message box changed: with something to send in it, the way opens.</summary>
    public Task TypedAsync(Contact contact, string words, long nowMs)
    {
        if (!For(contact) || string.IsNullOrWhiteSpace(words)) return Task.CompletedTask;
        if (_typed.TryGetValue(contact.Address, out long last) && nowMs >= last && nowMs - last < TypingEveryMs) return Task.CompletedTask;
        _typed[contact.Address] = nowMs;
        return AskAsync(contact.Address, WarmReasons.Typing);
    }

    /// <summary>A way that could not be readied is no news: the message finds its way when it is sent.</summary>
    private async Task AskAsync(string address, string why)
    {
        try
        {
            await _engine.ContactsWarmAsync(address, why);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Raven: contacts.warm: " + ex.Message);
        }
    }
}
