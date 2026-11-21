using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Licences;
using Raven.Windows.Core.Text;

namespace Raven.Windows.Tests;

/// <summary>
/// Settings &gt; About &gt; Open source licences reads what the package carries next to Raven.exe
/// (LicenceFolder, LicencesTests): the list raven-core's licence script writes
/// (third-party-licences.json) and the Microsoft runtimes' licence files with their .nuspec
/// (third-party-licences\). SettingsPage.Licences.cs draws the page; these tests read the model,
/// on any OS.
/// </summary>
[TestClass]
public sealed class LicencePageTests
{
    /// <summary>The shape the script writes (--json, as for the iPhone, Mac and Linux), with short texts; their keys are hashes there.</summary>
    private const string Sample = """
        {"note": "Third party software in this release of Raven, with its licence texts.",
         "label": "Raven for Windows 0.1.0 (x64)", "target": "x86_64-pc-windows-msvc",
         "builds": ["-p raven-client -p raven-node --features raven-node/tor"], "other_forks": [],
         "crates": [
          {"name": "adler2", "version": "2.0.1", "licence": "0BSD OR MIT OR Apache-2.0", "repository": "https://github.com/oyvindln/adler2", "texts": ["t0bsd", "tmit", "tapache"], "part": "program"},
          {"name": "glob-match", "version": "0.2.1", "licence": "MIT", "repository": "", "texts": ["tmit"], "part": "program"},
          {"name": "libsqlite3-sys", "version": "0.38.2+raven.sqlcipher.4.17.0", "licence": "MIT", "repository": "https://github.com/rusqlite/rusqlite", "texts": ["tmit"], "part": "program", "note": "With a change for Raven: the source is in node/third_party/libsqlite3-sys-raven of raven-core.", "fork": "libsqlite3-sys-raven"},
          {"name": "proc-macro2", "version": "1.0.95", "licence": "MIT OR Apache-2.0", "repository": "https://github.com/dtolnay/proc-macro2", "texts": ["tmit", "tapache"], "part": "build"},
          {"name": "Rust standard library", "version": "1.98.0", "licence": "(MIT OR Apache-2.0) AND Unicode-3.0", "repository": "https://github.com/rust-lang/rust", "texts": ["tmit", "tapache", "tunicode"], "part": "program", "note": "Compiled into every Rust program by the Rust toolchain."},
          {"name": "zerocopy", "version": "0.8.25", "licence": "BSD-2-Clause OR Apache-2.0 OR MIT", "repository": "https://github.com/google/zerocopy", "texts": ["tapache", "tgone"], "part": "program"}
         ],
         "texts": {"t0bsd": "Zero-Clause BSD", "tmit": "MIT License\n\nPermission is hereby granted", "tapache": "Apache License\nVersion 2.0", "tunicode": "UNICODE LICENSE V3"}}
        """;

    private const string MitText = "MIT License\n\nPermission is hereby granted";
    private const string ApacheText = "Apache License\nVersion 2.0";

    /// <summary>The .nuspec of the .NET runtime pack in the NuGet cache: a licence expression, a repository and a project page.</summary>
    private const string RuntimeNuspec = """
        <?xml version="1.0" encoding="utf-8"?>
        <package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
          <metadata minClientVersion="2.12">
            <id>Microsoft.NETCore.App.Runtime.win-x64</id>
            <version>8.0.11</version>
            <authors>Microsoft</authors>
            <license type="expression">MIT</license>
            <licenseUrl>https://licenses.nuget.org/MIT</licenseUrl>
            <projectUrl>https://dot.net/</projectUrl>
            <repository type="git" url="https://github.com/dotnet/runtime" commit="0123456789abcdef" />
          </metadata>
        </package>
        """;

    /// <summary>The .nuspec of the Windows App SDK: a licence file, a project page and no repository.</summary>
    private const string AppSdkNuspec = """
        <?xml version="1.0" encoding="utf-8"?>
        <package xmlns="http://schemas.microsoft.com/packaging/2012/06/nuspec.xsd">
          <metadata>
            <id>Microsoft.WindowsAppSDK</id>
            <version>1.6.250205002</version>
            <license type="file">license.txt</license>
            <projectUrl>https://github.com/microsoft/WindowsAppSDK</projectUrl>
          </metadata>
        </package>
        """;

