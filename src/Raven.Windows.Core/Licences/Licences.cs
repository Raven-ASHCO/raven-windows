using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Raven.Windows.Core.Text;

namespace Raven.Windows.Core.Licences;

/// <summary>
/// The licences a package of Raven for Windows carries next to Raven.exe (tools/make-release.ps1):
/// Raven's own (<see cref="Own"/>, <see cref="Notice"/>), <see cref="ThirdParty"/> (the software of
/// other authors in the engine, each piece with its licence text), the same list as data
/// (<see cref="List"/>), and <see cref="Runtimes"/>\ (the licence files of the Microsoft runtimes
/// next to Raven.exe, one folder per package, each with the package's own description of itself).
/// Settings &gt; About &gt; Open source licences shows them.
/// <para>
/// A build that is not packaged (dotnet build, the tests) has none of these files, and About then
/// has no row for them; <see cref="EnvironmentVariable"/> names a folder that has them (a build run
/// from its folder, the pictures of the page).
/// </para>
/// </summary>
public static class LicenceFolder
{
    /// <summary>Raven's own licence, the GNU Affero General Public License.</summary>
    public const string Own = "LICENSE";

    /// <summary>Who holds Raven's copyright, and the terms beside its licence.</summary>
    public const string Notice = "NOTICE";

    /// <summary>The software of other authors in the engine, each piece with its licence text.</summary>
    public const string ThirdParty = "THIRD-PARTY-LICENSES.txt";

    /// <summary>The same list as data (raven-core's scripts/release/third_party_licences.py write --json), which the page reads.</summary>
    public const string List = "third-party-licences.json";

    /// <summary>The folder of the Microsoft runtimes' licence files, one folder per package.</summary>
    public const string Runtimes = "third-party-licences";

    /// <summary>Names another licence folder.</summary>
    public const string EnvironmentVariable = "RAVEN_LICENCES_DIR";

    /// <summary>Where Raven's source code is published (the iPhone, Mac and Linux apps link the same).</summary>
    public const string SourceUrl = "https://github.com/Raven-ASHCO";

    /// <summary>The licence folder of this run, or null.</summary>
    public static string? Find()
        => For(Environment.GetEnvironmentVariable(EnvironmentVariable), AppContext.BaseDirectory, File.Exists);

    /// <summary>
    /// The folder <paramref name="named"/> (RAVEN_LICENCES_DIR), else the folder of Raven.exe;
    /// null when Raven's own licence is not in it.
    /// </summary>
    public static string? For(string? named, string? appFolder, Func<string, bool> isFile)
    {
        string? folder = string.IsNullOrWhiteSpace(named) ? appFolder : named;
        if (string.IsNullOrEmpty(folder)) return null;
        return isFile(Path.Combine(folder, Own)) ? folder : null;
    }

    /// <summary>
    /// The list of a licence folder: the engine's, with the Microsoft runtimes among the pieces in
    /// the programs. Null when the folder has no list (a package from before it) or it cannot be
    /// read: the page then shows Raven's own licence only.
    /// </summary>
    public static LicenceList? Read(string folder)
    {
        string? json = ReadText(Path.Combine(folder, List));
        LicenceList? list = json is null ? null : LicenceList.Parse(json);
        return list?.With(RuntimePackages.Read(Path.Combine(folder, Runtimes)));
    }

    /// <summary>
    /// Raven's own texts, word for word: <see cref="Notice"/> (who holds the copyright, and the
    /// terms beside the licence), then <see cref="Own"/>.
    /// </summary>
    public static IReadOnlyList<string> OwnTexts(string folder)
        => new[] { Notice, Own }.Select(f => ReadText(Path.Combine(folder, f))).OfType<string>().ToArray();

