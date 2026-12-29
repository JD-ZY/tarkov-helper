namespace TarkovHelper.Core.Models;

// A spot where the game may put one of these items, on a shelf or the floor.
// How likely each one is isn't known.
public class LooseLootSpot : MapPoint
{
    public List<string> ItemIds { get; set; } = new();
}
