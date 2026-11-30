using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;

namespace Raven.Windows.Core.Text;

/// <summary>
/// Texts only this app shows for now (Text/strings.windows.json, keys <c>windows.*</c>, embedded as
/// "Raven.Strings.windows.json"): the photo and picture words, taken word for word from the Mac app
/// (mac.photo.*, mac.picture.*) and the Linux app (linux.photo.*, linux.picture.*) until the shared
/// table (desktop/design/strings.en.json) has them. Every other text comes from <see cref="Loc"/>.
/// A key that is not in the file shows as <c>[key]</c>, as with Loc; WindowsTextTests checks every
/// key the code uses.
/// </summary>
public static class WindowsText
{
    public const string ResourceName = "Raven.Strings.windows.json";

    private static readonly Lazy<Loc.StringTable> Table = new(Load);

    public static IReadOnlyCollection<string> Keys => Table.Value.Strings.Keys;

    public static bool Has(string key) => Table.Value.Strings.ContainsKey(key);

    /// <summary>The text for <paramref name="key"/>, or <c>[key]</c> when the key is missing.</summary>
    public static string Get(string key)
    {
        if (Table.Value.Strings.TryGetValue(key, out string? text)) return text;
        Debug.WriteLine($"Raven: missing string key '{key}' (add it to src/Raven.Windows.Core/Text/strings.windows.json)");
        return "[" + key + "]";
    }

    /// <summary>The text for <paramref name="key"/> with its <c>{name}</c> placeholders replaced (as Loc.Format).</summary>
    public static string Format(string key, params (string Name, object? Value)[] values) => Loc.Fill(Get(key), values);

    private static Loc.StringTable Load()
    {
        using Stream? stream = typeof(WindowsText).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null)
            throw new InvalidOperationException($"Embedded resource '{ResourceName}' is missing (see Raven.Windows.Core.csproj).");
        return Loc.StringTable.Parse(stream);
    }
}
