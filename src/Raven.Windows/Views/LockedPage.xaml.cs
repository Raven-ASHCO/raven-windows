using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Raven.Windows.Core.Engine;
using Raven.Windows.Core.Presentation;
using Raven.Windows.Core.ViewModels;
using Raven.Windows.Helpers;
using Raven.Windows.Services;
using VirtualKey = Windows.System.VirtualKey;

namespace Raven.Windows.Views;

/// <summary>
/// Raven is locked. Two kinds of lock (LockedViewModel, in the shared library):
/// <list type="bullet">
/// <item>`raven lock` stopped Raven (profile.state "locked"): Unlock is privacy.unlock.</item>
/// <item>Lock v2 (profile.state "locked" with lock_v2, or lock.state "locked"): the background
/// program keeps running without its keys; Unlock is lock.unlock with the Raven passphrase when
/// the profile has one. The passphrase goes only to the engine (and on to the background program)
/// and is cleared from the field after every try. A wrong one, a missing one or too many tries
/// show the engine's words; a lock that stays says so.</item>
/// </list>
/// The window shows this page at once when it sees a lock; the page then asks which lock it is.
/// </summary>
public sealed partial class LockedPage : UserControl
{
    private readonly RavenSession _session;
    private readonly Action _onUnlocked;
    private readonly LockedViewModel _vm;
    private bool _unlocked;

    /// <param name="lockV2">The Lock v2 state when the window knew Lock v2 locked Raven; null for a
    /// `raven lock`, or when it did not know (the page asks).</param>
    public LockedPage(RavenSession session, Action onUnlocked, LockState? lockV2 = null)
    {
        _session = session;
        _onUnlocked = onUnlocked;
        _vm = new LockedViewModel(session.Engine, lockV2);
        InitializeComponent();
        Render();

        Loaded += (_, _) =>
        {
            Motion.FadeIn(LockedRoot, CalmMs.LockedFade);
            FocusFirst();
            _ = LearnAsync();
        };
    }

    /// <summary>Which lock it is (after the screen is up): Lock v2 turns the page to its Unlock.</summary>
    private async Task LearnAsync()
    {
        bool wasV2 = _vm.IsLockV2;
        await _vm.LearnAsync();
        if (_unlocked) return; // an Unlock was quicker
        if (_vm.LockV2 is LockState state) _session.SetLock(state); // no Lock now while locked
        Render();
        if (!wasV2 && _vm.IsLockV2) FocusFirst();
    }

    private void Render()
    {
        bool v2 = _vm.IsLockV2;
        bool asks = _vm.AsksPassphrase;
        BodyText.Visibility = v2 ? Visibility.Visible : Visibility.Collapsed;
        PassphraseBox.Visibility = asks ? Visibility.Visible : Visibility.Collapsed;
        PassphraseNote.Visibility = asks ? Visibility.Visible : Visibility.Collapsed;
        NoPassphraseText.Visibility = v2 && !asks ? Visibility.Visible : Visibility.Collapsed;
    }

    private void FocusFirst()
    {
        if (PassphraseBox.Visibility == Visibility.Visible) PassphraseBox.Focus(FocusState.Programmatic);
        else UnlockButton.Focus(FocusState.Programmatic);
    }

    private void OnPassphraseKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        _ = UnlockAsync();
    }

    private void OnUnlock(object sender, RoutedEventArgs e) => _ = UnlockAsync();

    private async Task UnlockAsync()
    {
        if (!UnlockButton.IsEnabled) return;
        UnlockButton.IsEnabled = false;
        try
        {
            bool v2 = _vm.IsLockV2;
            string passphrase = PassphraseBox.Password;
            PassphraseBox.Password = string.Empty; // never kept on screen after a try
            bool unlocked = await _vm.UnlockAsync(passphrase);
            if (_vm.LockV2 is LockState state) _session.SetLock(state);
            if (unlocked)
            {
                _unlocked = true;
                ErrorBar.IsOpen = false;
                Motion.FadeOut(LockedRoot, CalmMs.UnlockFade, _onUnlocked);
                return;
            }
            Render();
            if (_vm.Error is ErrorInfo error)
                Ui.ShowError(ErrorBar, new RavenException(error.Code, error.Message, error.Detail));
            if (v2) Motion.Shake(CardShake); // a wrong (or missing) passphrase
            FocusFirst();
        }
        catch (Exception ex)
        {
            Ui.ShowError(ErrorBar, ex);
        }
        finally
        {
            UnlockButton.IsEnabled = true;
        }
    }
}
