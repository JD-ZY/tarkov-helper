namespace TarkovHelper.Core.Maps;

// Which tile images to fetch and stitch together for a tile-based map (The
// Lab, The Labyrinth, Icebreaker - see MapCalibration.TilePath), and how the
// resulting stitched bitmap lines up with MapCoordinateTransform's world ->
// pixel math. Pure tile-index/pixel arithmetic only, no image I/O - the
// actual HTTP fetch and SkiaSharp compositing happens in the App layer
// (MapWindow), same split as MapCoordinateTransform (Core math) vs the SVG
// fetch/paint code (App).
public readonly record struct TileGrid(
    int Zoom,
    int MinTileX,
    int MinTileY,
    int MaxTileX,
    int MaxTileY,
    // Pixel size/position of calibration.Bounds' own rectangle within the
    // stitched image - NOT the same as the stitched image's full size,
    // since Bounds rarely aligns exactly to tile boundaries. Every existing
    // marker-placement call (WorldToSvgPixel) expects "pixel width/height
    // of the image Bounds is stretched across" - for a tile map that's this
    // rectangle, offset from the stitched bitmap's own (0,0) by
    // (PixelOffsetX, PixelOffsetY).
    float PixelOffsetX,
    float PixelOffsetY,
    float PixelWidth,
    float PixelHeight)
{
    public int TileCountX => MaxTileX - MinTileX + 1;
    public int TileCountY => MaxTileY - MinTileY + 1;
}

public static class TileGridCalculator
{
    // Leaflet's CRS.Simple applies scale(zoom) = 2^zoom on top of the
    // transform coefficients (verified by executing the real `leaflet` npm
    // package: MapCoordinateTransform's zoom-independent
    // ProjectToTransformedSpace result times 2^zoom exactly reproduces
    // crs.latLngToPoint's real output at every zoom level checked).
    private static float ZoomScale(int zoom) => MathF.Pow(2f, zoom);

    // Picks a zoom level for stitching: high enough for markers/labels to
    // stay legible, low enough to not require hundreds of tile requests to
    // open one map. The Lab's own MaxZoom (6) spans ~60x44 tiles at 175px
    // each - three zoom levels down (a factor of 8 fewer tiles per axis)
    // lands in the same tile-count ballpark (well under 100) as every
    // SVG-rendered map's typical exported size, while MinZoom is respected
    // as a floor so a map whose whole native range is already coarse isn't
    // pushed below what tarkov.dev even serves.
    public static int SelectZoom(MapCalibration calibration)
    {
        var preferred = calibration.MaxZoom - 3;
        return Math.Clamp(preferred, calibration.MinZoom, calibration.MaxZoom);
    }

    public static TileGrid ComputeGrid(MapCalibration calibration, int zoom)
    {
        if (calibration.Bounds is not { Length: 2 } bounds)
        {
            throw new InvalidOperationException(
                $"Map '{calibration.NormalizedName}' has no bounds data - cannot compute a tile grid.");
        }

        // Same Stage 1 corner-normalization WorldToSvgPixel uses (bounds[i][0]
        // is lng/world-X, bounds[i][1] is lat/world-Z - see that method's
        // comments for why bounds[i] is NOT [lat,lng] directly).
        var lng0 = bounds[0][0];
        var lat0 = bounds[0][1];
        var lng1 = bounds[1][0];
        var lat1 = bounds[1][1];

        var northLat = Math.Max(lat0, lat1);
        var southLat = Math.Min(lat0, lat1);
        var westLng = Math.Min(lng0, lng1);
        var eastLng = Math.Max(lng0, lng1);

        var (nwX, nwY) = MapCoordinateTransform.ProjectToTransformedSpace(westLng, northLat, calibration);
        var (seX, seY) = MapCoordinateTransform.ProjectToTransformedSpace(eastLng, southLat, calibration);

        var scale = ZoomScale(zoom);
        var nwPixelX = nwX * scale;
        var nwPixelY = nwY * scale;
        var sePixelX = seX * scale;
        var sePixelY = seY * scale;

        // Same L.Bounds.extend()-style independent per-axis min/max as
        // WorldToSvgPixel - the projected NorthWest corner is not
        // guaranteed to be the numerically smaller point on either axis.
        var minPixelX = Math.Min(nwPixelX, sePixelX);
        var maxPixelX = Math.Max(nwPixelX, sePixelX);
        var minPixelY = Math.Min(nwPixelY, sePixelY);
        var maxPixelY = Math.Max(nwPixelY, sePixelY);

        var tileSize = calibration.TileSize > 0 ? calibration.TileSize : 256;

        var minTileX = (int)MathF.Floor(minPixelX / tileSize);
        var minTileY = (int)MathF.Floor(minPixelY / tileSize);
        var maxTileX = (int)MathF.Floor(maxPixelX / tileSize);
        var maxTileY = (int)MathF.Floor(maxPixelY / tileSize);

        return new TileGrid(
            Zoom: zoom,
            MinTileX: minTileX,
            MinTileY: minTileY,
            MaxTileX: maxTileX,
            MaxTileY: maxTileY,
            PixelOffsetX: minPixelX - minTileX * tileSize,
            PixelOffsetY: minPixelY - minTileY * tileSize,
            PixelWidth: maxPixelX - minPixelX,
            PixelHeight: maxPixelY - minPixelY);
    }
}
