using System.Collections.Generic;

namespace Raven.Windows.Core.Presentation;

/// <summary>What a short cut of the main window does.</summary>
public enum ShortCutAction
{
    AddFriend,
    Search,
    Settings,
}

/// <summary>One short cut, pressed with Ctrl.</summary>
/// <param name="Action">What it does.</param>
/// <param name="Key">The key as Windows numbers it (its virtual key code).</param>
/// <param name="Text">What the tooltip shows and Narrator says.</param>
public sealed record ShortCut(ShortCutAction Action, int Key, string Text);

/// <summary>
/// The main window's short cuts: the ones of the Linux app, and Ctrl+F for the search. They are
/// Raven's only while its main screen shows: Setup and the Locked screen have none.
/// </summary>
public static class ShortCuts
{
    public static IReadOnlyList<ShortCut> All { get; } = new ShortCut[]
    {
        new(ShortCutAction.AddFriend, 'N', "Ctrl+N"),
        new(ShortCutAction.Search, 'F', "Ctrl+F"),
        new(ShortCutAction.Settings, 0xBC, "Ctrl+,"), // the comma key, wherever the keyboard has it
    };
}