    private const string DotnetFolder = "Microsoft.NETCore.App.Runtime.win-x64-8.0.11";

    private static LicenceList Parse(string json) => LicenceList.Parse(json) ?? throw new AssertFailedException("not read as a list: " + json);

    private static LicenceEntry Entry(LicenceList list, string id) => list.Entry(id) ?? throw new AssertFailedException("no piece " + id);

    private static string[] Names(IEnumerable<LicenceEntry> entries) => entries.Select(e => e.Name).ToArray();

    /// <summary>A folder of its own for one test (the tests run side by side).</summary>
    private sealed class TempFolder : IDisposable
    {
        public TempFolder()
        {
            Root = Path.Combine(Path.GetTempPath(), $"raven-licences-tests-{Environment.ProcessId}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Root);
        }

        public string Root { get; }

        public void Write(string text, params string[] path)
        {
            string file = Path.Combine(Root, Path.Combine(path));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, text);
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    [TestMethod]
    public void TheList_IsReadAsTheScriptWritesIt()
    {
        LicenceList list = Parse(Sample);
        CollectionAssert.AreEqual(
            new[] { "adler2", "glob-match", "libsqlite3-sys", "proc-macro2", "Rust standard library", "zerocopy" },
            Names(list.Entries), "in the list's order");
        Assert.AreEqual(4, list.Texts.Count);

        LicenceEntry std = Entry(list, "Rust standard library 1.98.0");
        Assert.AreEqual("Rust standard library 1.98.0", std.Title);
        Assert.AreEqual("(MIT OR Apache-2.0) AND Unicode-3.0", std.Licence);
        Assert.AreEqual("https://github.com/rust-lang/rust", std.Repository);
        Assert.AreEqual("Compiled into every Rust program by the Rust toolchain.", std.Note);
        Assert.IsTrue(std.InProgram);
        CollectionAssert.AreEqual(new[] { MitText, ApacheText, "UNICODE LICENSE V3" }, list.TextsOf(std).ToArray(), "its texts, in its order");

        Assert.IsFalse(Entry(list, "proc-macro2 1.0.95").InProgram, "used to build the programs");
        Assert.AreEqual(string.Empty, Entry(list, "glob-match 0.2.1").Repository);
        Assert.IsNull(Entry(list, "adler2 2.0.1").Note);
        // A key the texts do not have is left out, not shown empty.
        CollectionAssert.AreEqual(new[] { ApacheText }, list.TextsOf(Entry(list, "zerocopy 0.8.25")).ToArray());
        Assert.IsNull(list.Entry("adler2"), "a piece is its name and its version");
    }

    [TestMethod]
    public void TheList_IsNotGuessedFromAnythingElse()
    {
        string[] notLists =
        {
            "",
            "not json",
            "[]",
            "{}",
            """{"crates": [], "texts": []}""",
            """{"crates": {}, "texts": {}}""",
            """{"crates": [1], "texts": {}}""",
            """{"crates": [{"version": "1", "licence": "MIT", "part": "program"}], "texts": {}}""",
            """{"crates": [{"name": "a", "version": "1", "licence": "MIT"}], "texts": {}}""",
            """{"crates": [{"name": "a", "version": "1", "licence": "MIT", "part": "program", "texts": "tmit"}], "texts": {}}""",
            """{"crates": [{"name": "a", "version": "1", "licence": "MIT", "part": "program", "texts": [1]}], "texts": {}}""",
            """{"crates": [], "texts": {"tmit": 1}}""",
        };
        foreach (string json in notLists) Assert.IsNull(LicenceList.Parse(json), json);
        // An empty list is a list; a piece needs no texts or repository to be one.
        Assert.AreEqual(0, Parse("""{"crates": [], "texts": {}}""").Entries.Count);
        LicenceEntry bare = Parse("""{"crates": [{"name": "a", "version": "1", "licence": "MIT", "part": "build"}], "texts": {}}""").Entries.Single();
        Assert.AreEqual(0, bare.TextKeys.Count);
        Assert.AreEqual(string.Empty, bare.Repository);
    }

    [TestMethod]
    public void TheListsWords_AreCleanedForOneLine_ItsTextsKeptWordForWord()
    {
        LicenceList list = Parse("""
            {"crates": [{"name": "evil‮gnp", "version": "1.0\n", "licence": "MIT\r\nOR Apache-2.0", "repository": "https://example.org/​x",
              "texts": ["t"], "part": "program", "note": "two\nlines"}],
             "texts": {"t": "kept‮ as it is"}}
            """);
        LicenceEntry entry = list.Entries.Single();
        Assert.AreEqual("evilgnp", entry.Name);
        Assert.AreEqual("1.0", entry.Version);
        Assert.AreEqual("MIT OR Apache-2.0", entry.Licence);
        Assert.AreEqual("https://example.org/x", entry.Repository);
        Assert.AreEqual("two lines", entry.Note);
        Assert.AreEqual("kept‮ as it is", list.TextsOf(entry).Single());
        Assert.IsNull(Parse("""{"crates": [{"name": "a", "version": "1", "licence": "MIT", "part": "build", "note": " \n "}], "texts": {}}""").Entries.Single().Note);
    }

    [TestMethod]
    public void TheSearch_FindsByNameOrLicence_WhateverTheCase()
    {
        LicenceList list = Parse(Sample);
        Assert.AreEqual(6, list.Matching(null).Count());
        Assert.AreEqual(6, list.Matching("   ").Count(), "spaces alone find every piece");
        CollectionAssert.AreEqual(new[] { "adler2" }, Names(list.Matching("0BSD")));
        CollectionAssert.AreEqual(new[] { "Rust standard library" }, Names(list.Matching("unicode")));
        CollectionAssert.AreEqual(new[] { "libsqlite3-sys" }, Names(list.Matching("  SQLITE ")));
        CollectionAssert.AreEqual(new[] { "adler2", "proc-macro2", "Rust standard library", "zerocopy" }, Names(list.Matching("apache")));
        Assert.AreEqual(0, list.Matching("no such project").Count());
        Assert.AreEqual(0, list.Matching("4.17").Count(), "not by version");
    }

    [TestMethod]
    public void TheLicenceFolder_IsTheNamedOne_ElseRavenExes_WhenRavensLicenceIsInIt()
    {
        string app = Path.Combine("pkg", "Raven");
        string named = Path.Combine("pictures", "licences");
        var files = new HashSet<string>(StringComparer.Ordinal) { Path.Combine(app, LicenceFolder.Own), Path.Combine(named, LicenceFolder.Own) };
        Assert.AreEqual(named, LicenceFolder.For(named, app, files.Contains));
        Assert.AreEqual(app, LicenceFolder.For(null, app, files.Contains));
        Assert.AreEqual(app, LicenceFolder.For("  ", app, files.Contains), "an empty name names no folder");
        Assert.IsNull(LicenceFolder.For(null, "bin", files.Contains), "no LICENSE: a build that is not packaged has no licences row");
        Assert.IsNull(LicenceFolder.For("elsewhere", app, files.Contains), "a named folder is not passed over for Raven.exe's");
        Assert.IsNull(LicenceFolder.For(null, null, files.Contains));
        Assert.IsNull(LicenceFolder.For(null, string.Empty, files.Contains));
    }

    [TestMethod]
    public void TheRuntimes_AreNamedByTheirNuspec_ElseByTheirFolder()
    {
        using var temp = new TempFolder();
        temp.Write("The MIT License (MIT)\n\nCopyright (c) .NET Foundation and Contributors", LicenceFolder.Runtimes, DotnetFolder, "LICENSE.TXT");
        temp.Write(".NET Runtime uses third-party libraries", LicenceFolder.Runtimes, DotnetFolder, "THIRD-PARTY-NOTICES.TXT");
        temp.Write(RuntimeNuspec, LicenceFolder.Runtimes, DotnetFolder, "microsoft.netcore.app.runtime.win-x64.nuspec");
        temp.Write("MICROSOFT SOFTWARE LICENSE TERMS\r\nMICROSOFT WINDOWS APP SDK", LicenceFolder.Runtimes, "Microsoft.WindowsAppSDK-1.6.250205002", "license.txt");
        temp.Write(AppSdkNuspec, LicenceFolder.Runtimes, "Microsoft.WindowsAppSDK-1.6.250205002", "microsoft.windowsappsdk.nuspec");
        // From the .NET SDK's packs folder: no .nuspec.
        temp.Write("\n  The MIT License (MIT)\n", LicenceFolder.Runtimes, "Microsoft.Windows.SDK.NET.Ref-10.0.19041.57", "LICENSE.txt");
        // A .nuspec alone is no piece of the list.
        temp.Write(AppSdkNuspec, LicenceFolder.Runtimes, "Only.Nuspec-1.0.0", "only.nuspec");

        IReadOnlyList<RuntimePackage> packages = RuntimePackages.Read(Path.Combine(temp.Root, LicenceFolder.Runtimes));
        CollectionAssert.AreEqual(
            new[] { "Microsoft.NETCore.App.Runtime.win-x64 8.0.11", "Microsoft.Windows.SDK.NET.Ref 10.0.19041.57", "Microsoft.WindowsAppSDK 1.6.250205002" },
            packages.Select(p => p.Entry.Id).ToArray(), "by folder name");

        LicenceEntry dotnet = packages[0].Entry;
        Assert.AreEqual("MIT", dotnet.Licence, "the licence expression of its .nuspec");
        Assert.AreEqual("https://github.com/dotnet/runtime", dotnet.Repository, "its repository before its project page");
        Assert.IsTrue(dotnet.InProgram);
        Assert.IsNull(dotnet.Note);
        CollectionAssert.AreEqual(
            new[] { "third-party-licences/" + DotnetFolder + "/LICENSE.TXT", "third-party-licences/" + DotnetFolder + "/THIRD-PARTY-NOTICES.TXT" },
            dotnet.TextKeys.ToArray());
        Assert.AreEqual(2, packages[0].Texts.Count, "the .nuspec is no licence text");

        LicenceEntry sdk = packages[1].Entry;
        Assert.AreEqual("The MIT License (MIT)", sdk.Licence, "no .nuspec: the first line of its licence file");
        Assert.AreEqual(string.Empty, sdk.Repository);

        LicenceEntry appSdk = packages[2].Entry;
        Assert.AreEqual("MICROSOFT SOFTWARE LICENSE TERMS", appSdk.Licence, "the first line of the licence file its .nuspec names");
        Assert.AreEqual("https://github.com/microsoft/WindowsAppSDK", appSdk.Repository, "no repository: its project page");

        Assert.AreEqual(0, RuntimePackages.Read(Path.Combine(temp.Root, "not-there")).Count);
    }

    [TestMethod]
    public void ANuspecThatIsNotPlainXml_IsNotRead()
    {
        using var temp = new TempFolder();
        // A document type (its entity could read another file) is refused: the folder names the package.
        temp.Write("""
            <?xml version="1.0"?>
            <!DOCTYPE package [<!ENTITY id SYSTEM "file:///etc/hostname">]>
            <package><metadata><id>&id;</id><version>9.9.9</version><license type="expression">MIT</license></metadata></package>
            """, "Some.Package-2.0.1", "some.package.nuspec");
        temp.Write("Apache License\nVersion 2.0, January 2004", "Some.Package-2.0.1", "LICENSE");
        temp.Write("<package><metadata>", "Broken-1.0.0", "broken.nuspec");
        temp.Write("Zero-Clause BSD", "Broken-1.0.0", "license.md");

        IReadOnlyList<RuntimePackage> packages = RuntimePackages.Read(temp.Root);
        CollectionAssert.AreEqual(new[] { "Broken 1.0.0", "Some.Package 2.0.1" }, packages.Select(p => p.Entry.Id).ToArray());
        Assert.AreEqual("Zero-Clause BSD", packages[0].Entry.Licence);
        Assert.AreEqual("Apache License", packages[1].Entry.Licence);
    }

    [TestMethod]
    [DataRow("Microsoft.NETCore.App.Runtime.win-x64-8.0.11", "Microsoft.NETCore.App.Runtime.win-x64", "8.0.11")]
    [DataRow("Microsoft.WindowsAppSDK-1.6.250205002", "Microsoft.WindowsAppSDK", "1.6.250205002")]
    [DataRow("Some.Package-2.0.0-preview.1", "Some.Package", "2.0.0-preview.1")]
    [DataRow("x-1", "x", "1")]
    [DataRow("no-version", "no-version", "")]
    public void AFolderName_IsTheIdThenTheVersion(string folder, string name, string version)
    {
        Assert.AreEqual((name, version), RuntimePackages.SplitFolderName(folder));
    }

    [TestMethod]
    public void ALicenceFilesFirstLine_NamesItWhenShort()
    {
        Assert.AreEqual("The MIT License (MIT)", RuntimePackages.FirstLine("\r\n   \r\n  The MIT License (MIT)  \r\nCopyright"));
        Assert.AreEqual(new string('x', 80), RuntimePackages.FirstLine(new string('x', 80)));
        Assert.AreEqual(string.Empty, RuntimePackages.FirstLine(new string('x', 81)), "a long first line is no name");
        Assert.AreEqual(string.Empty, RuntimePackages.FirstLine(string.Empty));
        Assert.AreEqual(string.Empty, RuntimePackages.FirstLine("\n \n"));
    }

    [TestMethod]
    public void ThePackagesList_HasTheRuntimesAmongTheProgramsPieces_ByName()
    {
        using var temp = new TempFolder();
        temp.Write(Sample, LicenceFolder.List);
        temp.Write(RuntimeNuspec, LicenceFolder.Runtimes, DotnetFolder, "microsoft.netcore.app.runtime.win-x64.nuspec");
        temp.Write("The MIT License (MIT)", LicenceFolder.Runtimes, DotnetFolder, "LICENSE.TXT");

        LicenceList list = LicenceFolder.Read(temp.Root) ?? throw new AssertFailedException("the folder has a list");
        CollectionAssert.AreEqual(
            new[] { "adler2", "glob-match", "libsqlite3-sys", "Microsoft.NETCore.App.Runtime.win-x64", "proc-macro2", "Rust standard library", "zerocopy" },
            Names(list.Entries), "by name, whatever the case");
        LicenceEntry dotnet = Entry(list, "Microsoft.NETCore.App.Runtime.win-x64 8.0.11");
        Assert.IsTrue(dotnet.InProgram);
        CollectionAssert.AreEqual(new[] { "The MIT License (MIT)" }, list.TextsOf(dotnet).ToArray());
        Assert.AreEqual(5, list.Texts.Count, "the engine's texts and the runtime's");
        CollectionAssert.AreEqual(new[] { MitText }, list.TextsOf(Entry(list, "glob-match 0.2.1")).ToArray());

        File.Delete(Path.Combine(temp.Root, LicenceFolder.List));
        Assert.IsNull(LicenceFolder.Read(temp.Root), "a package from before the list: Raven's own licence only");
        temp.Write("{ not a list", LicenceFolder.List);
        Assert.IsNull(LicenceFolder.Read(temp.Root));
    }

    [TestMethod]
    public void TheRuntimesGoIn_WithoutMovingTwoVersionsOfOneCrate()
    {
        LicenceList two = Parse("""
            {"crates": [{"name": "syn", "version": "2.0.100", "licence": "MIT", "part": "build"},
                        {"name": "syn", "version": "1.0.109", "licence": "MIT", "part": "build"}],
             "texts": {"tmit": "MIT"}}
            """);
        Assert.AreSame(two, two.With(Array.Empty<RuntimePackage>()), "no runtimes: the list as it is");
        var runtime = new RuntimePackage(
            new LicenceEntry("Microsoft.X", "1.0", "MIT", string.Empty, new[] { "third-party-licences/Microsoft.X-1.0/LICENSE" }, LicenceList.ProgramPart, null),
            new Dictionary<string, string>(StringComparer.Ordinal) { ["third-party-licences/Microsoft.X-1.0/LICENSE"] = "MIT X" });
        LicenceList merged = two.With(new[] { runtime });
        CollectionAssert.AreEqual(new[] { "Microsoft.X 1.0", "syn 2.0.100", "syn 1.0.109" }, merged.Entries.Select(e => e.Id).ToArray());
        Assert.AreEqual("MIT", merged.Texts["tmit"]);
        CollectionAssert.AreEqual(new[] { "MIT X" }, merged.TextsOf(merged.Entries[0]).ToArray());
    }

    [TestMethod]
    public void ALongText_IsShownInBlocksThatGiveItBack()
    {
        string text = string.Join("\r\n", Enumerable.Range(1, 250).Select(i => "line " + i)) + "\r\n";
        IReadOnlyList<string> blocks = LicenceSheet.Blocks(text);
        CollectionAssert.AreEqual(new[] { 120, 120, 10 }, blocks.Select(b => b.Split('\n').Length).ToArray());
        Assert.AreEqual("line 121", blocks[1].Split('\n')[0]);
        Assert.AreEqual(text.Replace("\r\n", "\n").TrimEnd('\n'), string.Join("\n", blocks), "one under the other, the text again");
        CollectionAssert.AreEqual(new[] { "a\nb", "c" }, LicenceSheet.Blocks("a\r\nb\rc\n\n", lines: 2).ToArray());
        CollectionAssert.AreEqual(new[] { string.Empty }, LicenceSheet.Blocks(string.Empty).ToArray());
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => { _ = LicenceSheet.Blocks("a", lines: 0); });
    }

