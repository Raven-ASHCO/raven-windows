using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Engine;
#if DEBUG
using Raven.Windows.Core.Mock;
#endif

namespace Raven.Windows.Tests;

/// <summary>A friend's look (API.md, "Looks"): what is asked, what comes back, and the demo's rules.</summary>
[TestClass]
public sealed class LooksTests
{
    [TestMethod]
    public async Task TheCall_NamesEachFriend_AndAsksToForgetWithNull()
    {
        var engine = new RecordingEngine(new StubEngine().Answer(RavenOps.ContactsSetLooks,
            """{"looks":[{"address":"a","look":65535},{"address":"b"}],"not_contacts":["c"]}"""));
        LooksAnswer answer = await engine.ContactsSetLooksAsync(new (string, ushort?)[] { ("a", 65535), ("b", null), ("c", 0) }, ifNone: true);
        Assert.AreEqual("""{"looks":[{"address":"a","look":65535},{"address":"b","look":null},{"address":"c","look":0}],"if_none":true}""",
            engine.ArgsOf(RavenOps.ContactsSetLooks).Single().ToJsonString());
        Assert.AreEqual("a 65535, b none", string.Join(", ", answer.Looks.Select(l => l.Address + " " + (l.Look?.ToString() ?? "none"))));
        Assert.AreEqual("c", answer.NotContacts.Single());
    }

    [TestMethod]
    public async Task AFriendWithoutOneHasNone_AndZeroIsALook()
    {
        IReadOnlyList<Contact> friends = await new StubEngine().Answer(RavenOps.ContactsList,
            """{"contacts":[{"address":"a","name":"A"},{"address":"b","name":"B","look":0}]}""").ContactsListAsync();
        Assert.IsNull(friends[0].Look);
        Assert.AreEqual(0, friends[1].Look);
    }

#if DEBUG
    [TestMethod]
    public async Task TheDemo_KeepsAndForgetsThem_AsTheEngineDoes()
    {
        var raven = new MockRaven(startReady: true, demoEvents: false);
        async Task<int?> LookAsync() => (await raven.ContactsListAsync()).Single(c => c.Address == MockRaven.AliAddress).Look;

        LooksAnswer kept = await raven.ContactsSetLooksAsync(new (string, ushort?)[] { (MockRaven.AliAddress, 3), ("no one", 4) }, ifNone: true);
        Assert.AreEqual(3, kept.Looks.Single().Look);
        Assert.AreEqual("no one", kept.NotContacts.Single());
        kept = await raven.ContactsSetLooksAsync(new (string, ushort?)[] { (MockRaven.AliAddress, 5) }, ifNone: true);
        Assert.AreEqual(3, kept.Looks.Single().Look, "the first choice stays");
        await raven.ContactsSetLooksAsync(new (string, ushort?)[] { (MockRaven.AliAddress, 5) }, ifNone: false);
        Assert.AreEqual(5, await LookAsync());
        await raven.ContactsSetLooksAsync(new (string, ushort?)[] { (MockRaven.AliAddress, null) }, ifNone: true);
        Assert.IsNull(await LookAsync());

        foreach (string look in new[] { "-1", "65536", "1.5", "\"3\"", "true" })
        {
            JsonObject bad = JsonNode.Parse("{\"if_none\":false,\"looks\":[{\"address\":\"" + MockRaven.AliAddress + "\",\"look\":" + look + "}]}")!.AsObject();
            RavenException refused = await Assert.ThrowsExactlyAsync<RavenException>(() => raven.CallAsync(RavenOps.ContactsSetLooks, bad));
            Assert.AreEqual(RavenErrorCodes.BadRequest, refused.Code, look);
        }
        Assert.IsNull(await LookAsync(), "a refused call changes nothing");
    }
#endif
}
