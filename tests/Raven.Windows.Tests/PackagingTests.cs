using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core;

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

    private const string AppsKey = @"HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\" + AppIdentity.Id;

    private static string PackageScript(string name) => Path.Combine(RepoPaths.RequireWindowsRoot(), "tools", "package", name);

    /// <summary>Settings &gt; Apps: what install.ps1 lists is what uninstall.ps1 takes away.</summary>
    [TestMethod]
    public void TheEntryInSettingsApps_IsUnderTheAppId_AndTheUninstallerRemovesIt()
    {
        StringAssert.Contains(File.ReadAllText(PackageScript("install.ps1")), "Set-AppsEntry '" + AppsKey + "'");
        StringAssert.Contains(File.ReadAllText(PackageScript("uninstall.ps1")), "$apps = '" + AppsKey + "'");
    }

    /// <summary>
    /// Both scripts parse in Windows PowerShell, and install.ps1's own Set-AppsEntry writes the entry:
    /// here under a key of the test's, which goes again. Nothing is installed.
    /// </summary>
    [TestMethod]
    public async Task WindowsPowerShell_ReadsTheScripts_AndWritesTheEntry()
    {
        if (!OperatingSystem.IsWindows()) Assert.Inconclusive("Windows PowerShell is only on Windows.");
        string folder = Path.Combine(Path.GetTempPath(), "raven apps entry " + Guid.NewGuid().ToString("N"));
        string key = @"HKCU:\Software\RavenTest-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "Raven.exe"), new byte[3 * 1024]);
            const string script = """
                $ErrorActionPreference = 'Stop'
                foreach ($file in $env:RAVEN_TEST_INSTALL, $env:RAVEN_TEST_UNINSTALL) {
                    $errors = $null
                    $ast = [System.Management.Automation.Language.Parser]::ParseFile($file, [ref]$null, [ref]$errors)
                    if ($errors) { [Console]::Out.WriteLine('line ' + $errors[0].Extent.StartLineNumber + ': ' + $errors[0].Message); exit 1 }
                    if ($file -eq $env:RAVEN_TEST_INSTALL) { $install = $ast }
                }
                $isIt = { param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq 'Set-AppsEntry' }
                Invoke-Expression ($install.Find($isIt, $true).Extent.Text)
                try {
                    foreach ($version in '0.0.1', '0.0.2') { Set-AppsEntry $env:RAVEN_TEST_KEY $env:RAVEN_TEST_FOLDER $version }
                    $entry = Get-Item -LiteralPath $env:RAVEN_TEST_KEY
                    # Past PowerShell's own output, which breaks long lines.
                    foreach ($name in $entry.GetValueNames() | Sort-Object) {
                        [Console]::Out.WriteLine($name + '=' + ([string]$entry.GetValue($name)).Replace($env:RAVEN_TEST_FOLDER, '<folder>'))
                    }
                } finally {
                    if (Test-Path -LiteralPath $env:RAVEN_TEST_KEY) { Remove-Item -LiteralPath $env:RAVEN_TEST_KEY -Recurse -Force }
                }
                """;
            string powershell = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
            var start = new ProcessStartInfo(powershell) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (string argument in new[] { "-NoProfile", "-NonInteractive", "-Command", script }) start.ArgumentList.Add(argument);
            start.Environment.Remove("PSModulePath"); // PowerShell 7's, when it runs the tests: 5.1 can't load those modules
            start.Environment["RAVEN_TEST_INSTALL"] = PackageScript("install.ps1");
            start.Environment["RAVEN_TEST_UNINSTALL"] = PackageScript("uninstall.ps1");
            start.Environment["RAVEN_TEST_KEY"] = key;
            start.Environment["RAVEN_TEST_FOLDER"] = folder;

            using Process process = Process.Start(start)!;
            Task<string> errors = process.StandardError.ReadToEndAsync();
            string[] lines = (await process.StandardOutput.ReadToEndAsync()).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            await process.WaitForExitAsync();
            Assert.AreEqual(0, process.ExitCode, string.Join(" | ", lines) + " " + await errors);
            string expected = string.Join("\n",
                @"DisplayIcon=<folder>\Raven.exe",
                "DisplayName=Raven",
                "DisplayVersion=0.0.2",
                "EstimatedSize=3",
                "InstallLocation=<folder>",
                "NoModify=1",
                "NoRepair=1",
                "Publisher=Raven",
                "UninstallString=\"" + powershell + "\" -NoProfile -ExecutionPolicy Bypass -File \"<folder>\\uninstall.ps1\"");
            Assert.AreEqual(expected, string.Join("\n", lines), ignoreCase: true);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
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