    [TestMethod]
    public void RavensOwnSheet_IsItsNoticeThenItsLicence()
    {
        using var temp = new TempFolder();
        temp.Write("GNU AFFERO GENERAL PUBLIC LICENSE", LicenceFolder.Own);
        temp.Write("Raven, its copyright", LicenceFolder.Notice);
        LicenceSheet sheet = LicenceSheet.Raven(temp.Root);
        Assert.AreEqual(Loc.Get("app.name"), sheet.Title);
        Assert.AreEqual(Loc.Get("licences.raven"), sheet.Licence);
        Assert.AreEqual(LicenceFolder.SourceUrl, sheet.Source);
        Assert.IsNull(sheet.Note);
        CollectionAssert.AreEqual(new[] { "Raven, its copyright", "GNU AFFERO GENERAL PUBLIC LICENSE" }, sheet.Texts.ToArray());
        File.Delete(Path.Combine(temp.Root, LicenceFolder.Notice));
        CollectionAssert.AreEqual(new[] { "GNU AFFERO GENERAL PUBLIC LICENSE" }, LicenceSheet.Raven(temp.Root).Texts.ToArray(), "a text that is not there is left out");
    }

    [TestMethod]
    public void APiecesSheet_IsItsWordsAndItsTexts()
    {
        LicenceList list = Parse(Sample);
        LicenceSheet sheet = LicenceSheet.For(list, Entry(list, "libsqlite3-sys 0.38.2+raven.sqlcipher.4.17.0"));
        Assert.AreEqual("libsqlite3-sys 0.38.2+raven.sqlcipher.4.17.0", sheet.Title);
        Assert.AreEqual("MIT", sheet.Licence);
        Assert.AreEqual("https://github.com/rusqlite/rusqlite", sheet.Source);
        StringAssert.StartsWith(sheet.Note ?? string.Empty, "With a change for Raven");
        CollectionAssert.AreEqual(new[] { MitText }, sheet.Texts.ToArray());
        var unversioned = new LicenceEntry("Microsoft.X", string.Empty, string.Empty, string.Empty, Array.Empty<string>(), LicenceList.ProgramPart, null);
        Assert.AreEqual("Microsoft.X", unversioned.Title, "no version: the name alone");
    }
}
