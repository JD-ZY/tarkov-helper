using System.IO;
using System.Text;
using SkiaSharp;
using Svg.Skia;
using TarkovHelper.Core.Maps;

namespace TarkovHelper.App;

// The image of one floor of a map, over a dimmed ground floor. Drawing the
// original takes too long to do on every frame, so the map is shown from
// pictures of it made in the background: one of all of it, and a sharper one
// of the part being looked at (see MapView).
public sealed class MapPicture : IDisposable
{
    // Longest side of the picture of the whole map.
    private const float WholeSize = 2048;

    private readonly Sheet _ground;
    private readonly Sheet? _floor;
    private readonly object _drawing = new();
    private bool _isDisposed;

    private MapPicture(Sheet ground, Sheet? floor)
    {
        _ground = ground;
        _floor = floor;
        WholeScale = Math.Min(WholeSize / Math.Max(ground.Width, ground.Height), 8);
        Whole = Render(SKRect.Create(ground.Width, ground.Height), WholeScale)!;
    }

    // In the map's own units, which markers are placed in too.
    public float Width => _ground.Width;
    public float Height => _ground.Height;

    public SKImage Whole { get; }
    public float WholeScale { get; }

    // False if there's no drawing of the floor asked for, so this is the ground.
    public bool HasFloor => _floor is not null;

    public static async Task<MapPicture?> LoadAsync(MapImageRepository images, MapCalibration calibration, MapLayer? floor, CancellationToken ct)
    {
        if (calibration.SvgPath is not null)
        {
            var svg = await images.LoadSvgAsync(calibration, ct);
            return await Task.Run(() => FromSvg(svg, calibration, floor), ct);
        }

        if (calibration.TilePath is null)
        {
            return null;
        }

        var ground = await LoadTilesAsync(images, calibration, null, ct);
        var above = floor?.TilePath is null ? null : await LoadTilesAsync(images, calibration, floor, ct);
        return ground is null ? null : await Task.Run(() => new MapPicture(ground, above), ct);
    }

    private static MapPicture? FromSvg(string svg, MapCalibration calibration, MapLayer? floor)
    {
        if (SvgFloors.Extract(svg, calibration, null) is not { } groundSvg || SvgSheet.Load(groundSvg) is not { } ground)
        {
            return null;
        }

        var floorSvg = floor?.SvgLayer is { } layer ? SvgFloors.Extract(svg, calibration, layer) : null;
        return new MapPicture(ground, floorSvg is null ? null : SvgSheet.Load(floorSvg));
    }

    private static async Task<Sheet?> LoadTilesAsync(MapImageRepository images, MapCalibration calibration, MapLayer? floor, CancellationToken ct)
    {
        var zoom = TileGridCalculator.SelectZoom(calibration);
        var grid = TileGridCalculator.ComputeGrid(calibration, zoom);
        var tiles = await images.LoadTilesAsync(calibration.NormalizedName, floor?.TilePath ?? calibration.TilePath!, floor?.Name, zoom, grid, ct);
        return tiles.Count == 0 ? null : await Task.Run(() => new TileSheet(tiles, grid, calibration.TileSize), ct);
    }

    // Safe to call from any thread. Null once disposed.
    public SKImage? Render(SKRect area, float scale)
    {
        lock (_drawing)
        {
            if (_isDisposed)
            {
                return null;
            }

            var info = new SKImageInfo(Math.Max(1, (int)(area.Width * scale)), Math.Max(1, (int)(area.Height * scale)));
            using var surface = SKSurface.Create(info);
            var canvas = surface.Canvas;
            canvas.Clear(MapScene.Background);
            canvas.Scale(scale);
            canvas.Translate(-area.Left, -area.Top);
            _ground.Draw(canvas);
            if (_floor is not null)
            {
                canvas.DrawColor(MapScene.Background.WithAlpha(170));
                _floor.Draw(canvas);
            }
            return surface.Snapshot();
        }
    }

    // Waits for any drawing to finish, so not on the UI thread.
    public void Dispose()
    {
        lock (_drawing)
        {
            _isDisposed = true;
            _ground.Dispose();
            _floor?.Dispose();
        }
    }

    private abstract class Sheet : IDisposable
    {
        public abstract float Width { get; }
        public abstract float Height { get; }
        public abstract void Draw(SKCanvas canvas);
        public abstract void Dispose();
    }

    private sealed class SvgSheet : Sheet
    {
        // Owns the picture's memory, so it has to live as long.
        private readonly SKSvg _svg;
        private readonly SKPicture _picture;

        private SvgSheet(SKSvg svg, SKPicture picture)
        {
            _svg = svg;
            _picture = picture;
        }

        public override float Width => _picture.CullRect.Width;
        public override float Height => _picture.CullRect.Height;

        public static SvgSheet? Load(string text)
        {
            var svg = new SKSvg();
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes(text));
            if (svg.Load(stream) is { CullRect: { Width: > 0, Height: > 0 } } picture)
            {
                return new SvgSheet(svg, picture);
            }

            svg.Dispose();
            return null;
        }

        public override void Draw(SKCanvas canvas) => canvas.DrawPicture(_picture);
        public override void Dispose() => _svg.Dispose();
    }

    private sealed class TileSheet : Sheet
    {
        private readonly List<(SKImage Image, SKRect Place)> _tiles = new();
        private readonly TileGrid _grid;

        public TileSheet(Dictionary<(int X, int Y), byte[]> tiles, TileGrid grid, int tileSize)
        {
            _grid = grid;
            foreach (var (position, bytes) in tiles)
            {
                if (SKImage.FromEncodedData(bytes) is { } image)
                {
                    _tiles.Add((image, SKRect.Create(
                        (position.X - grid.MinTileX) * tileSize - grid.PixelOffsetX,
                        (position.Y - grid.MinTileY) * tileSize - grid.PixelOffsetY,
                        tileSize,
                        tileSize)));
                }
            }
        }

        public override float Width => _grid.PixelWidth;
        public override float Height => _grid.PixelHeight;

        public override void Draw(SKCanvas canvas)
        {
            foreach (var (image, place) in _tiles)
            {
                canvas.DrawImage(image, place, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), null);
            }
        }

        public override void Dispose() => _tiles.ForEach(t => t.Image.Dispose());
    }
}
