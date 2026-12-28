using TarkovHelper.Core.Maps;

namespace TarkovHelper.Core.Tests;

public class MapDataRepositoryTests
{
    // Trimmed real excerpt of the-hideout/tarkov-dev's src/data/maps.json
    // (streets-of-tarkov + customs groups), not synthetic - proves parsing
    // against genuine map calibration data.
    private static string LoadFixture() =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "maps-sample.json"));

    [Fact]
    public void ParsesInteractiveCalibrationForEachMapGroup()
    {
        var calibrations = MapDataRepository.ParseInteractiveCalibrations(LoadFixture());

        Assert.True(calibrations.ContainsKey("customs"));
        Assert.True(calibrations.ContainsKey("streets-of-tarkov"));
    }

    [Fact]
    public void SkipsNonInteractiveProjectionVariants()
    {
        // streets-of-tarkov has 5 "maps" entries (interactive, 2D, two 3D
        // variants) but only one calibration should be produced per group.
        var calibrations = MapDataRepository.ParseInteractiveCalibrations(LoadFixture());

        Assert.Single(calibrations.Where(kv => kv.Key == "streets-of-tarkov"));
    }

    [Fact]
    public void CustomsCalibration_HasCorrectTransformAndRotation()
    {
        var calibrations = MapDataRepository.ParseInteractiveCalibrations(LoadFixture());
        var customs = calibrations["customs"];

        Assert.Equal(new[] { 0.239f, 168.65f, 0.239f, 136.35f }, customs.Transform);
        Assert.Equal(180f, customs.CoordinateRotationDegrees);
        Assert.Equal("https://assets.tarkov.dev/maps/svg/Customs.svg", customs.SvgPath);
    }

    [Fact]
    public void CustomsCalibration_ParsesLayerExtents()
    {
        var calibrations = MapDataRepository.ParseInteractiveCalibrations(LoadFixture());
        var customs = calibrations["customs"];

        var secondFloor = Assert.Single(customs.Layers);
        Assert.Equal("2nd Floor", secondFloor.Name);
        var extent = Assert.Single(secondFloor.Extents);
        Assert.Equal(2.7f, extent.MinHeight);
        Assert.Equal(6.5f, extent.MaxHeight);
    }

    [Fact]
    public void CustomsCalibration_ParsesHeightRange()
    {
        var calibrations = MapDataRepository.ParseInteractiveCalibrations(LoadFixture());
        var customs = calibrations["customs"];

        Assert.NotNull(customs.HeightRange);
        Assert.Equal(-1000f, customs.HeightRange!.MinHeight);
        Assert.Equal(1000f, customs.HeightRange.MaxHeight);
    }

    [Fact]
    public void StreetsOfTarkov_ParsesMultipleLayersInOrder()
    {
        var calibrations = MapDataRepository.ParseInteractiveCalibrations(LoadFixture());
        var streets = calibrations["streets-of-tarkov"];

        Assert.Equal(5, streets.Layers.Count);
        Assert.Equal("2nd Floor", streets.Layers[0].Name);
        Assert.Equal("Underground", streets.Layers[4].Name);
    }

    [Fact]
    public void UnknownMap_LookupReturnsFalseRatherThanThrowing()
    {
        var calibrations = MapDataRepository.ParseInteractiveCalibrations(LoadFixture());

        Assert.False(calibrations.ContainsKey("some-map-that-does-not-exist"));
    }

    [Fact]
    public void CustomsCalibration_ParsesPoiLabels()
    {
        var calibrations = MapDataRepository.ParseInteractiveCalibrations(LoadFixture());
        var customs = calibrations["customs"];

        Assert.NotEmpty(customs.Pois);
        var bigRed = Assert.Single(customs.Pois, p => p.Text == "Big Red");
        Assert.Equal(-215f, bigRed.X);
        Assert.Equal(-119f, bigRed.Z);
    }

    // Real values from live maps.json (2026-12-28), trimmed.
    private const string InterchangeJson = """
        [{ "normalizedName": "interchange", "maps": [{
          "key": "interchange", "projection": "interactive",
          "transform": [0.23344884187488602, 149.40725879992706, 0.23344884187488602, 129.91593048969543],
          "coordinateRotation": 180,
          "bounds": [[640, -478.8], [-456.6, 462.4]],
          "svgBounds": [[598, -442], [-433, 426]],
          "svgPath": "https://assets.tarkov.dev/maps/svg/Interchange.svg" }] }]
        """;

    // Real bug: svgBounds was ignored, so markers were stretched across
    // "bounds" while the image itself covers "svgBounds" - up to ~50m out
    // here. The image's own corners must map exactly onto its pixel corners.
    [Fact]
    public void SvgMapWithSvgBounds_PlacesMarkersAgainstSvgBounds()
    {
        var calibration = MapDataRepository.ParseInteractiveCalibrations(InterchangeJson)["interchange"];

        var (left, top) = MapCoordinateTransform.WorldToSvgPixel(598f, -442f, calibration, 1000f, 800f);
        var (right, bottom) = MapCoordinateTransform.WorldToSvgPixel(-433f, 426f, calibration, 1000f, 800f);

        Assert.Equal(0f, left, precision: 1);
        Assert.Equal(0f, top, precision: 1);
        Assert.Equal(1000f, right, precision: 1);
        Assert.Equal(800f, bottom, precision: 1);
    }

    [Fact]
    public void TileMap_IgnoresSvgBounds()
    {
        var calibration = new MapCalibration
        {
            TilePath = "https://example.invalid/{z}/{x}/{y}.png",
            Bounds = [[10f, 0f], [0f, 10f]],
            SvgBounds = [[5f, 0f], [0f, 5f]],
        };

        Assert.Same(calibration.Bounds, calibration.ImageBounds);
    }
}
