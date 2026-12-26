using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Presentation;

namespace Raven.Windows.Tests;

/// <summary>Start at login: off until the person turns it on, and Windows' own switch has the last word.</summary>
[TestClass]
public sealed class StartAtLoginTests
{
    private const string Exe = @"C:\Apps\Raven\Raven.exe";
    private const string Line = "\"" + Exe + "\" --at-login";

    private sealed class Entry : IStartupEntry
    {
        public string? Command { get; set; }
        public byte[]? Approval { get; set; }
    }

    [TestMethod]
    public void ItIsOffUntilTurnedOn_AndGoesAgain()
    {
        var entry = new Entry();
        var login = new StartAtLogin(entry, Exe);
        Assert.AreEqual(StartAtLoginState.Off, login.State);
        Assert.IsNull(entry.Command, "looking writes nothing");
        login.Set(true);
        Assert.AreEqual(Line, entry.Command);
        Assert.AreEqual(StartAtLoginState.On, login.State);
        Assert.AreEqual(StartAtLoginState.On, new StartAtLogin(entry, Exe.ToUpperInvariant()).State, "Windows paths have no case");
        login.Set(false);
        Assert.IsNull(entry.Command);
    }

    [TestMethod]
    public void WhatThePersonSwitchedOffInWindows_StaysOff()
    {
        var entry = new Entry { Command = Line };
        var login = new StartAtLogin(entry, Exe);
        foreach (byte on in new byte[] { 2, 6 })
        {
            entry.Approval = new byte[] { on, 0, 0, 0 };
            Assert.AreEqual(StartAtLoginState.On, login.State);
        }
        entry.Approval = new byte[] { 3, 0, 0, 0, 1, 2, 3, 4 };
        Assert.AreEqual(StartAtLoginState.HeldByWindows, login.State);
        login.Set(true);
        Assert.AreEqual(StartAtLoginState.HeldByWindows, login.State, "Raven does not overrule it");
        entry.Approval = Array.Empty<byte>();
        Assert.AreEqual(StartAtLoginState.On, login.State);
    }

    [TestMethod]
    public void AnotherCopysLineIsNotThisOnes()
    {
        const string other = "\"C:\\Old\\Raven.exe\" --at-login";
        var entry = new Entry { Command = other };
        var login = new StartAtLogin(entry, Exe);
        Assert.AreEqual(StartAtLoginState.Off, login.State);
        login.Set(false);
        Assert.AreEqual(other, entry.Command, "not this one's to remove");
        login.Set(true);
        Assert.AreEqual(Line, entry.Command);
    }

    [TestMethod]
    public void OnlyWindowsStartHidesTheWindow()
    {
        Assert.IsTrue(StartAtLogin.IsLoginStart(new[] { Exe, "--at-login" }));
        Assert.IsFalse(StartAtLogin.IsLoginStart(new[] { Exe }));
        Assert.IsFalse(StartAtLogin.IsLoginStart(new[] { Exe, "--AT-LOGIN" }));
    }

    /// <summary>uninstall.ps1 takes the line away: the same key and name as the app writes. install.ps1 adds none.</summary>
    [TestMethod]
    public void TheUninstallerTakesTheLineAway()
    {
        string package = Path.Combine(RepoPaths.RequireWindowsRoot(), "tools", "package");
        string uninstall = File.ReadAllText(Path.Combine(package, "uninstall.ps1"));
        StringAssert.Contains(uninstall, "'HKCU:\\" + StartAtLogin.RunKey + "'");
        StringAssert.Contains(uninstall, "'HKCU:\\" + StartAtLogin.ApprovedKey + "'");
        StringAssert.Contains(uninstall, "-Name '" + StartAtLogin.EntryName + "'");
        string install = File.ReadAllText(Path.Combine(package, "install.ps1"));
        Assert.IsFalse(install.Contains(StartAtLogin.RunKey, StringComparison.OrdinalIgnoreCase), "off until the person turns it on");
    }
}
