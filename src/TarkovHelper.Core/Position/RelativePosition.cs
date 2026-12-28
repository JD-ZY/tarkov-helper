namespace TarkovHelper.Core.Position;

// Where something is as seen by the player: how far, and which way to turn.
public readonly record struct RelativePosition(int Metres, string Direction, string Arrow)
{
    private static readonly (string Direction, string Arrow)[] Sectors =
    {
        ("ahead", "↑"), ("ahead, right", "↗"), ("right", "→"), ("behind, right", "↘"),
        ("behind", "↓"), ("behind, left", "↙"), ("left", "←"), ("ahead, left", "↖"),
    };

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
