using System.Xml.Linq;

namespace TarkovHelper.Core.Maps;

// The map images hold every floor on top of each other, each in its own
// top-level group. This takes one floor out, so they can be shown separately.
public static class SvgFloors
{
    // floor is null for the ground, which is everything that isn't one of the
    // map's other floors: some images have a separate group for the inside of
    // buildings at ground level. Returns null if the image doesn't have that floor.
    public static string? Extract(string svg, MapCalibration calibration, string? floor)
    {
        var document = XDocument.Parse(svg);
        var otherFloors = calibration.Layers.Select(l => l.SvgLayer).OfType<string>().ToHashSet();
        var groups = document.Root!.Elements().Where(e => e.Name.LocalName == "g").ToList();

        if (floor is not null && !groups.Exists(g => Id(g) == floor))
        {
            return null;
        }

        foreach (var group in groups)
        {
            var isWanted = floor is null ? !otherFloors.Contains(Id(group) ?? string.Empty) : Id(group) == floor;
            if (!isWanted)
            {
                group.Remove();
            }
        }

        return document.ToString(SaveOptions.DisableFormatting);
    }

    private static string? Id(XElement element) => (string?)element.Attribute("id");
}
