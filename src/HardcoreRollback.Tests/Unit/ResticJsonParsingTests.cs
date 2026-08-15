using System.Text.Json;
using HardcoreRollback.Core.Models;
using HardcoreRollback.Core.Services;
using Xunit;

namespace HardcoreRollback.Tests.Unit;

public class ResticJsonParsingTests
{
    private static JsonElement Json(string s) => JsonSerializer.Deserialize<JsonElement>(s);

    [Fact]
    public void TryGetSnapshotId_ReturnsSummarySnapshotId()
    {
        var result = new ResticResult
        {
            ExitCode = 0,
            ParsedJsonMessages = new[]
            {
                Json("{\"message_type\":\"status\",\"percent_done\":0.5}"),
                Json("{\"message_type\":\"summary\",\"snapshot_id\":\"aabbccdd\"}"),
            },
        };

        Assert.Equal("aabbccdd", ResticJson.TryGetSnapshotId(result));
    }

    [Fact]
    public void TryGetSnapshotId_ReturnsNullWhenNoSummary()
    {
        var result = new ResticResult
        {
            ExitCode = 0,
            ParsedJsonMessages = new[] { Json("{\"message_type\":\"status\"}") },
        };

        Assert.Null(ResticJson.TryGetSnapshotId(result));
    }

    [Fact]
    public void ParseSnapshots_ParsesArray()
    {
        var json = """
            [{"time":"2026-08-15T13:00:00Z","paths":["World"],"id":"abc123","tags":["trigger:auto"]},
             {"time":"2026-08-15T13:05:00Z","paths":["World"],"id":"def456","tags":["trigger:manual"]}]
            """;
        var result = new ResticResult { ExitCode = 0, ParsedJsonMessages = new[] { Json(json) } };

        var snapshots = ResticJson.ParseSnapshots(result);

        Assert.Equal(2, snapshots.Count);
        Assert.Equal("abc123", snapshots[0].Id);
        Assert.Equal("trigger:auto", snapshots[0].Trigger);
        Assert.Equal("def456", snapshots[1].Id);
    }

    [Fact]
    public void ParseSnapshots_IgnoresNonArrayMessages()
    {
        var result = new ResticResult
        {
            ExitCode = 0,
            ParsedJsonMessages = new[] { Json("{\"message_type\":\"summary\"}") },
        };

        Assert.Empty(ResticJson.ParseSnapshots(result));
    }
}
