using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Position;

// Where something is as seen by the player: how far, and which way to turn.
// Climb is how many metres it's above them (below if negative), or 0 when it's
// about level or too far away for that to matter yet.
public readonly record struct RelativePosition(int Metres, string Direction, string Arrow, int Climb = 0)
{
    // A screenshot gives where the player's head is, not their feet. Measured
    // on 90 screenshots taken at PMC spawns.
    private const float HeadHeight = 1.45f;

    // Floors are about 3 metres apart, and a place's own height is anything
    // from the floor to a shelf.
    private const float FloorUp = 2.4f;
    private const float FloorDown = -1.7f;
    private const float NearbyMetres = 60;

    private static readonly (string Direction, string Arrow)[] Sectors =
    {
        ("ahead", "↑"), ("ahead, right", "↗"), ("right", "→"), ("behind, right", "↘"),
        ("behind", "↓"), ("behind, left", "↙"), ("left", "←"), ("ahead, left", "↖"),
    };

    public string Text => $"{Arrow} {Metres} m, {Direction}" + Climb switch { > 0 => $", {Climb} m up", < 0 => $", {-Climb} m down", _ => string.Empty };

    // Only for places whose height is known. Pins and notes don't have one,
    // and an extract's is the middle of an area that can be 50 metres high.
    public static RelativePosition Of(MapPoint place, PlayerPosition player)
    {
        var position = Of(place.X, place.Z, player);
        var climb = place.Y - (player.Y - HeadHeight);
        return position.Metres <= NearbyMetres && climb is > FloorUp or < FloorDown
            ? position with { Climb = (int)MathF.Round(climb) }
            : position;
    }

    // Straight-line distance over the ground; height is ignored.
    public static RelativePosition Of(float x, float z, PlayerPosition player)
    {
        var dx = x - player.X;
        var dz = z - player.Z;

        // Yaw 0 looks along +Z and turns clockwise towards +X.
        var bearing = MathF.Atan2(dx, dz) * 180f / MathF.PI;
        var turn = ((bearing - player.YawDegrees) % 360f + 360f) % 360f;
        var (direction, arrow) = Sectors[(int)MathF.Round(turn / 45f) % Sectors.Length];

        return new RelativePosition((int)MathF.Round(MathF.Sqrt(dx * dx + dz * dz)), direction, arrow);
    }
}
