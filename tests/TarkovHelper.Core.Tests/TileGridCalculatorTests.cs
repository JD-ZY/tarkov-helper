using TarkovHelper.Core.Maps;

namespace TarkovHelper.Core.Tests;

public class TileGridCalculatorTests
{
    // Real calibration constants for The Lab, verified against
    // the-hideout/tarkov-dev src/data/maps.json.
    private static MapCalibration LabCalibration => new()
    {
        NormalizedName = "the-lab",
        Transform = [0.575f, 281.2f, 0.575f, 193.7f],
        CoordinateRotationDegrees = 270f,
        Bounds = [[-80f, -477f], [-287f, -193f]],
        TileSize = 175,
        MinZoom = 2,
        MaxZoom = 6,
    };

    [Fact]
    public void SelectZoom_PicksTheSharpestThatIsNotTooManyTiles()
    {
        // 15x11 tiles; one level sharper is four times as many.
        Assert.Equal(4, TileGridCalculator.SelectZoom(LabCalibration));
    }

    [Fact]
    public void SelectZoom_ClampsToMinZoomWhenRangeIsNarrow()
    {
        var narrow = LabCalibration;
        narrow.MinZoom = 5;
        narrow.MaxZoom = 6;

        Assert.Equal(5, TileGridCalculator.SelectZoom(narrow));
    }

    [Fact]
    public void SelectZoom_ClampsToMaxZoomWhenRangeIsSingle()
    {
        var single = LabCalibration;
        single.MinZoom = 4;
        single.MaxZoom = 4;

        Assert.Equal(4, TileGridCalculator.SelectZoom(single));
    }

    // Ground truth computed by actually EXECUTING the real `leaflet` npm
    // package (Node.js + jsdom) with The Lab's real calibration data and
    // tarkov-dev's own getCRS()/getBounds() logic, reading
    // crs.latLngToPoint(bounds.getNorthWest(), zoom) and the SouthEast
    // equivalent directly - not hand-derived. At zoom 6: NW px=(10894.40,
    // 1835.20), SE px=(443.20, 9452.80).
    [Fact]
    public void ComputeGrid_AtZoom6_MatchesLeafletExecutedPixelBounds()
    {
        var grid = TileGridCalculator.ComputeGrid(LabCalibration, zoom: 6);

        // min/max per axis, independent (same L.Bounds.extend semantics as
        // MapCoordinateTransform.WorldToSvgPixel already relies on).
        Assert.Equal(443.20f, grid.PixelOffsetX + grid.MinTileX * 175, precision: 1);
        Assert.Equal(1835.20f, grid.PixelOffsetY + grid.MinTileY * 175, precision: 1);
        Assert.Equal(10894.40f - 443.20f, grid.PixelWidth, precision: 1);
        Assert.Equal(9452.80f - 1835.20f, grid.PixelHeight, precision: 1);
    }

    [Fact]
    public void ComputeGrid_AtZoom6_TileIndicesMatchLeafletExecutedFloorDivision()
    {
        // Node verification: NW tile index (62, 10), SE tile index (2, 54)
        // - i.e. the covering range is x=[2,62], y=[10,54].
        var grid = TileGridCalculator.ComputeGrid(LabCalibration, zoom: 6);

        Assert.Equal(2, grid.MinTileX);
        Assert.Equal(62, grid.MaxTileX);
        Assert.Equal(10, grid.MinTileY);
        Assert.Equal(54, grid.MaxTileY);
    }

    [Fact]
    public void ComputeGrid_TileCounts_MatchIndexRange()
    {
        var grid = TileGridCalculator.ComputeGrid(LabCalibration, zoom: 6);

        Assert.Equal(61, grid.TileCountX);
        Assert.Equal(45, grid.TileCountY);
    }

    [Fact]
    public void ComputeGrid_MissingBounds_Throws()
    {
        var noBounds = LabCalibration;
        noBounds.Bounds = null;

        Assert.Throws<InvalidOperationException>(() => TileGridCalculator.ComputeGrid(noBounds, zoom: 6));
    }

    [Fact]
    public void ComputeGrid_DefaultsTileSizeTo256_WhenCalibrationHasZero()
    {
        // The Labyrinth's real maps.json entry has no tileSize field at
        // all - MapDataRepository already defaults MapCalibration.TileSize
        // to 256 when parsing, but a hand-built calibration (e.g. from an
        // older cached file predating that field) could still carry 0.
        var zeroTileSize = LabCalibration;
        zeroTileSize.TileSize = 0;
        var withDefault = LabCalibration;
        withDefault.TileSize = 256;

        var grid = TileGridCalculator.ComputeGrid(zeroTileSize, zoom: 6);
        var gridWithDefault = TileGridCalculator.ComputeGrid(withDefault, zoom: 6);

        Assert.Equal(gridWithDefault.MinTileX, grid.MinTileX);
        Assert.Equal(gridWithDefault.MinTileY, grid.MinTileY);
    }
}
