using System;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Presentation;

namespace Raven.Windows.Tests;

/// <summary>The main window's short cuts: one for each action, and the keys their words name.</summary>
[TestClass]
public sealed class ShortCutsTests
{
    [TestMethod]
    public void EveryActionHasOne_AndNoKeyDoesTwoThings()
    {
        CollectionAssert.AreEquivalent(Enum.GetValues<ShortCutAction>(), ShortCuts.All.Select(s => s.Action).ToArray());
        Assert.AreEqual(ShortCuts.All.Count, ShortCuts.All.Select(s => s.Key).Distinct().Count());
        Assert.AreEqual("Ctrl+N Ctrl+F Ctrl+,", string.Join(" ", ShortCuts.All.Select(s => s.Text)));
    }

    /// <summary>A letter's key code is the capital letter; the comma key is VK_OEM_COMMA (0xBC).</summary>
    [TestMethod]
    public void TheKeyIsTheOneTheWordsName()
    {
        foreach (ShortCut s in ShortCuts.All)
        {
            char named = s.Text[^1];
            Assert.AreEqual(named == ',' ? 0xBC : named, s.Key, s.Text);
        }
    }

    /// <summary>The page acts on each of them, and never under an open dialog.</summary>
    [TestMethod]
    public void TheMainScreenActsOnEach()
    {
        string page = File.ReadAllText(Path.Combine(RepoPaths.RequireWindowsRoot(), "src", "Raven.Windows", "Views", "ShellPage.xaml.cs"));
        foreach (ShortCutAction action in Enum.GetValues<ShortCutAction>()) StringAssert.Contains(page, "ShortCutAction." + action);
        StringAssert.Contains(page, "if (!Ui.DialogOpen) Act(shortCut.Action);");
    }
}
