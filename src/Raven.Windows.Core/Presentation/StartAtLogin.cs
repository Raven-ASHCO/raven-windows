using System;
using System.Collections.Generic;
using System.Linq;

namespace Raven.Windows.Core.Presentation;

/// <summary>What Settings shows for "Start Raven when I log in".</summary>
public enum StartAtLoginState
{
    Off,
    On,

    /// <summary>Raven asked for it, and the person switched it off in Windows (Startup apps, Task Manager): only Windows can turn it on again.</summary>
    HeldByWindows,
}

/// <summary>Raven's line in Windows' list of programs to start at login, of this Windows user only.</summary>
public interface IStartupEntry
{
    /// <summary>The command Windows runs (<see cref="StartAtLogin.RunKey"/>); null: none.</summary>
    string? Command { get; set; }

    /// <summary>What Windows keeps about the person's own choice for it (<see cref="StartAtLogin.ApprovedKey"/>); null: nothing.</summary>
    byte[]? Approval { get; }
}

/// <summary>
/// Settings &gt; General &gt; Start Raven when I log in: off until the person turns it on. It writes
/// one line for this Windows user, which starts this Raven.exe without its window (it stands in the
/// notification area); Windows shows the line under Startup apps, where it can be switched off too.
/// </summary>
public sealed class StartAtLogin
{
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";

    /// <summary>The line's name in both keys.</summary>
    public const string EntryName = "Raven";

    /// <summary>What Windows starts Raven with at login: the window stays closed.</summary>
    public const string Argument = "--at-login";

    private readonly IStartupEntry _entry;
    private readonly string _command;

    public StartAtLogin(IStartupEntry entry, string exe)
    {
        _entry = entry;
        _command = "\"" + exe + "\" " + Argument;
    }

    /// <summary>This start is Windows' at login, not the person's.</summary>
    public static bool IsLoginStart(IEnumerable<string> arguments) => arguments.Contains(Argument, StringComparer.Ordinal);

    /// <summary>Read from Windows each time. A line that starts another copy of Raven is not this one's.</summary>
    public StartAtLoginState State
    {
        get
        {
            if (!string.Equals(_entry.Command, _command, StringComparison.OrdinalIgnoreCase)) return StartAtLoginState.Off;
            // Windows marks a line the person switched off with an odd first byte.
            return _entry.Approval is { Length: > 0 } approval && approval[0] % 2 == 1 ? StartAtLoginState.HeldByWindows : StartAtLoginState.On;
        }
    }

    public void Set(bool on)
    {
        if (on) _entry.Command = _command;
        else if (State != StartAtLoginState.Off) _entry.Command = null;
    }
}
