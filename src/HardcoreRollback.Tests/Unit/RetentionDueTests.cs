using System;
using HardcoreRollback.Core.Services;
using Xunit;

namespace HardcoreRollback.Tests.Unit;

public class RetentionDueTests
{
    [Fact]
    public void IsDue_NullLastRun_IsDue()
    {
        Assert.True(RetentionService.IsDue(DateTimeOffset.UtcNow, null, TimeSpan.FromHours(6)));
    }

    [Fact]
    public void IsDue_WithinInterval_NotDue()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.False(RetentionService.IsDue(now, now.AddHours(-5), TimeSpan.FromHours(6)));
    }

    [Fact]
    public void IsDue_AtOrPastInterval_IsDue()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.True(RetentionService.IsDue(now, now.AddHours(-6), TimeSpan.FromHours(6)));
        Assert.True(RetentionService.IsDue(now, now.AddDays(-1), TimeSpan.FromHours(6)));
    }
}
