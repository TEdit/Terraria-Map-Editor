using System;
using TEdit.Scripting.Execution;

namespace TEdit.Editor.Session;

/// <summary>Holds a lease and its ownership scope for the duration of a command.</summary>
public sealed class EditorOperation : IDisposable
{
    private readonly IDisposable _scope;
    public WorldOperationCoordinator.Lease Lease { get; }

    private EditorOperation(WorldOperationCoordinator.Lease lease)
    {
        Lease = lease;
        _scope = lease.Enter();
    }

    public static EditorOperation? TryStart(WorldOperationCoordinator operations, string name,
        bool allowReentry = false, bool publishState = true, bool allowNoWorld = false)
    {
        // Session edits invalidate revisions at commit. A failed load must keep its revision.
        operations.TryAcquire(true, null, out var lease, name, allowNoWorld, allowReentry,
            invalidateOnRelease: false, publishState: publishState);
        return lease == null ? null : new EditorOperation(lease);
    }

    public void Dispose()
    {
        _scope.Dispose();
        Lease.Dispose();
    }
}
