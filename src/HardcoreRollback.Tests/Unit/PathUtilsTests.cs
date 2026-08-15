using HardcoreRollback.Core.Services;
using Xunit;

namespace HardcoreRollback.Tests.Unit;

public class PathUtilsTests
{
    [Theory]
    [InlineData(@"C:\World", @"C:\World", false)]                      // equal: not strictly inside (PathsEqual handles equality)
    [InlineData(@"C:\World\sub", @"C:\World", true)]                   // child
    [InlineData(@"C:\World", @"C:\World2", false)]                     // boundary: not a child
    [InlineData(@"C:\World2", @"C:\World", false)]                     // boundary reverse
    [InlineData(@"C:\Worlds", @"C:\World", false)]                     // boundary: shared prefix
    [InlineData(@"D:\World", @"C:\World", false)]                      // different drive
    [InlineData(@"C:\World", @"C:\World\sub", false)]                  // parent is deeper
    public void IsSubPathOf_HandlesBoundaries(string path, string parent, bool expected)
    {
        Assert.Equal(expected, PathUtils.IsSubPathOf(path, parent));
    }

    [Theory]
    [InlineData(@"C:\World\", @"c:\world")]                            // trailing sep + case
    [InlineData(@"C:\我的世界", @"C:\我的世界")]                        // Chinese
    [InlineData(@"C:\World [1]", @"c:\world [1]")]                     // brackets + case
    public void PathsEqual_IgnoresCaseAndTrailingSeparator(string a, string b)
    {
        Assert.True(PathUtils.PathsEqual(a, b));
    }

    [Fact]
    public void ValidateRepositoryLocation_RejectsRepositoryInsideWorld()
    {
        var world = @"C:\Users\A\.minecraft\saves\Hardcore";
        var repo = @"C:\Users\A\.minecraft\saves\Hardcore\backups\repo";
        Assert.NotNull(PathUtils.ValidateRepositoryLocation(world, repo));
    }

    [Fact]
    public void ValidateRepositoryLocation_RejectsWorldInsideRepository()
    {
        var world = @"D:\Backups\repo\Hardcore";
        var repo = @"D:\Backups\repo";
        Assert.NotNull(PathUtils.ValidateRepositoryLocation(world, repo));
    }

    [Fact]
    public void ValidateRepositoryLocation_AllowsSeparateLocations()
    {
        var world = @"C:\Users\A\.minecraft\saves\Hardcore";
        var repo = @"D:\MinecraftBackups\guid\repository";
        Assert.Null(PathUtils.ValidateRepositoryLocation(world, repo));
    }
}
