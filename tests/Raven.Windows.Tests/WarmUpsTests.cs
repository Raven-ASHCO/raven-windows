using System.Linq;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Engine;
#if DEBUG
using Raven.Windows.Core.Mock;
#endif
using Raven.Windows.Core.ViewModels;

namespace Raven.Windows.Tests;

/// <summary>The way to a friend is readied when the chat opens and when the person writes, and at no other time.</summary>
[TestClass]
public sealed class WarmUpsTests
{
    private static Contact Friend(string address = "a", bool verified = true, bool blocked = false)
        => new() { Address = address, Name = "n", Verified = verified, Blocked = blocked };

    private static RecordingEngine Engine()
        => new(new StubEngine().Answer(RavenOps.ContactsWarm, """{"warming":false,"why":"tor_not_ready"}"""));

    private static string[] Asked(RecordingEngine engine)
        => engine.ArgsOf(RavenOps.ContactsWarm).Select(a => (string?)a["address"] + " " + (string?)a["why"]).ToArray();

    [TestMethod]
    public async Task AChatThatOpensIsReadied_AndWritingAsksAtMostEvery20Seconds()
    {
        RecordingEngine engine = Engine();
        var warm = new WarmUps(engine);
        await warm.OpenedAsync(Friend());
        CollectionAssert.AreEqual(new[] { "a open" }, Asked(engine));

        await warm.TypedAsync(Friend(), "h", 1_000);
        await warm.TypedAsync(Friend(), "he", 1_200);
        await warm.TypedAsync(Friend(), "hello", 20_999);
        CollectionAssert.AreEqual(new[] { "a open", "a typing" }, Asked(engine));
        await warm.TypedAsync(Friend(), "hello there", 21_000);
        await warm.TypedAsync(Friend("b"), "hi", 21_001); // each friend has a limit of their own
        await warm.TypedAsync(Friend("b"), "hi", 5_000); // the clock went back: it does not wait for it
        CollectionAssert.AreEqual(new[] { "a open", "a typing", "a typing", "b typing", "b typing" }, Asked(engine));
    }

    [TestMethod]
    public async Task NothingIsAskedWithoutWords_OrForAFriendNotCheckedOrBlocked()
    {
        RecordingEngine engine = Engine();
        var warm = new WarmUps(engine);
        await warm.TypedAsync(Friend(), "", 1_000);
        await warm.TypedAsync(Friend(), " \n", 2_000);
        foreach (Contact contact in new[] { Friend(verified: false), Friend(blocked: true) })
        {
            await warm.OpenedAsync(contact);
            await warm.TypedAsync(contact, "hi", 3_000);
        }
        Assert.AreEqual(0, engine.Calls.Count);
        // An empty box asked for nothing, so the first letter does.
        await warm.TypedAsync(Friend(), "h", 2_100);
        CollectionAssert.AreEqual(new[] { "a typing" }, Asked(engine));
    }

    [TestMethod]
    public async Task AFailureIsNoNews()
    {
        var engine = new RecordingEngine(new StubEngine()) { Intercept = (_, _) => RecordingEngine.Failure(RavenErrorCodes.BadRequest, "an older engine") };
        var warm = new WarmUps(engine);
        await warm.OpenedAsync(Friend());
        await warm.TypedAsync(Friend(), "h", 1_000);
        Assert.AreEqual(2, engine.Calls.Count);
    }

#if DEBUG
    [TestMethod]
    public async Task TheDemoAnswersAsTheContractSays()
    {
        var engine = new MockRaven(ManualTimeProvider.StartingAt2026(), startReady: true, demoEvents: false);
        Assert.IsTrue((await engine.ContactsWarmAsync(MockRaven.AliAddress, WarmReasons.Typing)).Warming);
        WarmAnswer rena = await engine.ContactsWarmAsync(MockRaven.RenaAddress, WarmReasons.Open);
        Assert.IsFalse(rena.Warming);
        Assert.AreEqual("not_verified", rena.Why);
        RavenException wrong = await Assert.ThrowsExactlyAsync<RavenException>(() => engine.ContactsWarmAsync(MockRaven.AliAddress, "now"));
        Assert.AreEqual(RavenErrorCodes.BadRequest, wrong.Code);
    }
#endif
}
