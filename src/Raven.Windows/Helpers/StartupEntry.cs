using Microsoft.Win32;
using Raven.Windows.Core.Presentation;

namespace Raven.Windows.Helpers;

/// <summary>Raven's line in this Windows user's registry (<see cref="StartAtLogin"/>).</summary>
internal sealed class StartupEntry : IStartupEntry
{
    public string? Command
    {
        get
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(StartAtLogin.RunKey);
            return key?.GetValue(StartAtLogin.EntryName) as string;
        }
        set
        {
            using RegistryKey key = Registry.CurrentUser.CreateSubKey(StartAtLogin.RunKey);
            if (value is null) key.DeleteValue(StartAtLogin.EntryName, throwOnMissingValue: false);
            else key.SetValue(StartAtLogin.EntryName, value, RegistryValueKind.String);
        }
    }

    public byte[]? Approval
    {
        get
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(StartAtLogin.ApprovedKey);
            return key?.GetValue(StartAtLogin.EntryName) as byte[];
        }
    }
}
