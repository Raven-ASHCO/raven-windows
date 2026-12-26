using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.ViewModels;

namespace Raven.Windows.Tests;

/// <summary>Older messages come page by page, once each, and never into another chat.</summary>
[TestClass]
public sealed class HistoryPagesTests
{
    private const long Minute = 60_000L;
    private const int Page = HistoryPages<Message>.PageSize;

    private static Message Row(int n) => new() { Id = "m" + n, AtMs = n * Minute };

    /// <summary>The engine's messages.history: the messages before an id, the newest <paramref name="limit"/> of them (an id it does not know cuts nothing).</summary>
    private static IReadOnlyList<Message> History(IReadOnlyList<Message> all, string? before, int limit)
    {
        int cut = before is null ? -1 : all.ToList().FindIndex(m => m.Id == before);
        List<Message> older = (cut < 0 ? all : all.Take(cut)).ToList();
        return older.Skip(Math.Max(0, older.Count - limit)).ToList();
    }

    [TestMethod]
    public async Task EveryPageComesOnce_UntilThereIsNone()
    {
        List<Message> all = Enumerable.Range(1, 2 * Page + 30).Select(Row).ToList();
        var pages = new HistoryPages<Message>(m => m.Id, m => m.AtMs);
        Assert.IsFalse(pages.Wants(0), "nothing before the newest page is shown");
        List<Message> shown = History(all, null, Page).ToList();
        pages.Opened(shown.Count);
        Assert.IsFalse(pages.Wants(HistoryPages<Message>.NearTop + 1), "not before the person is near the top");

        int reads = 0;
        while (pages.Wants(0))
        {
            IReadOnlyList<Message> older = await pages.ReadAsync(() => shown, (before, limit) => Task.FromResult(History(all, before, limit)));
            shown.InsertRange(0, older);
            reads++;
        }
        Assert.AreEqual(2, reads);
        CollectionAssert.AreEqual(all.Select(m => m.Id).ToArray(), shown.Select(m => m.Id).ToArray());
        Assert.AreEqual(0, (await pages.ReadAsync(() => shown, (_, _) => throw new InvalidOperationException("nothing to read"))).Count);
    }

    [TestMethod]
    public void AShortChatHasNoOlderPage()
    {
        var pages = new HistoryPages<Message>(m => m.Id, m => m.AtMs);
        pages.Opened(Page - 1);
        Assert.IsTrue(pages.IsOpen);
        Assert.IsFalse(pages.Wants(0));
    }

    [TestMethod]
    public async Task AnAnswerWithNothingNewIsTheEnd()
    {
        // The oldest message shown is not in the engine's history any more: it answers its newest page.
        List<Message> all = Enumerable.Range(1, Page).Select(Row).ToList();
        var pages = new HistoryPages<Message>(m => m.Id, m => m.AtMs);
        pages.Opened(Page);
        List<Message> shown = all.Prepend(new Message { Id = "gone", AtMs = 1 }).ToList();
        Assert.AreEqual(0, (await pages.ReadAsync(() => shown, (before, limit) => Task.FromResult(History(all, before, limit)))).Count);
        Assert.IsFalse(pages.HasOlder);
    }

    [TestMethod]
    public async Task APageForAnotherChat_IsDropped_AndOnlyOneIsReadAtATime()
    {
        var pages = new HistoryPages<Message>(m => m.Id, m => m.AtMs);
        pages.Opened(Page);
        var answer = new TaskCompletionSource<IReadOnlyList<Message>>();
        Task<IReadOnlyList<Message>> first = pages.ReadAsync(() => new[] { Row(500) }, (_, _) => answer.Task);
        Assert.IsFalse(pages.Wants(0), "one is being read");
        pages.Opened(Page); // another chat
        Assert.IsTrue(pages.Wants(0));
        answer.SetResult(new[] { Row(1) });
        Assert.AreEqual(0, (await first).Count);
        Assert.IsTrue(pages.HasOlder, "the late page says nothing about this chat");

        // A late failure is nobody's any more either.
        var broken = new TaskCompletionSource<IReadOnlyList<Message>>();
        Task<IReadOnlyList<Message>> second = pages.ReadAsync(() => new[] { Row(500) }, (_, _) => broken.Task);
        pages.Forget();
        broken.SetException(new RavenException(RavenErrorCodes.Internal, "no"));
        Assert.AreEqual(0, (await second).Count);
    }

    [TestMethod]
    public async Task AfterAFailure_ThePersonHasToComeBackToTheTop()
    {
        var pages = new HistoryPages<Message>(m => m.Id, m => m.AtMs);
        pages.Opened(Page);
        await Assert.ThrowsExactlyAsync<RavenException>(() => pages.ReadAsync(() => new[] { Row(500) },
            (_, _) => Task.FromException<IReadOnlyList<Message>>(new RavenException(RavenErrorCodes.Internal, "no"))));
        Assert.IsFalse(pages.Wants(0), "the same failure is not shown at every step of the wheel");
        Assert.IsFalse(pages.Wants(5_000));
        Assert.IsTrue(pages.Wants(0));
    }

    [TestMethod]
    public void EveryDayOfAPageHasItsLine()
    {
        const long day = 24 * 60 * Minute;
        var pages = new HistoryPages<Message>(m => m.Id, m => m.AtMs);
        Message[] page = { new() { AtMs = day }, new() { AtMs = day + Minute }, new() { AtMs = 2 * day }, new() { AtMs = 4 * day - 1 }, new() { AtMs = 4 * day } };
        CollectionAssert.AreEqual(new[] { true, false, true, true, true }, pages.DayLines(page, TimeZoneInfo.Utc).ToArray());
        Assert.AreEqual(0, pages.DayLines(Array.Empty<Message>()).Count);
    }
}
