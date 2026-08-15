namespace HardcoreRollback.Core.State;

public enum OperationState
{
    Idle,
    WaitingForNextBackup,
    BackingUp,
    Forgetting,
    Pruning,
    Restoring,
    CheckingRepository,
    Error,
}

/// <summary>
/// Serializes every restic operation for one world. All operations that touch the repository
/// or the world directory must acquire <see cref="Gate"/> first. Restore is fully mutually
/// exclusive with every other operation by the same mechanism.
/// </summary>
public sealed class WorldOperationState
{
    private readonly object _stateLock = new();
    private OperationState _state = OperationState.Idle;

    /// <summary>SemaphoreSlim(1,1): at most one restic write operation per world at a time.</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);

    public OperationState State
    {
        get { lock (_stateLock) return _state; }
    }

    public void SetState(OperationState state)
    {
        lock (_stateLock) _state = state;
    }

    public string? LastError { get; private set; }

    public void SetError(string? error)
    {
        lock (_stateLock) LastError = error;
    }

    /// <summary>Acquire the gate and set the state; returns an IDisposable that releases both in reverse order.</summary>
    public async Task<IDisposable> AcquireAsync(OperationState state, CancellationToken ct = default)
    {
        await Gate.WaitAsync(ct).ConfigureAwait(false);
        SetState(state);
        return new Releaser(this, state);
    }

    private sealed class Releaser : IDisposable
    {
        private WorldOperationState? _owner;
        private readonly OperationState _returnState;

        public Releaser(WorldOperationState owner, OperationState returnState)
        {
            _owner = owner;
            _returnState = returnState;
        }

        public void Dispose()
        {
            var owner = Interlocked.Exchange(ref _owner, null);
            if (owner is null) return;
            owner.SetState(_returnState);
            owner.Gate.Release();
        }
    }
}
