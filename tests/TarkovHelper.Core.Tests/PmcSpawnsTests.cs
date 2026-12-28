using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

public class PmcSpawnsTests
{
    [Fact]
    public void PmcSpawns_AreGroupedPerSquad()
    {
        var spots = new[] { (0, 0), (5, 5), (3, 1), (300, 0), (305, 5) }.Select(p => new MapPoint { X = p.Item1, Z = p.Item2 });

        var groups = PmcSpawns.Group(spots);

        Assert.Equal(2, groups.Count);
        Assert.Same(groups[1], PmcSpawns.FindOwn(groups, new MapPoint { X = 290, Z = 20 }));
        Assert.Null(PmcSpawns.FindOwn(groups, new MapPoint { X = 150, Z = 0 }));
    }
}
