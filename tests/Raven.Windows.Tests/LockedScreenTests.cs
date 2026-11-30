using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Text;
using Raven.Windows.Core.ViewModels;
#if DEBUG
using Raven.Windows.Core.Mock;
#endif

namespace Raven.Windows.Tests;

/// <summary>
/// The Locked screen for both locks (review W1, M1 and L1): the window shows it at once, then it
/// learns which lock holds Raven; a Lock v2 lock gets lock.unlock, never privacy.unlock, and an
/// Unlock that leaves Raven locked says so.
/// </summary>
[TestClass]
public sealed class LockedScreenTests
{
    private const string LockV2Profile = "{\"state\":\"locked\",\"lock_v2\":true,\"reason\":\"Raven is locked.\"}";
    private const string RavenLockProfile = "{\"state\":\"locked\",\"reason\":\"Raven is locked. Unlock it to start again.\"}";
    private const string Ready = "{\"state\":\"ready\"}";
    private const string LockedNoPassphrase = "{\"available\":true,\"lab\":true,\"supported\":true,\"locked\":true,\"has_passphrase\":false}";
    private const string LockedPassphrase = "{\"available\":true,\"lab\":true,\"supported\":true,\"locked\":true,\"has_passphrase\":true}";
    private const string Open = "{\"available\":true,\"lab\":true,\"supported\":true,\"locked\":false,\"has_passphrase\":true}";

    [TestMethod]
    public void ProfileState_ReadsLockV2()
    {
        Assert.IsTrue(JsonSerializer.Deserialize<ProfileState>(LockV2Profile)!.LockV2);
        Assert.IsFalse(JsonSerializer.Deserialize<ProfileState>(RavenLockProfile)!.LockV2, "absent: a raven lock");
        LockState held = LockedViewModel.Held();
        Assert.IsTrue(held.Locked && held.Available && held.Supported);
        Assert.IsNull(held.HasPassphrase, "not known yet: the field shows until lock.state says otherwise");
    }

    /// <summary>Seen as a bare PROFILE_LOCKED (or at start): profile.state says Lock v2, so the page turns to its Unlock.</summary>
    [TestMethod]
    public async Task ALockSeenWithoutItsKind_IsLearnedFromTheEngine()
    {
        var engine = new RecordingEngine(new StubEngine()
            .Answer(RavenOps.ProfileState, LockV2Profile)
            .Answer(RavenOps.LockState, LockedNoPassphrase));
        var vm = new LockedViewModel(engine, null);
        Assert.IsFalse(vm.IsLockV2);
        Assert.IsFalse(vm.AsksPassphrase);
        int changed = 0;
        vm.Changed += () => changed++;

        await vm.LearnAsync();
        Assert.IsTrue(vm.IsLockV2);
        Assert.IsFalse(vm.AsksPassphrase, "this profile has no Raven passphrase");
        Assert.AreEqual(1, changed);
        CollectionAssert.AreEqual(new[] { RavenOps.ProfileState, RavenOps.LockState }, engine.Ops.ToList());
    }

    [TestMethod]
    public async Task ARavenLock_StaysWithPrivacyUnlock()
    {
        var engine = new RecordingEngine(new StubEngine().Answer(RavenOps.ProfileState, RavenLockProfile));
        var vm = new LockedViewModel(engine, null);
        await vm.LearnAsync();
        Assert.IsFalse(vm.IsLockV2);
        CollectionAssert.AreEqual(new[] { RavenOps.ProfileState }, engine.Ops.ToList(), "no lock.state for a raven lock");
    }

    /// <summary>The poll said Lock v2: the screen opened with the held state, and lock.state tells the passphrase.</summary>
    [TestMethod]
    public async Task ALockV2SeenByThePoll_AsksLockStateOnly()
    {
        var engine = new RecordingEngine(new StubEngine().Answer(RavenOps.LockState, LockedPassphrase));
        var vm = new LockedViewModel(engine, LockedViewModel.Held());
        Assert.IsTrue(vm.AsksPassphrase, "before lock.state answers, the field shows");
        await vm.LearnAsync();
        Assert.IsTrue(vm.AsksPassphrase);
        Assert.AreEqual(true, vm.LockV2!.HasPassphrase);
        CollectionAssert.AreEqual(new[] { RavenOps.LockState }, engine.Ops.ToList());
    }

    [TestMethod]
    public async Task LearningFails_KeepsWhatTheWindowKnew()
    {
        var engine = new StubEngine()
            .Fail(RavenOps.ProfileState, RavenErrorCodes.Internal, "x")
            .Fail(RavenOps.LockState, RavenErrorCodes.NodeNotRunning, "x");
        var none = new LockedViewModel(engine, null);
        await none.LearnAsync();
        Assert.IsFalse(none.IsLockV2);
        var held = new LockedViewModel(engine, LockedViewModel.Held());
        await held.LearnAsync();
        Assert.IsTrue(held.IsLockV2);
        Assert.IsTrue(held.AsksPassphrase);
    }

