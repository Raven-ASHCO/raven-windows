using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Raven.Windows.Tests;

/// <summary>
/// What ships next to Raven.exe (Raven.Windows.csproj, "Raven's engine next to Raven.exe"). raven-node
/// starts its Tor helper only from its own folder, so raven-tor-helper.exe is copied exactly as
/// raven-node.exe is: from the engine folder when present, to the build output and to a publish.
/// </summary>
[TestClass]
public sealed class PackagingTests
{
    private static XDocument AppProject()
        => XDocument.Load(Path.Combine(RepoPaths.RequireWindowsRoot(), "src", "Raven.Windows", "Raven.Windows.csproj"));

    private static XElement EngineFile(XDocument project, string name)
    {
        XElement[] items = project.Descendants("Content").Where(c => (string?)c.Attribute("Link") == name).ToArray();
        Assert.AreEqual(1, items.Length, name + " is one Content item of Raven.Windows.csproj");
        return items[0];
    }

    [TestMethod]
    public void TorHelper_ShipsNextToRavenNode_TheWayRavenNodeDoes()
    {
        XDocument project = AppProject();
        XElement node = EngineFile(project, "raven-node.exe");
        XElement helper = EngineFile(project, "raven-tor-helper.exe");
        Assert.AreSame(node.Parent, helper.Parent, "the helper is in the ItemGroup of raven-node.exe");
        Assert.AreEqual(node.Attributes().Count(), helper.Attributes().Count());
        foreach (XAttribute attribute in node.Attributes())
        {
            string expected = attribute.Value.Replace("raven-node.exe", "raven-tor-helper.exe", StringComparison.Ordinal);
            Assert.AreEqual(expected, (string?)helper.Attribute(attribute.Name), attribute.Name.LocalName);
        }
        Assert.AreEqual("PreserveNewest", (string?)helper.Attribute("CopyToOutputDirectory"));
        Assert.AreEqual("PreserveNewest", (string?)helper.Attribute("CopyToPublishDirectory"));
    }

    /// <summary>
    /// The app has one version, that of the engine it ships (raven-core's workspace): the package's
    /// name, the MSIX description and the install guide say the same.
    /// </summary>
    [TestMethod]
    public void TheVersionIsTheSameEverywhere_AndTheEngines()
    {
        string root = RepoPaths.RequireWindowsRoot();
        string version = XDocument.Load(Path.Combine(root, "Directory.Build.props")).Descendants("Version").Single().Value;

        XDocument manifest = XDocument.Load(Path.Combine(root, "src", "Raven.Windows", "Package.appxmanifest"));
        XElement identity = manifest.Root!.Elements().Single(e => e.Name.LocalName == "Identity");
        Assert.AreEqual(version + ".0", (string?)identity.Attribute("Version"));

        string guide = File.ReadAllText(Path.Combine(root, "INSTALL-Windows.md"));
        string[] named = Regex.Matches(guide, @"Raven-windows-x64-(\d+\.\d+\.\d+)\.zip").Select(m => m.Groups[1].Value).Distinct().ToArray();
        CollectionAssert.AreEqual(new[] { version }, named, "the zip the install guide names");

        string workspace = File.ReadAllText(Path.Combine(root, "core", "node", "Cargo.toml"));
        Match engine = Regex.Match(workspace, @"\[workspace\.package\][^\[]*?^version\s*=\s*""([^""]+)""", RegexOptions.Multiline);
        Assert.IsTrue(engine.Success, "core/node/Cargo.toml names the engine's version");
        Assert.AreEqual(engine.Groups[1].Value, version);
    }

    [TestMethod]
    public void Ci_BuildsTheTorHelper_AndFindsItNextToRavenExe()
    {
        string path = Path.Combine(RepoPaths.RequireWindowsRoot(), ".github", "workflows", "windows.yml");
        if (!File.Exists(path)) Assert.Inconclusive("No CI workflow in this source tree.");
        string ci = File.ReadAllText(path);
        StringAssert.Contains(ci, "--features raven-node/tor");
        StringAssert.Contains(ci, "\"raven-tor-helper.exe\"");
    }
}
