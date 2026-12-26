using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Raven.Windows.Core.Text;

namespace Raven.Windows.Core.ViewModels;

/// <summary>
/// Older messages, page by page: a chat opens with its newest page, and when the person scrolls up
/// near its top the page before is read and put above, until there is none. One page at a time; a
/// page that comes after another chat opened is dropped; after a failure the next one is asked for
/// only when the person has left the top and come back.
/// </summary>
/// <typeparam name="TMessage">A friend's message or a group's.</typeparam>
public sealed class HistoryPages<TMessage>
{
    /// <summary>How many messages one page has (the engine gives fewer only when no older ones are left).</summary>
    public const int PageSize = 100;

    /// <summary>How near the top, in points, the next page is read: soon enough that scrolling seldom stops there.</summary>
    public const double NearTop = 600;

    private readonly Func<TMessage, string> _id;
    private readonly Func<TMessage, long> _atMs;
    private int _version;
    private bool _reading;
    private bool _failed;

    public HistoryPages(Func<TMessage, string> id, Func<TMessage, long> atMs)
    {
        _id = id;
        _atMs = atMs;
    }

    /// <summary>The chat's newest page is shown.</summary>
    public bool IsOpen { get; private set; }

    /// <summary>There may be messages before the oldest one shown.</summary>
    public bool HasOlder { get; private set; }

    /// <summary>The newest page was read and is shown: <paramref name="count"/> messages.</summary>
    public void Opened(int count)
    {
        Forget();
        IsOpen = true;
        HasOlder = count >= PageSize;
    }

    /// <summary>The chat's rows went (another chat, a cleared one).</summary>
    public void Forget()
    {
        _version++;
        _reading = false;
        _failed = false;
        IsOpen = false;
        HasOlder = false;
    }

    /// <summary>The chat stands at <paramref name="offset"/> points from its top: is the page before wanted now?</summary>
    public bool Wants(double offset)
    {
        if (offset <= NearTop) return HasOlder && !_reading && !_failed;
        _failed = false;
        return false;
    }

    /// <summary>
    /// Reads the page before the oldest message of <paramref name="shown"/>: the messages not shown
    /// yet, oldest first (none when there is no older one, or when the chat changed meanwhile).
    /// </summary>
    /// <param name="shown">The messages shown, asked again after the page came.</param>
    /// <param name="read">Reads one page: the messages before an id, at most so many.</param>
    public async Task<IReadOnlyList<TMessage>> ReadAsync(Func<IEnumerable<TMessage>> shown, Func<string, int, Task<IReadOnlyList<TMessage>>> read)
    {
        TMessage[] now = shown().ToArray();
        if (!HasOlder || _reading || now.Length == 0) return Array.Empty<TMessage>();
        int version = _version;
        _reading = true;
        try
        {
            IReadOnlyList<TMessage> page = await read(_id(now.MinBy(_atMs)!), PageSize);
            if (version != _version) return Array.Empty<TMessage>();
            HashSet<string> known = shown().Select(_id).ToHashSet(StringComparer.Ordinal);
            List<TMessage> older = page.Where(m => !known.Contains(_id(m))).OrderBy(_atMs).ToList();
            HasOlder = page.Count >= PageSize && older.Count > 0;
            return older;
        }
        catch (Exception)
        {
            if (version != _version) return Array.Empty<TMessage>(); // nobody waits for it any more
            _failed = true;
            throw;
        }
        finally
        {
            if (version == _version) _reading = false;
        }
    }

    /// <summary>
    /// Whether a line with its day stands above each message of a page put above the chat; the first
    /// one always has it.
    /// </summary>
    public IReadOnlyList<bool> DayLines(IReadOnlyList<TMessage> page, TimeZoneInfo? zone = null)
        => page.Select((m, i) => i == 0 || RelativeTime.DifferentDays(_atMs(page[i - 1]), _atMs(m), zone)).ToList();
}
