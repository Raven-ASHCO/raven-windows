using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Text;

namespace Raven.Windows.Tests;

/// <summary>
/// The texts only this app shows for now (Text/strings.windows.json): the table loads, every key
/// the code uses is there, and every text keeps the house rules (plain words: no hyphens, dashes
/// or apostrophes; only the placeholders the code fills; no key that the shared table also has).
/// </summary>
[TestClass]
public sealed class WindowsTextTests
{
    private static readonly Regex KeyLiteral = new("\"(windows(?:\\.[A-Za-z0-9]+)+)\"", RegexOptions.Compiled);
    private static readonly Regex Placeholder = new("\\{([A-Za-z]+)\\}", RegexOptions.Compiled);

    [TestMethod]
    public void TheTableLoads()
    {
        Assert.AreEqual(64, WindowsText.Keys.Count);
        Assert.IsFalse(WindowsText.Has("_note"), "comment keys are skipped");
        Assert.AreEqual("Photo", WindowsText.Get("windows.photo"));
        Assert.AreEqual("Your picture", WindowsText.Get("windows.picture.title"));
        Assert.AreEqual("[windows.no.such]", WindowsText.Get("windows.no.such"));
        Assert.AreEqual("Photo from Ali", WindowsText.Format("windows.photo.from", ("name", "Ali")));
        Assert.AreEqual("1 of 3 friends have it.", WindowsText.Format("windows.picture.haveIt", ("have", 1), ("n", 3)));
        foreach (string key in WindowsText.Keys)
        {
            Assert.IsTrue(key.StartsWith("windows.", StringComparison.Ordinal), key);
            Assert.IsFalse(string.IsNullOrWhiteSpace(WindowsText.Get(key)), key);
        }
    }

    [TestMethod]
    public void EveryKeyTheCodeUses_IsThere()
    {
        string root = RepoPaths.RequireWindowsRoot();
        var used = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal)
                || file.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                continue;
            foreach (Match m in KeyLiteral.Matches(File.ReadAllText(file))) used[m.Groups[1].Value] = Path.GetFileName(file);
        }
        Assert.IsTrue(used.Count >= 20, "the scan found the keys");
        string[] unknown = used.Where(u => !WindowsText.Has(u.Key)).Select(u => $"{u.Key} ({u.Value})").ToArray();
        Assert.AreEqual(0, unknown.Length, "Keys used but not in Text/strings.windows.json: " + string.Join(", ", unknown));
    }

    [TestMethod]
    public void EveryTextIsPlainWords()
    {
        char[] banned = { '-', '‐', '‑', '‒', '–', '—', '―', '−', '\'', '‘', '’' };
        var names = new HashSet<string>(StringComparer.Ordinal) { "name", "n", "have" };
        foreach (string key in WindowsText.Keys)
        {
            string text = WindowsText.Get(key);
            Assert.AreEqual(-1, text.IndexOfAny(banned), $"{key}: no hyphen, dash or apostrophe");
            Assert.AreEqual(text.Trim(), text, key);
            foreach (Match m in Placeholder.Matches(text)) Assert.IsTrue(names.Contains(m.Groups[1].Value), $"{key}: {{{m.Groups[1].Value}}}");
        }
    }

    [TestMethod]
    public void NoKeyIsAlsoInTheSharedTable()
    {
        string[] both = WindowsText.Keys.Where(Loc.Has).ToArray();
        Assert.AreEqual(0, both.Length, string.Join(", ", both));
    }
}