    internal static string? ReadText(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>One piece of the list: a crate of the engine, or a Microsoft runtime package.</summary>
public sealed class LicenceEntry
{
    public LicenceEntry(string name, string version, string licence, string repository, IReadOnlyList<string> textKeys, string part, string? note)
    {
        Name = name;
        Version = version;
        Licence = licence;
        Repository = repository;
        TextKeys = textKeys;
        Part = part;
        Note = note;
    }

    public string Name { get; }
    public string Version { get; }

    /// <summary>The licence, as the list names it (an SPDX expression for a crate); can be empty.</summary>
    public string Licence { get; }

    /// <summary>Where its source is; can be empty.</summary>
    public string Repository { get; }

    /// <summary>The keys of its texts in <see cref="LicenceList.Texts"/>, in their order.</summary>
    public IReadOnlyList<string> TextKeys { get; }

    /// <summary><c>program</c>: in the programs; else used to build them (macro crates and their parts).</summary>
    public string Part { get; }

    /// <summary>What the list says beside the licence (a change Raven carries, a choice between licences).</summary>
    public string? Note { get; }

    /// <summary>Name and version: one piece of the list.</summary>
    public string Id => Name + " " + Version;

    public string Title => Version.Length == 0 ? Name : Id;

    /// <summary>In the programs, not only used to build them.</summary>
    public bool InProgram => Part == LicenceList.ProgramPart;

    /// <summary>The name or the licence holds <paramref name="query"/>, whatever the case (every entry for an empty one).</summary>
    public bool Matches(string? query)
    {
        string q = (query ?? string.Empty).Trim();
        return q.Length == 0
            || Name.Contains(q, StringComparison.OrdinalIgnoreCase)
            || Licence.Contains(q, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// The software of other authors in Raven and its licence texts, as raven-core's
/// scripts/release/third_party_licences.py writes it (--json; the iPhone, Mac and Linux apps read
/// the same shape). Each text is there once, under a key; an entry names the keys of its texts.
/// </summary>
public sealed class LicenceList
{
    public const string ProgramPart = "program";

    public LicenceList(IReadOnlyList<LicenceEntry> entries, IReadOnlyDictionary<string, string> texts)
    {
        Entries = entries;
        Texts = texts;
    }

    /// <summary>Every piece, in the list's order (by name, whatever the case).</summary>
    public IReadOnlyList<LicenceEntry> Entries { get; }

    public IReadOnlyDictionary<string, string> Texts { get; }

    /// <summary>The list in <paramref name="json"/>, or null when it is not one.</summary>
    public static LicenceList? Parse(string json)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(json);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("crates", out JsonElement crates) || crates.ValueKind != JsonValueKind.Array
                || !root.TryGetProperty("texts", out JsonElement texts) || texts.ValueKind != JsonValueKind.Object)
            {
                return null;
            }
            var entries = new List<LicenceEntry>();
            foreach (JsonElement c in crates.EnumerateArray())
            {
                if (c.ValueKind != JsonValueKind.Object) return null;
                string? name = Text(c, "name");
                string? version = Text(c, "version");
                string? licence = Text(c, "licence");
                string? part = Text(c, "part");
                if (name is null || version is null || licence is null || part is null) return null;
                var keys = new List<string>();
                if (c.TryGetProperty("texts", out JsonElement k))
                {
                    if (k.ValueKind != JsonValueKind.Array) return null;
                    foreach (JsonElement key in k.EnumerateArray())
                    {
                        if (key.ValueKind != JsonValueKind.String) return null;
                        keys.Add(key.GetString()!);
                    }
                }
                string? note = Text(c, "note");
                entries.Add(new LicenceEntry(
                    TextSanitizer.SingleLine(name),
                    TextSanitizer.SingleLine(version),
                    TextSanitizer.SingleLine(licence),
                    TextSanitizer.SingleLine(Text(c, "repository")),
                    keys,
                    part,
                    string.IsNullOrWhiteSpace(note) ? null : TextSanitizer.SingleLine(note)));
            }
            var table = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (JsonProperty text in texts.EnumerateObject())
            {
                if (text.Value.ValueKind != JsonValueKind.String) return null;
                table[text.Name] = text.Value.GetString()!;
            }
            return new LicenceList(entries, table);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? Text(JsonElement element, string property)
        => element.TryGetProperty(property, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    /// <summary>The entries <paramref name="query"/> finds, in the list's order.</summary>
    public IEnumerable<LicenceEntry> Matching(string? query) => Entries.Where(e => e.Matches(query));

    public LicenceEntry? Entry(string id) => Entries.FirstOrDefault(e => e.Id == id);

    /// <summary>An entry's texts, in its order.</summary>
    public IReadOnlyList<string> TextsOf(LicenceEntry entry)
        => entry.TextKeys.Select(k => Texts.TryGetValue(k, out string? text) ? text : null).OfType<string>().ToArray();

    /// <summary>
    /// This list with <paramref name="packages"/> among its pieces, each at its place by name
    /// (the order the list is written in: by name, whatever the case).
    /// </summary>
    public LicenceList With(IReadOnlyList<RuntimePackage> packages)
    {
        if (packages.Count == 0) return this;
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (KeyValuePair<string, string> text in Texts) texts[text.Key] = text.Value;
        foreach (RuntimePackage package in packages)
        {
            foreach (KeyValuePair<string, string> text in package.Texts) texts[text.Key] = text.Value;
        }
        // OrderBy is stable: two versions of one crate keep the list's order.
        LicenceEntry[] entries = Entries.Concat(packages.Select(p => p.Entry))
            .OrderBy(e => e.Name.ToLowerInvariant(), StringComparer.Ordinal)
            .ToArray();
        return new LicenceList(entries, texts);
    }
}

/// <summary>A Microsoft runtime package next to Raven.exe: its piece of the list and its licence texts.</summary>
public sealed class RuntimePackage
{
    public RuntimePackage(LicenceEntry entry, IReadOnlyDictionary<string, string> texts)
    {
        Entry = entry;
        Texts = texts;
    }

    public LicenceEntry Entry { get; }
    public IReadOnlyDictionary<string, string> Texts { get; }
}

/// <summary>
/// The Microsoft runtimes' licences in a package (tools/make-release.ps1): one folder per package,
/// named &lt;id&gt;-&lt;version&gt;, with the package's licence and notice files and its .nuspec (the
/// package's own description: its id, version, licence and source).
/// </summary>
public static class RuntimePackages
{
    /// <summary>A licence named by a file has the first line of that file as its name, when it is this short.</summary>
    private const int TitleLength = 80;

    /// <summary>The packages in <paramref name="folder"/>, by folder name; none when it is not there.</summary>
    public static IReadOnlyList<RuntimePackage> Read(string folder)
    {
        var packages = new List<RuntimePackage>();
        string[] dirs;
        try
        {
            if (!Directory.Exists(folder)) return packages;
            dirs = Directory.GetDirectories(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return packages;
        }
        foreach (string dir in dirs.OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase))
        {
            if (ReadOne(dir) is RuntimePackage package) packages.Add(package);
        }
        return packages;
    }

    private static RuntimePackage? ReadOne(string dir)
    {
        string folderName = Path.GetFileName(dir);
        string[] files;
        try
        {
            files = Directory.GetFiles(dir).OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        string? nuspec = files.FirstOrDefault(IsNuspec);
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        var keys = new List<string>();
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string file in files.Where(f => !IsNuspec(f)))
        {
            if (LicenceFolder.ReadText(file) is not string text) continue;
            string key = LicenceFolder.Runtimes + "/" + folderName + "/" + Path.GetFileName(file);
            texts[key] = text;
            keys.Add(key);
            byName[Path.GetFileName(file)] = text;
        }
        if (keys.Count == 0) return null;
        (string name, string version) = SplitFolderName(folderName);
        string licence = string.Empty;
        string repository = string.Empty;
        if (nuspec is not null && Describe(nuspec) is Description d)
        {
            if (d.Id.Length > 0) name = d.Id;
            if (d.Version.Length > 0) version = d.Version;
            repository = d.Source;
            if (d.Expression.Length > 0) licence = d.Expression;
            else if (d.LicenceFile.Length > 0 && byName.TryGetValue(Path.GetFileName(d.LicenceFile.Replace('\\', '/')), out string? named))
                licence = FirstLine(named);
        }
        if (licence.Length == 0)
        {
            // No .nuspec (a package of the .NET SDK's packs folder), or one that names no licence:
            // the first line of the package's own licence file, which names it.
            foreach (string file in files)
            {
                string fileName = Path.GetFileName(file);
                if (fileName.StartsWith("licen", StringComparison.OrdinalIgnoreCase) && byName.TryGetValue(fileName, out string? own))
                {
                    licence = FirstLine(own);
                    break;
                }
            }
        }
        var entry = new LicenceEntry(
            TextSanitizer.SingleLine(name),
            TextSanitizer.SingleLine(version),
            TextSanitizer.SingleLine(licence),
            TextSanitizer.SingleLine(repository),
            keys,
            LicenceList.ProgramPart,
            null);
        return new RuntimePackage(entry, texts);
    }

    private static bool IsNuspec(string file) => file.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// "&lt;id&gt;-&lt;version&gt;": the version begins after the last hyphen that a digit follows
    /// (an id can hold hyphens, as in Microsoft.NETCore.App.Runtime.win-x64).
    /// </summary>
    public static (string Name, string Version) SplitFolderName(string folderName)
    {
        for (int i = folderName.Length - 2; i > 0; i--)
        {
            if (folderName[i] == '-' && char.IsAsciiDigit(folderName[i + 1]))
                return (folderName[..i], folderName[(i + 1)..]);
        }
        return (folderName, string.Empty);
    }

    /// <summary>The first line of a licence text that is not empty, when it is short enough to name it.</summary>
    public static string FirstLine(string text)
    {
        foreach (string line in text.Split('\n'))
        {
            string t = line.Trim();
            if (t.Length == 0) continue;
            return t.Length <= TitleLength ? t : string.Empty;
        }
        return string.Empty;
    }

    private sealed record Description(string Id, string Version, string Expression, string LicenceFile, string Source);

    /// <summary>What a .nuspec says of its package: id, version, licence (an expression or a file) and source.</summary>
    private static Description? Describe(string path)
    {
        try
        {
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using XmlReader reader = XmlReader.Create(path, settings);
            XElement? metadata = Child(XDocument.Load(reader).Root, "metadata");
            if (metadata is null) return null;
            XElement? licence = Child(metadata, "license");
            string type = licence?.Attribute("type")?.Value ?? string.Empty;
            string value = licence?.Value.Trim() ?? string.Empty;
            string repository = Child(metadata, "repository")?.Attribute("url")?.Value.Trim() ?? string.Empty;
            return new Description(
                Child(metadata, "id")?.Value.Trim() ?? string.Empty,
                Child(metadata, "version")?.Value.Trim() ?? string.Empty,
                type == "expression" ? value : string.Empty,
                type == "file" ? value : string.Empty,
                repository.Length > 0 ? repository : Child(metadata, "projectUrl")?.Value.Trim() ?? string.Empty);
        }
        catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The first child of <paramref name="parent"/> with this local name, whatever its namespace (nuspec files use several).</summary>
    private static XElement? Child(XElement? parent, string localName)
        => parent?.Elements().FirstOrDefault(e => e.Name.LocalName == localName);
}

/// <summary>What the texts sheet shows: a piece of the list, or Raven itself.</summary>
public sealed class LicenceSheet
{
    /// <summary>A text is shown in pieces of at most this many lines (one very tall text block is slow to draw).</summary>
    public const int LinesPerBlock = 120;

    public LicenceSheet(string title, string licence, string source, string? note, IReadOnlyList<string> texts)
    {
        Title = title;
        Licence = licence;
        Source = source;
        Note = note;
        Texts = texts;
    }

    public string Title { get; }
    public string Licence { get; }
    public string Source { get; }
    public string? Note { get; }

    /// <summary>The texts, word for word, in their order.</summary>
    public IReadOnlyList<string> Texts { get; }

    /// <summary>Raven's own licence, where its source is, and its texts.</summary>
    public static LicenceSheet Raven(string folder)
        => new(Loc.Get("app.name"), Loc.Get("licences.raven"), LicenceFolder.SourceUrl, null, LicenceFolder.OwnTexts(folder));

    public static LicenceSheet For(LicenceList list, LicenceEntry entry)
        => new(entry.Title, entry.Licence, entry.Repository, entry.Note, list.TextsOf(entry));

    /// <summary>
    /// <paramref name="text"/> in blocks of at most <paramref name="lines"/> lines, with its line ends
    /// as "\n": the blocks one under the other give the text back.
    /// </summary>
    public static IReadOnlyList<string> Blocks(string text, int lines = LinesPerBlock)
    {
        if (lines < 1) throw new ArgumentOutOfRangeException(nameof(lines));
        string[] all = text.Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n').Split('\n');
        var blocks = new List<string>();
        for (int i = 0; i < all.Length; i += lines)
            blocks.Add(string.Join("\n", all, i, Math.Min(lines, all.Length - i)));
        return blocks;
    }
}
