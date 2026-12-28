namespace TarkovHelper.Core;

// Roughly how long is left in the raid, from when the game logged its start
// and tarkov.dev's raid length for the map.
public record RaidClock(DateTime StartedAt, bool IsScav)
{
    public TimeSpan TimeLeft(int raidMinutes, DateTime now)
    {
        var left = StartedAt + TimeSpan.FromMinutes(raidMinutes) - now;
        return left > TimeSpan.Zero ? left : TimeSpan.Zero;
    }

    // Scavs join a raid that's already under way, and the logs don't say how
    // far in, so for them this is only an upper limit.
    public string Describe(int raidMinutes, DateTime now)
    {
        var minutes = (int)Math.Ceiling(TimeLeft(raidMinutes, now).TotalMinutes);
        return minutes == 0 ? "Raid time should be up"
            : IsScav ? $"At most {minutes} min left (Scavs join late)"
            : $"About {minutes} min left";
    }
}
