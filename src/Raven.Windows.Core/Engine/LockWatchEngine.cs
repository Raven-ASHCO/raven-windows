using System;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Raven.Windows.Core.Engine;

/// <summary>
/// Every engine call, watched for a lock: a call answered PROFILE_LOCKED (Raven was locked from the
/// terminal app, the tray or another program while the window worked) tells the window at once,
/// whichever page, dialog, photo or picture made the call, and the caller still gets the error. The
/// window then shows the Locked screen and drops every photo and picture (the W1 review's L2; the
/// Linux review's M2). The callback may come on any thread: a photo is made off the UI thread.
/// </summary>
public sealed class LockWatchEngine : IRavenEngine
{
    private readonly IRavenEngine _inner;
    private readonly Action _locked;

    public LockWatchEngine(IRavenEngine inner, Action locked)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _locked = locked ?? throw new ArgumentNullException(nameof(locked));
    }

    /// <inheritdoc />
    public async Task<JsonObject> CallAsync(string op, JsonObject? args = null, CancellationToken cancellationToken = default)
    {
        try
        {
            return await _inner.CallAsync(op, args, cancellationToken);
        }
        catch (RavenException e) when (e.Code == RavenErrorCodes.ProfileLocked)
        {
            _locked();
            throw;
        }
    }
}
