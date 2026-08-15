using System.Collections.Concurrent;

namespace HardcoreRollback.Core.State;

/// <summary>
/// Holds the single shared <see cref="WorldOperationState"/> per world. Both the backup scheduler
/// and the restore service resolve the SAME state object through this registry, which is what makes
/// restore fully mutually exclusive with backup/forget/prune/check for a given world.
/// </summary>
public sealed class WorldOperationStateRegistry
{
    private readonly ConcurrentDictionary<Guid, WorldOperationState> _states = new();

    public WorldOperationState Get(Guid worldId) =>
        _states.GetOrAdd(worldId, _ => new WorldOperationState());
}
