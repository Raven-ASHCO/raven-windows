using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Raven.Windows.Tests;

/// <summary>
/// The package carries the licences of the software in it (tools/make-release.ps1): Raven's own
/// (LICENSE, NOTICE), THIRD-PARTY-LICENSES.txt for the software of other authors in the engine, and
/// the licence files of the Microsoft runtimes next to Raven.exe. Until 2026-11 the zip held LICENSE
/// and NOTICE only. These tests read the script and the workflow; the package itself is made on
/// Windows.
/// </summary>
[TestClass]
public sealed class LicencesTests
{
    private static string Read(params string[] path) =>
        File.ReadAllText(Path.Combine(RepoPaths.RequireWindowsRoot(), Path.Combine(path)));

    private static string Script() => Read("tools", "make-release.ps1");

    [TestMethod]
    public void EngineList_IsWrittenForWhatCargoBuilds()
    {
        string script = Script();
        // One array names the packages and the feature, for cargo build and for the list.
        StringAssert.Contains(script, "$EngineSelect = @('-p', 'raven-client', '-p', 'raven-node', '--features', $NodeFeatures)");
        StringAssert.Contains(script, "Invoke-Checked 'cargo' (@('build', '--release', '--locked', '--target', $RustTarget) + $EngineSelect)");
        StringAssert.Contains(script, "'--select', ($EngineSelect -join ' ')");
        StringAssert.Contains(script, "'--target', $RustTarget");
        StringAssert.Contains(script, "'--manifest-dir', $NodeDir");
        // No other line gives cargo a package or a feature.
        string[] naming = script.Split('\n')
            .Where(line => !line.TrimStart().StartsWith("#", StringComparison.Ordinal))
            .Where(line => line.Contains("'-p'", StringComparison.Ordinal) || line.Contains("'--features'", StringComparison.Ordinal))
            .ToArray();
        Assert.AreEqual(1, naming.Length, string.Join("\n", naming));
    }

    [TestMethod]
    public void EngineList_IsCheckedAgainstTheProgramsAndGoesNextToThem()
    {
        string script = Script();
        StringAssert.Contains(script, "'scan', '--list', $LicenceList, '--at-least', '100'");
        StringAssert.Contains(script, "Copy-Item -LiteralPath $LicenceText -Destination (Join-Path $App 'THIRD-PARTY-LICENSES.txt')");
        StringAssert.Contains(script, "Copy-Item -LiteralPath (Join-Path $Repo 'LICENSE'), (Join-Path $Repo 'NOTICE') -Destination $App");
        // In the payload before it is checked (expected files, no build-machine path) and zipped.
        int copied = script.IndexOf("(Join-Path $App 'THIRD-PARTY-LICENSES.txt')", StringComparison.Ordinal);
        int checks = script.IndexOf("# --- 3. Checks", StringComparison.Ordinal);
        int zip = script.IndexOf("# --- 4. The zip", StringComparison.Ordinal);
        Assert.IsTrue(copied > 0 && copied < checks && checks < zip, "the list is in the payload before the checks and the zip");
        // And among the files the payload check asks for.
        StringAssert.Contains(script, "        'THIRD-PARTY-LICENSES.txt')");
        // The work files of the list never stay in the output folder.
        StringAssert.Contains(script, "foreach ($f in $LicenceText, $LicenceList)");
    }

    [TestMethod]
    public void Package_IsNotMadeWithoutTheLicences()
    {
        string script = Script();
        StringAssert.Contains(script, "this raven-core has no licence script");
        StringAssert.Contains(script, "Python 3 is not on PATH");
        StringAssert.Contains(script, "foreach ($needed in 'Microsoft.NETCore.App.Runtime', 'Microsoft.WindowsAppSDK')");
        StringAssert.Contains(script, "a Microsoft runtime next to Raven.exe would ship without its licence");
        StringAssert.Contains(script, "$runtimeLicences = Join-Path $App 'third-party-licences'");
        foreach (string file in new[] { "LICENSE", "NOTICE" })
        {
            Assert.IsTrue(File.Exists(Path.Combine(RepoPaths.RequireWindowsRoot(), file)), file);
        }
    }

    [TestMethod]
    public void PackageWorkflow_LooksForTheLicencesInTheZip()
    {
        string workflow = Read(".github", "workflows", "package.yml");
        foreach (string file in new[] { @"'Raven\LICENSE'", @"'Raven\NOTICE'", @"'Raven\THIRD-PARTY-LICENSES.txt'", @"'Raven\third-party-licences'" })
        {
            StringAssert.Contains(workflow, file);
        }
    }
}
