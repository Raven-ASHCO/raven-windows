using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Licences;

namespace Raven.Windows.Tests;

/// <summary>
/// The package carries the licences of the software in it (tools/make-release.ps1): Raven's own
/// (LICENSE, NOTICE), THIRD-PARTY-LICENSES.txt for the software of other authors in the engine, and
/// the licence files of the Microsoft runtimes next to Raven.exe. Until 2026-11 the zip held LICENSE
/// and NOTICE only. Since then the list is next to Raven.exe as data too (third-party-licences.json),
/// with each runtime package's .nuspec beside its licence files, for the app's page of licences
/// (Settings > About > Open source licences, LicencePageTests). These tests read the script and the
/// workflow; the package itself is made on Windows.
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
        StringAssert.Contains(script, "        'THIRD-PARTY-LICENSES.txt', 'third-party-licences.json')");
        // The work files of the list never stay in the output folder.
        StringAssert.Contains(script, "foreach ($f in $LicenceText, $LicenceList)");
    }

    [TestMethod]
    public void TheAppsPageOfLicences_FindsWhatThePackageCarries()
    {
        string script = Script();
        // The names the app reads (LicenceFolder) are the names the script writes next to Raven.exe.
        StringAssert.Contains(script, $"Copy-Item -LiteralPath $LicenceText -Destination (Join-Path $App '{LicenceFolder.ThirdParty}')");
        StringAssert.Contains(script, $"Copy-Item -LiteralPath $LicenceList -Destination (Join-Path $App '{LicenceFolder.List}')");
        StringAssert.Contains(script, $"$runtimeLicences = Join-Path $App '{LicenceFolder.Runtimes}'");
        StringAssert.Contains(script, $"Copy-Item -LiteralPath (Join-Path $Repo '{LicenceFolder.Own}'), (Join-Path $Repo '{LicenceFolder.Notice}') -Destination $App");
        // The list as data is in the payload before the checks, like the text.
        int data = script.IndexOf($"(Join-Path $App '{LicenceFolder.List}')", StringComparison.Ordinal);
        int checks = script.IndexOf("# --- 3. Checks", StringComparison.Ordinal);
        Assert.IsTrue(data > 0 && data < checks, "the list as data is in the payload before the checks");
        // A runtime package's .nuspec goes with its licence files, and only with them.
        int licenceFiles = script.IndexOf("Copy-Item -LiteralPath $file.FullName -Destination (Join-Path $to $file.Name)", StringComparison.Ordinal);
        int nuspec = script.IndexOf("Get-ChildItem -LiteralPath $folder -File -Filter '*.nuspec'", StringComparison.Ordinal);
        Assert.IsTrue(licenceFiles > 0 && nuspec > licenceFiles, "the .nuspec is copied after the licence files");
        StringAssert.Contains(script, "if ($files.Count -gt 0) {");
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
        foreach (string file in new[] { @"'Raven\LICENSE'", @"'Raven\NOTICE'", @"'Raven\THIRD-PARTY-LICENSES.txt'", @"'Raven\third-party-licences.json'", @"'Raven\third-party-licences'" })
        {
            StringAssert.Contains(workflow, file);
        }
    }
}