    /// <summary>M1: privacy.unlock cannot open Lock v2. The press says so and turns the screen to lock.unlock.</summary>
    [TestMethod]
    public async Task PrivacyUnlock_UnderLockV2_SaysItIsStillLocked_ThenLockUnlockOpensIt()
    {
        var stub = new StubEngine()
            .Answer(RavenOps.PrivacyUnlock, LockV2Profile)
            .Answer(RavenOps.LockState, LockedPassphrase)
            .Answer(RavenOps.LockUnlock, Open);
        var engine = new RecordingEngine(stub);
        var vm = new LockedViewModel(engine, null);

        Assert.IsFalse(await vm.UnlockAsync(""));
        Assert.AreEqual(RavenErrorCodes.ProfileLocked, vm.Error!.Code);
        Assert.AreEqual(Loc.Get("error.profileLocked"), vm.Error.Message);
        Assert.IsTrue(vm.IsLockV2);
        Assert.IsTrue(vm.AsksPassphrase);

        Assert.IsTrue(await vm.UnlockAsync("the passphrase"));
        Assert.IsNull(vm.Error);
        Assert.IsFalse(vm.LockV2!.Locked);
        CollectionAssert.AreEqual(new[] { RavenOps.PrivacyUnlock, RavenOps.LockState, RavenOps.LockUnlock }, engine.Ops.ToList());
        Assert.AreEqual("the passphrase", (string?)engine.ArgsOf(RavenOps.LockUnlock).Single()["passphrase"]);
    }

    [TestMethod]
    public async Task PrivacyUnlock_OpensARavenLock()
    {
        var vm = new LockedViewModel(new StubEngine().Answer(RavenOps.PrivacyUnlock, Ready), null);
        Assert.IsTrue(await vm.UnlockAsync(""));
        Assert.IsNull(vm.Error);
        Assert.IsFalse(vm.IsLockV2);
    }

    [TestMethod]
    public async Task PrivacyUnlock_ThatLeavesItLocked_SaysSo()
    {
        var locked = new LockedViewModel(new StubEngine().Answer(RavenOps.PrivacyUnlock, RavenLockProfile), null);
        Assert.IsFalse(await locked.UnlockAsync(""));
        Assert.AreEqual(Loc.Get("error.profileLocked"), locked.Error!.Message);
        Assert.IsFalse(locked.IsLockV2);

        var unreadable = new LockedViewModel(new StubEngine().Answer(RavenOps.PrivacyUnlock, "{\"state\":\"unreadable\",\"reason\":\"Raven could not read its data.\"}"), null);
        Assert.IsFalse(await unreadable.UnlockAsync(""));
        Assert.AreEqual(RavenErrorCodes.ProfileUnreadable, unreadable.Error!.Code);
        Assert.AreEqual("Raven could not read its data.", unreadable.Error.Message);
    }

    [TestMethod]
    public async Task LockUnlock_EngineWordsOrStillLocked()
    {
        var wrong = new LockedViewModel(new StubEngine().Fail(RavenOps.LockUnlock, RavenErrorCodes.PassphraseWrong, "That passphrase is not right."), LockedViewModel.Held());
        Assert.IsFalse(await wrong.UnlockAsync("not it"));
        Assert.AreEqual(RavenErrorCodes.PassphraseWrong, wrong.Error!.Code);
        Assert.AreEqual("That passphrase is not right.", wrong.Error.Message);

        var stays = new LockedViewModel(new StubEngine().Answer(RavenOps.LockUnlock, LockedNoPassphrase), LockedViewModel.Held());
        Assert.IsFalse(await stays.UnlockAsync(""));
        Assert.AreEqual(Loc.Get("error.profileLocked"), stays.Error!.Message);

        // An empty field sends no passphrase at all.
        var engine = new RecordingEngine(new StubEngine().Answer(RavenOps.LockUnlock, Open));
        Assert.IsTrue(await new LockedViewModel(engine, LockedViewModel.Held()).UnlockAsync(""));
        Assert.IsFalse(engine.ArgsOf(RavenOps.LockUnlock).Single().ContainsKey("passphrase"));
    }

#if DEBUG
    /// <summary>The mock answers profile.state as the engine does while Lock v2 holds the profile.</summary>
    [TestMethod]
    public async Task Mock_ProfileStateSaysLockV2_AndTheScreenOpensIt()
    {
        var engine = new MockRaven(ManualTimeProvider.StartingAt2026(), startReady: true, demoEvents: false, labNetwork: true);
        await engine.LockNowAsync();
        ProfileState profile = await engine.ProfileStateAsync();
        Assert.AreEqual(ProfileStates.Locked, profile.State);
        Assert.IsTrue(profile.LockV2);

        var vm = new LockedViewModel(engine, null);
        await vm.LearnAsync();
        Assert.IsTrue(vm.IsLockV2);
        Assert.IsTrue(await vm.UnlockAsync(MockRaven.LabPassphrase));
        Assert.AreEqual(ProfileStates.Ready, (await engine.ProfileStateAsync()).State);
    }
#endif
}
