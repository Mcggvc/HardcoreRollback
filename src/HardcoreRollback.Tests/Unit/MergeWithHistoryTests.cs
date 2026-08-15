using System;
using System.Collections.Generic;
using HardcoreRollback.Core.Models;
using HardcoreRollback.Core.Services;
using Xunit;

namespace HardcoreRollback.Tests.Unit;

public class MergeWithHistoryTests
{
    private static SnapshotInfo Snap(string id) => new() { Id = id };

    [Fact]
    public void Merge_SafeRecord_MarksSafe()
    {
        var snapshots = new List<SnapshotInfo> { Snap("abc") };
        var history = new List<BackupRecord>
        {
            new() { SnapshotId = "abc", Result = BackupOutcome.Safe },
        };

        ResticService.MergeWithHistory(snapshots, history);

        Assert.Equal(SnapshotSafety.Safe, snapshots[0].Safety);
        Assert.True(snapshots[0].FromLocalHistory);
    }

    [Fact]
    public void Merge_IncompleteRecord_StaysIncomplete()
    {
        var snapshots = new List<SnapshotInfo> { Snap("abc") };
        var history = new List<BackupRecord>
        {
            new() { SnapshotId = "abc", Result = BackupOutcome.Incomplete },
        };

        ResticService.MergeWithHistory(snapshots, history);

        Assert.Equal(SnapshotSafety.Incomplete, snapshots[0].Safety);
    }

    [Fact]
    public void Merge_UnknownSnapshot_StaysUnknown()
    {
        var snapshots = new List<SnapshotInfo> { Snap("xyz") };
        ResticService.MergeWithHistory(snapshots, Array.Empty<BackupRecord>());

        Assert.Equal(SnapshotSafety.Unknown, snapshots[0].Safety);
        Assert.False(snapshots[0].FromLocalHistory);
    }
}
