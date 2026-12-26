using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace Raven.Windows.Core.Presentation;

/// <summary>
/// What a click, a key or a queued refresh starts and nobody waits for. An async void handler that
/// throws ends the app, so the app has none: every such handler runs its work here, all of it
/// inside the catch. The work runs at once until its first wait, as in the handler itself (a drop
/// is handled, a deferral taken, before the handler returns).
/// </summary>
public static class SafeHandler
{
    /// <summary>
    /// Runs the work and never throws. What goes wrong is given to <paramref name="failed"/> (the
    /// page's error bar); should that fail too, the app goes on all the same.
    /// </summary>
    /// <param name="what">What was tried, for the debug output (never a name, an address or words).</param>
    /// <param name="work">The handler's work.</param>
    /// <param name="failed">Says to the person what happened; none: there is nothing to say.</param>
    public static async Task RunAsync(string what, Func<Task> work, Action<Exception>? failed = null)
    {
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            Debug.WriteLine("Raven: " + what + ": " + ex.Message);
            if (failed is null) return;
            try
            {
                failed(ex);
            }
            catch (Exception second)
            {
                Debug.WriteLine("Raven: " + what + ", saying so: " + second.Message);
            }
        }
    }
}
