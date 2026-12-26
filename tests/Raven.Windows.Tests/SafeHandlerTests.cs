using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Raven.Windows.Core.Presentation;

namespace Raven.Windows.Tests;

/// <summary>Nothing a click starts can end the app: all of it runs inside SafeHandler's catch.</summary>
[TestClass]
public sealed class SafeHandlerTests
{
    [TestMethod]
    public async Task WhatThrowsIsSaid_AndGoesNoFurther()
    {
        var said = new List<string>();
        await SafeHandler.RunAsync("at once", () => throw new InvalidOperationException("one"), ex => said.Add(ex.Message));
        await SafeHandler.RunAsync("later", async () =>
        {
            await Task.Yield();
            throw new InvalidOperationException("two");
        }, ex => said.Add(ex.Message));
        CollectionAssert.AreEqual(new[] { "one", "two" }, said);

        // Nobody to tell, and an error bar that fails itself (its page is gone): still nothing gets out.
        await SafeHandler.RunAsync("quiet", () => throw new InvalidOperationException("three"));
        await SafeHandler.RunAsync("twice", () => throw new InvalidOperationException("four"), _ => throw new InvalidOperationException("five"));
        Assert.AreEqual(2, said.Count);
    }

    [TestMethod]
    public async Task TheWorkRunsAtOnce_UntilItsFirstWait()
    {
        var gate = new TaskCompletionSource();
        var steps = new List<string>();
        Task running = SafeHandler.RunAsync("a drop", async () =>
        {
            steps.Add("handled");
            await gate.Task;
            steps.Add("read");
        }, _ => steps.Add("failed"));
        CollectionAssert.AreEqual(new[] { "handled" }, steps, "a drop is marked handled before the handler returns");
        gate.SetResult();
        await running;
        CollectionAssert.AreEqual(new[] { "handled", "read" }, steps, "nothing failed, nothing is said");
    }

    /// <summary>No async void in the app: no such method, no async lambda given to an event or to the dispatcher.</summary>
    [TestMethod]
    public void TheAppHasNoAsyncVoid()
    {
        var asyncVoid = new Regex(@"\basync\s+void\b|\+=\s*async\b|\bTryEnqueue\s*\([^;{]*\basync\b|\bnew\s+Action\s*\(\s*async\b");
        string root = RepoPaths.RequireWindowsRoot();
        var found = new List<string>();
        foreach (string file in Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Split(Path.DirectorySeparatorChar).Any(part => part is "obj" or "bin")) continue;
            string code = Regex.Replace(File.ReadAllText(file), @"//[^\n]*", string.Empty);
            found.AddRange(asyncVoid.Matches(code).Select(m => Path.GetFileName(file) + ": " + m.Value));
        }
        Assert.AreEqual(0, found.Count, "an async void handler that throws ends the app; use SafeHandler: " + string.Join("; ", found));
    }
}
