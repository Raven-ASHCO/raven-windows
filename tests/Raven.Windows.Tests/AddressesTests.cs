using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Raven.Windows.Tests;

/// <summary>
/// Every address written in this repository (code, tests, the demo, docs, CI) is a documentation
/// address (RFC 5737: 192.0.2.0/24, 198.51.100.0/24, 203.0.113.0/24; RFC 3849 and RFC 9637:
/// 2001:db8::/32, 3fff::/20), or, where the code or a test needs it, loopback, the unspecified
/// address or a link-local one: never a private, public or real looking one. The core submodule
/// is not read here.
/// </summary>
[TestClass]
public sealed class AddressesTests
{
    private static readonly string[] Folders = { "src", "tests", "tools", ".github" };
    private static readonly string[] RootFiles =
        { "README.md", "CONTRIBUTING.md", "SECURITY.md", "NOTICE", "Directory.Build.props", "Directory.Packages.props", "Raven.Windows.sln" };
    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".cs", ".xaml", ".csproj", ".props", ".md", ".yml", ".yaml", ".json", ".py", ".ps1", ".appxmanifest", ".manifest", ".txt" };
    private static readonly HashSet<string> SkippedFolders = new(StringComparer.OrdinalIgnoreCase)
        { "bin", "obj", "TestResults", "AppPackages", "BundleArtifacts", ".vs" };

    /// <summary>A version of a manifest or a project (Version="0.1.0.0") is no address.</summary>
    private static readonly Regex VersionValue = new(@"\w*[Vv]ersion\w*=(?:""[^""]*""|'[^']*')", RegexOptions.Compiled);
    private static readonly Regex DottedRun = new(@"[0-9.]+", RegexOptions.Compiled);

    [TestMethod]
    public void EveryAddressWrittenHere_IsADocumentationOne()
    {
        string root = RepoPaths.RequireWindowsRoot();
        var files = new List<string>();
        foreach (string folder in Folders) Collect(Path.Combine(root, folder), files);
        files.AddRange(RootFiles.Select(f => Path.Combine(root, f)).Where(File.Exists));
        int seen = 0;
        var bad = new List<string>();
        foreach (string file in files)
        {
            string[] lines = File.ReadAllLines(file);
            for (int n = 0; n < lines.Length; n++)
            {
                string at = Path.GetRelativePath(root, file) + ":" + (n + 1) + ": ";
                foreach (byte[] ip in V4In(lines[n]))
                {
                    seen++;
                    if (!AllowedV4(ip)) bad.Add(at + new IPAddress(ip));
                }
                foreach (IPAddress ip in V6In(lines[n]))
                {
                    seen++;
                    if (!AllowedV6(ip)) bad.Add(at + ip);
                }
            }
        }
        Assert.IsTrue(seen > 40, $"the scanner found the addresses ({seen})");
        Assert.AreEqual(0, bad.Count,
            "write a documentation address instead (192.0.2.x, 198.51.100.x, 203.0.113.x, 2001:db8::x):\n" + string.Join("\n", bad));
    }

    [TestMethod]
    public void TheScanner_FindsAddresses_AndTellsThemApart()
    {
        CollectionAssert.AreEqual(new[] { "192.0.2.50", "127.0.0.1" },
            V4In("lan=192.0.2.50:7420 (/ip4/127.0.0.1/tcp/1), not 0.1.2 or 0.1.2.3.4 or 1.2.3.256").Select(b => new IPAddress(b).ToString()).ToArray());
        Assert.AreEqual(0, V4In("<Identity Version='0.1.0.0' /> <assemblyIdentity version='1.0.0.0' />").Count, "a version is no address");
        CollectionAssert.AreEqual(new[] { "fe80::1", "::1", "2001:db8::7" },
            V6In("/ip6/fe80::1%12/tcp/1 \"[::1]:7420\" `2001:db8::7` global::System [RavenReleaseSmoke]::Call").Select(ip => ip.ToString()).ToArray());
        // Neither a documentation nor a special address: the benchmarking ranges (RFC 2544, RFC 5180) stand in for any other.
        Assert.IsFalse(AllowedV4(new byte[] { 198, 18, 0, 1 }));
        Assert.IsFalse(AllowedV4(new byte[] { 192, 168, 1, 50 }));
        Assert.IsFalse(AllowedV6(new IPAddress(new byte[] { 0x20, 0x01, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1 })));
        Assert.IsTrue(AllowedV4(new byte[] { 198, 51, 100, 24 }));
        Assert.IsTrue(AllowedV6(IPAddress.Parse("3fff::1")));
    }

    /// <summary>
    /// The dotted quads of a line: a run of digits and dots with exactly three dots and four numbers
    /// up to 255 (a version such as 0.1.2 or 0.1.2.3.4 is none).
    /// </summary>
    private static IReadOnlyList<byte[]> V4In(string line)
    {
        var found = new List<byte[]>();
        foreach (Match run in DottedRun.Matches(VersionValue.Replace(line, string.Empty)))
        {
            string[] parts = run.Value.Trim('.').Split('.');
            if (parts.Length != 4) continue;
            var bytes = new byte[4];
            bool ok = true;
            for (int i = 0; i < 4 && ok; i++)
                ok = parts[i].Length is > 0 and <= 3 && byte.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out bytes[i]);
            if (ok) found.Add(bytes);
        }
        return found;
    }

    /// <summary>
    /// The IPv6 addresses of a line: after /ip6/ in a multiaddr, and a quoted text, a code span or a
    /// bracketed host that reads as one (its zone after % left out).
    /// </summary>
    private static IReadOnlyList<IPAddress> V6In(string line)
    {
        var candidates = new List<string>();
        for (int i = line.IndexOf("/ip6/", StringComparison.Ordinal); i >= 0; i = line.IndexOf("/ip6/", i + 5, StringComparison.Ordinal))
            candidates.Add(line[(i + 5)..].Split('/')[0]);
        candidates.AddRange(line.Split(new[] { '"', '`' }).Where((_, n) => n % 2 == 1));
        candidates.AddRange(line.Split('[').Skip(1));
        var found = new List<IPAddress>();
        foreach (string candidate in candidates)
        {
            string host = candidate.TrimStart('[').Split(new[] { ']', '%' })[0];
            if (host.Contains(':') && IPAddress.TryParse(host, out IPAddress? ip) && ip.AddressFamily == AddressFamily.InterNetworkV6
                && !found.Contains(ip))
                found.Add(ip);
        }
        return found;
    }

    private static bool AllowedV4(byte[] b)
        => (b[0] == 192 && b[1] == 0 && b[2] == 2) || (b[0] == 198 && b[1] == 51 && b[2] == 100) || (b[0] == 203 && b[1] == 0 && b[2] == 113)
           || b[0] == 127 || (b[0] == 0 && b[1] == 0 && b[2] == 0 && b[3] == 0) || (b[0] == 169 && b[1] == 254);

    private static bool AllowedV6(IPAddress ip)
    {
        byte[] b = ip.GetAddressBytes();
        bool documentation = (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8) || (b[0] == 0x3f && b[1] == 0xff && b[2] < 0x10);
        return documentation || IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.IPv6Any) || ip.IsIPv6LinkLocal;
    }

    private static void Collect(string dir, List<string> files)
    {
        if (!Directory.Exists(dir)) return;
        foreach (string sub in Directory.EnumerateDirectories(dir))
        {
            if (!SkippedFolders.Contains(Path.GetFileName(sub))) Collect(sub, files);
        }
        files.AddRange(Directory.EnumerateFiles(dir).Where(f => TextExtensions.Contains(Path.GetExtension(f))));
    }
}
