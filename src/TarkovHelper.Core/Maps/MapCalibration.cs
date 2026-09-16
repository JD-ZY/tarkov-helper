namespace TarkovHelper.Core.Maps;

public class MapHeightExtent
{
    public float MinHeight { get; set; }
    public float MaxHeight { get; set; }
}

public class MapLayer
{
    public string Name { get; set; } = string.Empty;
    public string? SvgLayer { get; set; }
    public List<MapHeightExtent> Extents { get; set; } = new();

    // Set only for tile-based maps (see MapCalibration.TilePath) whose
    // floors/decks are separate tile sets rather than SVG layer groups -
    // e.g. Icebreaker's 16 named deck sections. Null for every SVG-based
    // map's layers, which switch via SvgLayer instead.
    public string? TilePath { get; set; }
}

// A named point of interest (e.g. "Dorms", "Old Gas") hand-placed by
// tarkov-dev's map authors for display purposes - not from live game data,
// and its world-space position is only approximate (a label's general
// area), unlike MapExtract positions which come from real extract zones.
public class MapPoi
{
    public string Text { get; set; } = string.Empty;
    public float X { get; set; }
    public float Z { get; set; }
}

// Calibration data for one map's "interactive" projection, sourced from
// tarkov-dev's maps.json (the tarkov.dev GraphQL API exposes no image or
// transform data at all - the Map.svg field is commented out in their
// schema). Fields and transform semantics verified against
// the-hideout/tarkov-dev src/pages/map/index.jsx.
public class MapCalibration
{
    public string NormalizedName { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;

    // [scaleX, marginX, scaleY, marginY] - see MapCoordinateTransform.
    public float[]? Transform { get; set; }

    public float CoordinateRotationDegrees { get; set; }
    public string? SvgPath { get; set; }

    // The Lab, The Labyrinth, and Icebreaker have no single SVG image in
    // tarkov-dev's data at all - only a Leaflet slippy-tile pyramid
    // ("{z}/{x}/{y}.png" placeholders). SvgPath is null for these; TilePath
    // is set instead. A map could in principle have both (tarkov-dev's own
    // site lets users toggle "Satellite"/tile vs "Abstract"/SVG for some
    // maps), but every current map has exactly one or the other.
    public string? TilePath { get; set; }

    // Native pixel size of one tile image at any zoom (tarkov-dev always
    // uses square tiles). Defaults to Leaflet's own tileLayer default (256)
    // when maps.json omits it, same fallback tarkov-dev's own frontend uses
    // (`mapData.tileSize || 256`) - The Labyrinth's entry has no tileSize
    // field at all, verified against live data.
    public int TileSize { get; set; } = 256;

    // The tile pyramid's zoom range - TileMapRenderer picks a zoom within
    // [MinZoom, MaxZoom] rather than always fetching MaxZoom's full native
    // resolution, since that can mean hundreds of tile requests for one
    // map open (The Lab's MaxZoom=6 spans roughly 60x44 tiles).
    public int MinZoom { get; set; }
    public int MaxZoom { get; set; }

    public MapHeightExtent? HeightRange { get; set; }
    public List<MapLayer> Layers { get; set; } = new();

    // World-space [[z0,x0],[z1,x1]] corners the SVG image is stretched to
    // fill (maps.json's "bounds", or "svgBounds" if present) - needed to
    // fit the transformed marker-coordinate space onto the SVG's own raw
    // pixel/viewBox space, which is a separate, generally anisotropic scale
    // from the marker transform itself. See MapCoordinateTransform remarks.
    public float[][]? Bounds { get; set; }

    public List<MapPoi> Pois { get; set; } = new();
}
