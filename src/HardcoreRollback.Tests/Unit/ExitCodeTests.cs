using HardcoreRollback.Core.Models;
using HardcoreRollback.Core.Services;
using Xunit;

namespace HardcoreRollback.Tests.Unit;

public class ExitCodeTests
{
    [Theory]
    [InlineData(0, false, BackupOutcome.Safe)]
    [InlineData(1, false, BackupOutcome.Failed)]
    [InlineData(2, false, BackupOutcome.Failed)]
    [InlineData(3, false, BackupOutcome.Incomplete)]
    [InlineData(10, false, BackupOutcome.Failed)]
    [InlineData(11, false, BackupOutcome.Failed)]
    [InlineData(12, false, BackupOutcome.Failed)]
    [InlineData(130, false, BackupOutcome.Cancelled)]
    [InlineData(99, false, BackupOutcome.Failed)]   // unknown non-zero = failed
    [InlineData(0, true, BackupOutcome.Cancelled)]  // cancelled wins
    public void ClassifyBackup_MapsExitCodes(int exitCode, bool cancelled, BackupOutcome expected)
    {
        Assert.Equal(expected, ResticExitCodes.ClassifyBackup(exitCode, cancelled));
    }

    [Fact]
    public void ExitCode3_NeverClassifiedAsSafe()
    {
        Assert.NotEqual(BackupOutcome.Safe, ResticExitCodes.ClassifyBackup(3, wasCancelled: false));
        Assert.True(ResticExitCodes.IsIncomplete(3));
    }
}
