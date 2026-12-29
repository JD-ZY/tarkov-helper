using SkiaSharp;
using TarkovHelper.Core;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;
using TarkovHelper.Core.Position;

namespace TarkovHelper.App;

public enum MarkerKind
{
    // In the order they're drawn, so the last ones end up on top.
    Scav,
    OtherLoot,
    BestLoot,
    Gun,
    Switch,
    Lock,
    OpenLock,
    Padlock,
    BtrStop,
    Spawn,
    SniperScav,
    Item,
    Note,
    Transit,
    Extract,
    QuestSpot,
    Quest,
}

// One thing on the map. Place is in the map image's own units.
public sealed class MapMarker
{
    public required MarkerKind Kind { get; init; }
    public required MapPoint World { get; init; }
    public required SKPoint Place { get; init; }
    public required string Name { get; init; }
    public required SKColor Color { get; init; }

    // More about it, shown when the mouse is over it.
    public string? Details { get; init; }

    // Null for the ground floor.
    public MapLayer? Floor { get; init; }
    public bool IsHighlighted { get; init; }

    // Drawn just below its place, because something else is on the very same spot.
    public bool IsBelow { get; init; }

    // The item this is about, e.g. the key to a door.
    public string? ItemId { get; init; }
    public MapExtract? Extract { get; init; }
    public MapNote? Note { get; init; }
}

// An area drawn on the map: mines, mortar strikes, where a quest step is.
public sealed record AreaShape(SKPath Outline, SKColor Color, bool IsDashed = false, byte Fill = 55);

public sealed record BossArea(SKPoint Center, float Radius, List<string> Names);

public sealed record PlaceName(SKPoint Place, string Text, float Rotation, float Size);

// The part of the map on show: Center is in the map image's own units, Scale
// is screen pixels per unit.
public readonly record struct MapViewport(float Width, float Height, float Scale, SKPoint Center)
{
    public SKPoint ToScreen(SKPoint map) => new((map.X - Center.X) * Scale + Width / 2, (map.Y - Center.Y) * Scale + Height / 2);
    public SKPoint ToMap(SKPoint screen) => new((screen.X - Width / 2) / Scale + Center.X, (screen.Y - Height / 2) / Scale + Center.Y);
    public SKRect Area => new(Center.X - Width / 2 / Scale, Center.Y - Height / 2 / Scale, Center.X + Width / 2 / Scale, Center.Y + Height / 2 / Scale);
}

// Everything there is to draw for one map, and how to draw it. Shared by the
// map page and the small map on top of the game.
public sealed class MapScene
{
    public static readonly SKColor Background = new(0x0C, 0x0D, 0x0E);
    public static readonly SKColor PmcColor = new(0x5F, 0xD0, 0x8A);
    public static readonly SKColor ScavColor = new(0xF0, 0x95, 0x4A);
    public static readonly SKColor SharedColor = new(0x5C, 0xD2, 0xD8);
    public static readonly SKColor QuestColor = new(0xFF, 0xD3, 0x4D);
    public static readonly SKColor MineColor = new(0xFF, 0x4A, 0x42);
    public static readonly SKColor SniperColor = new(0xFF, 0xA8, 0x36);
    public static readonly SKColor BossColor = new(0xD0, 0x8C, 0xFF);
    public static readonly SKColor MortarColor = new(0xE4, 0xC7, 0xA8);
    public static readonly SKColor SpawnColor = new(0x5B, 0xA9, 0xFF);
    public static readonly SKColor PlainColor = new(0xC9, 0xC6, 0xBA);
    public static readonly SKColor GoodLootColor = new(0xFF, 0x6B, 0x5E);
    public static readonly SKColor ItemColor = new(0xB8, 0xF0, 0x3C);
    public static readonly SKColor PlayerColor = new(0xFF, 0x3B, 0x30);
    public static readonly SKColor PinColor = new(0xFF, 0x7A, 0xC8);

    private static readonly SKTypeface TextFace = SKTypeface.FromFamilyName("Bahnschrift") ?? SKTypeface.Default;
    private static readonly SKTypeface IconFace =
        SKFontManager.Default.MatchFamily("Segoe Fluent Icons") ?? SKFontManager.Default.MatchFamily("Segoe MDL2 Assets") ?? SKTypeface.Default;

    public MapCalibration? Calibration { get; private set; }
    public MapPicture? Picture { get; private set; }
    public MapLayer? Floor { get; private set; }

    // How many of the map image's units make a metre.
    public float UnitsPerMetre { get; private set; } = 1;

    public List<MapMarker> Markers { get; set; } = new();
    public List<AreaShape> Areas { get; set; } = new();
    public List<BossArea> Bosses { get; set; } = new();
    public List<PlaceName> PlaceNames { get; set; } = new();
    public List<SKPoint> Trail { get; set; } = new();
    public PlayerPosition? Player { get; set; }
    public MapPoint? Pin { get; set; }
    public bool HasRings { get; set; }

    public void SetPicture(MapCalibration? calibration, MapPicture? picture, MapLayer? floor)
    {
        Calibration = calibration;
        Picture = picture;
        Floor = floor;
        if (calibration is not null && picture is not null)
        {
            var origin = ToMap(0, 0);
            UnitsPerMetre = (SKPoint.Distance(origin, ToMap(100, 0)) + SKPoint.Distance(origin, ToMap(0, 100))) / 200;
        }
    }

    // World position to the map image's own units.
    public SKPoint ToMap(float x, float z)
    {
        var (mapX, mapY) = MapCoordinateTransform.WorldToSvgPixel(x, z, Calibration!, Picture!.Width, Picture.Height);
        return new SKPoint(mapX, mapY);
    }

    // The other way round. The conversion is the same everywhere on the map,
    // so three points are enough to undo it.
    public MapPoint ToWorld(SKPoint map)
    {
        var origin = ToMap(0, 0);
        var alongX = ToMap(100, 0) - origin;
        var alongZ = ToMap(0, 100) - origin;
        var from = map - origin;
        var size = alongX.X * alongZ.Y - alongX.Y * alongZ.X;
        return new MapPoint
        {
            X = (from.X * alongZ.Y - from.Y * alongZ.X) / size * 100,
            Z = (alongX.X * from.Y - alongX.Y * from.X) / size * 100,
        };
    }

    // detail is a sharper picture of part of the map, if there is one.
    // isSmall is for the map on top of the game, which has less room.
    public void Draw(SKCanvas canvas, MapViewport view, (SKImage Image, SKRect Area)? detail = null, bool isSmall = false)
    {
        if (Picture is not { } picture || Calibration is null)
        {
            return;
        }

        var smooth = new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear);
        canvas.DrawImage(picture.Whole, ToScreen(SKRect.Create(picture.Width, picture.Height), view), smooth, null);
        if (detail is { } sharp)
        {
            canvas.DrawImage(sharp.Image, ToScreen(sharp.Area, view), smooth, null);
        }

        DrawAreas(canvas, view, picture);
        DrawTrail(canvas, view);
        DrawRings(canvas, view);
        DrawBossAreas(canvas, view, picture);

        // Loot comes in hundreds, so it's worth skipping what isn't on screen.
        var onScreen = SKRect.Inflate(view.Area, 30 / view.Scale, 30 / view.Scale);
        var visible = Markers.Where(m => onScreen.Contains(m.Place)).OrderBy(m => m.IsHighlighted).ThenBy(m => m.Kind).ToList();
        foreach (var marker in visible)
        {
            DrawMarker(canvas, ToScreen(marker, view), marker, IsOnOtherFloor(marker), isSmall);
        }

        DrawPin(canvas, view);
        DrawPlayer(canvas, view);
        DrawLabels(canvas, view, visible, isSmall);
        if (isSmall)
        {
            DrawDirections(canvas, view);
        }
    }

    // The marker under the mouse, if any.
    public MapMarker? FindMarker(MapViewport view, SKPoint mouse)
    {
        if (Picture is null)
        {
            return null;
        }

        const float reach = 11;
        return Markers
            .Select(m => (Marker: m, Distance: SKPoint.Distance(ToScreen(m, view), mouse)))
            .Where(x => x.Distance <= reach)
            .OrderByDescending(x => x.Marker.Kind >= MarkerKind.Gun)
            .ThenBy(x => x.Distance)
            .Select(x => x.Marker)
            .FirstOrDefault();
    }

    // Notes don't know which floor they're about.
    public bool IsOnOtherFloor(MapMarker marker) => marker.Floor != Floor && marker.Kind != MarkerKind.Note;

    private static SKRect ToScreen(SKRect area, MapViewport view)
    {
        var topLeft = view.ToScreen(new SKPoint(area.Left, area.Top));
        var bottomRight = view.ToScreen(new SKPoint(area.Right, area.Bottom));
        return new SKRect(topLeft.X, topLeft.Y, bottomRight.X, bottomRight.Y);
    }

    private static SKPoint ToScreen(MapMarker marker, MapViewport view)
    {
        var place = view.ToScreen(marker.Place);
        return marker.IsBelow ? new SKPoint(place.X, place.Y + 19) : place;
    }

    private void DrawAreas(SKCanvas canvas, MapViewport view, MapPicture picture)
    {
        if (Areas.Count == 0)
        {
            return;
        }

        canvas.Save();

        // Most of these line the edge of the map and stick out past the image.
        canvas.ClipRect(ToScreen(SKRect.Create(picture.Width, picture.Height), view));
        canvas.Translate(view.Width / 2 - view.Center.X * view.Scale, view.Height / 2 - view.Center.Y * view.Scale);
        canvas.Scale(view.Scale);
        using var dashes = SKPathEffect.CreateDash(new[] { 7 / view.Scale, 5 / view.Scale }, 0);
        foreach (var (outline, color, isDashed, fillAlpha) in Areas)
        {
            using var fill = new SKPaint { Color = color.WithAlpha(fillAlpha), IsAntialias = true };
            using var edge = new SKPaint
            {
                Color = color.WithAlpha(170), IsAntialias = true, IsStroke = true, StrokeWidth = 1.2f / view.Scale, PathEffect = isDashed ? dashes : null,
            };
            if (!IsTooBigToFill(outline.Bounds.Width, picture))
            {
                canvas.DrawPath(outline, fill);
            }
            canvas.DrawPath(outline, edge);
        }
        canvas.Restore();
    }

    private void DrawTrail(SKCanvas canvas, MapViewport view)
    {
        if (Trail.Count < 2)
        {
            return;
        }

        using var line = new SKPaint
        {
            Color = PlayerColor.WithAlpha(170),
            IsAntialias = true,
            IsStroke = true,
            StrokeWidth = 2,
            PathEffect = SKPathEffect.CreateDash(new[] { 6f, 5f }, 0),
        };
        using var dot = new SKPaint { Color = PlayerColor, IsAntialias = true };
        for (var i = 1; i < Trail.Count; i++)
        {
            canvas.DrawLine(view.ToScreen(Trail[i - 1]), view.ToScreen(Trail[i]), line);
            canvas.DrawCircle(view.ToScreen(Trail[i - 1]), 2.5f, dot);
        }
    }

    // How far 50, 100 and 200 metres from the player reach.
    private void DrawRings(SKCanvas canvas, MapViewport view)
    {
        if (!HasRings || Player is not { } player)
        {
            return;
        }

        var center = view.ToScreen(ToMap(player.X, player.Z));
        using var line = new SKPaint { Color = SKColors.White.WithAlpha(120), IsAntialias = true, IsStroke = true, StrokeWidth = 1.2f };
        using var font = new SKFont(TextFace, 11);
        foreach (var metres in new[] { 50, 100, 200 })
        {
            var radius = metres * UnitsPerMetre * view.Scale;
            canvas.DrawCircle(center, radius, line);
            if (radius > 25)
            {
                DrawText(canvas, $"{metres} m", center.X, center.Y - radius - 4, SKTextAlign.Center, font, SKColors.White.WithAlpha(210));
            }
        }
    }

    // Arrows at the edge to the nearest things that are outside the picture.
    private void DrawDirections(SKCanvas canvas, MapViewport view)
    {
        if (Player is not { } player)
        {
            return;
        }

        const float inset = 13;
        const int perKind = 2;
        var from = ToMap(player.X, player.Z);
        var screen = SKRect.Create(view.Width, view.Height);
        var nearest = Markers.OrderBy(m => SKPoint.Distance(m.Place, from)).ToList();
        var targets = Pin is { } pin ? new List<(SKPoint Place, SKColor Color)> { (ToMap(pin.X, pin.Z), PinColor) } : new();
        targets.AddRange(new[] { MarkerKind.Quest, MarkerKind.Extract }
            .SelectMany(kind => nearest.Where(m => m.Kind == kind).DistinctBy(m => m.Name).Take(perKind))
            .Select(m => (m.Place, m.Color)));

        using var font = new SKFont(TextFace, 11);
        var middle = view.ToScreen(from);
        var drawn = new List<SKPoint>();
        foreach (var (place, color) in targets)
        {
            var to = view.ToScreen(place);
            if (screen.Contains(to))
            {
                continue;
            }

            // Where the line from the player to it leaves the picture.
            var (x, y) = (to.X - middle.X, to.Y - middle.Y);
            var part = Math.Min(
                x == 0 ? 1 : ((x > 0 ? view.Width - inset : inset) - middle.X) / x,
                y == 0 ? 1 : ((y > 0 ? view.Height - inset : inset) - middle.Y) / y);
            var edge = new SKPoint(middle.X + x * part, middle.Y + y * part);
            if (drawn.Exists(d => SKPoint.Distance(d, edge) < 26))
            {
                continue;
            }

            drawn.Add(edge);
            using var arrow = new SKPathBuilder();
            arrow.MoveTo(9, 0);
            arrow.LineTo(-6, -7);
            arrow.LineTo(-3, 0);
            arrow.LineTo(-6, 7);
            arrow.Close();
            using var arrowPath = arrow.Detach();
            using var fill = new SKPaint { Color = color, IsAntialias = true };
            using var outline = new SKPaint { Color = SKColors.Black.WithAlpha(210), IsAntialias = true, IsStroke = true, StrokeWidth = 3, StrokeJoin = SKStrokeJoin.Round };
            canvas.Save();
            canvas.Translate(edge);
            canvas.RotateRadians(MathF.Atan2(y, x));
            canvas.DrawPath(arrowPath, outline);
            canvas.DrawPath(arrowPath, fill);
            canvas.Restore();

            // Beside it, on the side with room.
            var isRight = edge.X > view.Width / 2;
            DrawText(canvas, $"{SKPoint.Distance(place, from) / UnitsPerMetre:0} m", edge.X + (isRight ? -13 : 13), edge.Y + 4,
                isRight ? SKTextAlign.Right : SKTextAlign.Left, font, color);
        }
    }

    // Would tint most of the map, and say very little.
    private static bool IsTooBigToFill(float width, MapPicture picture) => width > Math.Min(picture.Width, picture.Height) * 0.4f;

    private void DrawBossAreas(SKCanvas canvas, MapViewport view, MapPicture picture)
    {
        using var fill = new SKPaint { Color = BossColor.WithAlpha(38), IsAntialias = true };
        using var edge = new SKPaint { Color = BossColor.WithAlpha(210), IsAntialias = true, IsStroke = true, StrokeWidth = 1.5f };
        foreach (var area in Bosses)
        {
            var center = view.ToScreen(area.Center);
            var radius = Math.Max(10, area.Radius * view.Scale + 5);
            if (!IsTooBigToFill(area.Radius * 2, picture))
            {
                canvas.DrawCircle(center, radius, fill);
            }
            canvas.DrawCircle(center, radius, edge);
        }
    }

    // Symbols from Windows' own icon fonts. They have to exist in Windows
    // 10's as well as 11's.
    private static string IconOf(MarkerKind kind) => kind switch
    {
        MarkerKind.Extract => "\uE805",
        MarkerKind.Transit => "\uE8AB",
        MarkerKind.Quest => "\uE7C1",
        MarkerKind.Lock or MarkerKind.Padlock => "\uE72E",
        MarkerKind.OpenLock => "\uE785",
        MarkerKind.Switch => "\uE7E8",
        MarkerKind.Gun => "\uE7C9",
        MarkerKind.BtrStop => "\uE806",
        MarkerKind.Spawn => "\uE77B",
        MarkerKind.SniperScav => "\uF272",
        MarkerKind.Note => "\uE70B",
        _ => string.Empty,
    };

    private static void DrawMarker(SKCanvas canvas, SKPoint place, MapMarker marker, bool isOnOtherFloor, bool isSmall)
    {
        // These matter whichever floor is showing.
        var alpha = isOnOtherFloor && marker.Kind is not (MarkerKind.Extract or MarkerKind.SniperScav) ? (byte)110 : (byte)255;
        using var fill = new SKPaint { Color = marker.Color.WithAlpha(alpha), IsAntialias = true };
        using var edge = new SKPaint { Color = SKColors.Black.WithAlpha(alpha), IsAntialias = true, IsStroke = true, StrokeWidth = 1.2f };

        var icon = IconOf(marker.Kind);
        if (icon.Length == 0)
        {
            var size = marker.Kind switch { MarkerKind.Item => 5f, MarkerKind.QuestSpot or MarkerKind.BestLoot => 4f, _ => 2.8f };
            canvas.DrawCircle(place, size, fill);
            canvas.DrawCircle(place, size, edge);
            return;
        }

        var radius = marker.Kind is MarkerKind.Extract or MarkerKind.Transit or MarkerKind.Quest ? 10f : 8f;
        if (isSmall)
        {
            radius -= 2;
        }

        if (marker.IsHighlighted)
        {
            using var ring = new SKPaint { Color = SKColors.White, IsAntialias = true, IsStroke = true, StrokeWidth = 3 };
            canvas.DrawCircle(place, radius + 5, ring);
        }

        canvas.DrawCircle(place, radius, fill);
        canvas.DrawCircle(place, radius, edge);
        using var font = new SKFont(IconFace, radius * 1.25f);
        using var ink = new SKPaint { Color = Background.WithAlpha(alpha), IsAntialias = true };
        font.MeasureText(icon, out var bounds);
        canvas.DrawText(icon, place.X - bounds.MidX, place.Y - bounds.MidY, SKTextAlign.Left, font, ink);
    }

    private void DrawPin(SKCanvas canvas, MapViewport view)
    {
        if (Pin is not { } pin)
        {
            return;
        }

        var place = view.ToScreen(ToMap(pin.X, pin.Z));
        using var fill = new SKPaint { Color = PinColor, IsAntialias = true };
        using var edge = new SKPaint { Color = SKColors.Black, IsAntialias = true, IsStroke = true, StrokeWidth = 1.2f };
        if (Player is { } player)
        {
            using var line = new SKPaint
            {
                Color = PinColor.WithAlpha(150),
                IsAntialias = true,
                IsStroke = true,
                StrokeWidth = 1.5f,
                PathEffect = SKPathEffect.CreateDash(new[] { 3f, 4f }, 0),
            };
            canvas.DrawLine(view.ToScreen(ToMap(player.X, player.Z)), place, line);
        }

        var builder = new SKPathBuilder();
        builder.MoveTo(place);
        builder.LineTo(place.X - 7, place.Y - 14);
        builder.ArcTo(new SKRect(place.X - 8, place.Y - 26, place.X + 8, place.Y - 10), 160, 220, false);
        builder.Close();
        using var shape = builder.Detach();
        canvas.DrawPath(shape, fill);
        canvas.DrawPath(shape, edge);
        canvas.DrawCircle(place.X, place.Y - 18, 3, edge);
    }

    private void DrawPlayer(SKCanvas canvas, MapViewport view)
    {
        if (Player is not { } player)
        {
            return;
        }

        // The direction the player faces is relative to the world, and the
        // map may be drawn turned. Checked against tarkov.dev's own marker,
        // which also needs the extra half turn for these two.
        var turn = Calibration!.CoordinateRotationDegrees;
        if (turn is 90f or 270f)
        {
            turn += 180f;
        }

        canvas.Save();
        canvas.Translate(view.ToScreen(ToMap(player.X, player.Z)));
        canvas.RotateDegrees(player.YawDegrees + turn);

        using var view60 = new SKPaint
        {
            IsAntialias = true,
            Shader = SKShader.CreateRadialGradient(
                SKPoint.Empty, 70, new[] { PlayerColor.WithAlpha(130), PlayerColor.WithAlpha(0) }, SKShaderTileMode.Clamp),
        };
        var cone = new SKPathBuilder();
        cone.MoveTo(0, 0);
        cone.ArcTo(new SKRect(-70, -70, 70, 70), -120, 60, false);
        cone.Close();
        using var conePath = cone.Detach();
        canvas.DrawPath(conePath, view60);

        var arrow = new SKPathBuilder();
        arrow.MoveTo(0, -13);
        arrow.LineTo(9, 10);
        arrow.LineTo(0, 5);
        arrow.LineTo(-9, 10);
        arrow.Close();
        using var arrowPath = arrow.Detach();
        using var fill = new SKPaint { Color = PlayerColor, IsAntialias = true };
        using var edge = new SKPaint { Color = SKColors.White, IsAntialias = true, IsStroke = true, StrokeWidth = 2, StrokeJoin = SKStrokeJoin.Round };
        canvas.DrawPath(arrowPath, edge);
        canvas.DrawPath(arrowPath, fill);
        canvas.Restore();
    }

    // Most important first: a label that would cover an earlier one is left out.
    private void DrawLabels(SKCanvas canvas, MapViewport view, List<MapMarker> visible, bool isSmall)
    {
        var taken = visible
            .Where(m => m.Kind >= MarkerKind.Note)
            .Select(m => ToScreen(m, view))
            .Select(p => SKRect.Create(p.X - 8, p.Y - 8, 16, 16))
            .ToList();
        if (Player is { } player)
        {
            var place = view.ToScreen(ToMap(player.X, player.Z));
            taken.Add(SKRect.Create(place.X - 14, place.Y - 14, 28, 28));
        }

        // These are everywhere, so only name them once there's room.
        var isClose = view.Scale * UnitsPerMetre > 3; // pixels per metre
        var size = isSmall ? 11 : 12.5f;
        using var font = new SKFont(TextFace, size);
        foreach (var marker in visible.OrderByDescending(m => m.IsHighlighted).ThenByDescending(m => m.Kind))
        {
            if (marker.Kind is MarkerKind.Scav or MarkerKind.OtherLoot or MarkerKind.BestLoot or MarkerKind.Spawn or MarkerKind.Item or MarkerKind.Padlock || (marker.Kind < MarkerKind.Note && (!isClose || isSmall)))
            {
                continue;
            }

            var place = ToScreen(marker, view);
            var width = font.MeasureText(marker.Name);
            var right = SKRect.Create(place.X + 13, place.Y - size / 2 - 2, width, size + 4);
            var left = SKRect.Create(place.X - 13 - width, right.Top, width, right.Height);
            var isRightFree = right.Right < view.Width - 4 && !taken.Exists(t => t.IntersectsWith(right));
            var isLeftFree = left.Left > 4 && !taken.Exists(t => t.IntersectsWith(left));
            if (!isRightFree && !isLeftFree && !marker.IsHighlighted)
            {
                continue;
            }

            var spot = isRightFree || !isLeftFree ? right : left;
            taken.Add(spot);
            var alpha = IsOnOtherFloor(marker) && marker.Kind != MarkerKind.Extract ? (byte)150 : (byte)255;
            DrawText(canvas, marker.Name, spot.Left, place.Y + size * 0.36f, SKTextAlign.Left, font, marker.Color.WithAlpha(alpha));
        }

        foreach (var area in Bosses)
        {
            var center = view.ToScreen(area.Center);
            var bottom = center.Y - Math.Max(10, area.Radius * view.Scale + 5) - 5;
            var width = area.Names.Max(n => font.MeasureText(n));
            var spot = SKRect.Create(center.X - width / 2, bottom - (size + 1) * area.Names.Count, width, (size + 1) * area.Names.Count + 3);
            if (isSmall || taken.Exists(t => t.IntersectsWith(spot)))
            {
                continue;
            }

            taken.Add(spot);
            for (var i = 0; i < area.Names.Count; i++)
            {
                DrawText(canvas, area.Names[i], center.X, bottom - (size + 1) * i, SKTextAlign.Center, font, BossColor);
            }
        }

        foreach (var name in PlaceNames)
        {
            using var placeFont = new SKFont(TextFace, Math.Clamp(name.Size / 100 * size * 1.05f, 10, 20));
            var place = view.ToScreen(name.Place);
            var width = placeFont.MeasureText(name.Text);
            var isUpright = name.Rotation % 180 is > 45 or < -45;
            var spot = isUpright
                ? SKRect.Create(place.X - placeFont.Size / 2, place.Y - width / 2, placeFont.Size, width)
                : SKRect.Create(place.X - width / 2, place.Y - placeFont.Size / 2, width, placeFont.Size);
            if (taken.Exists(t => t.IntersectsWith(spot)))
            {
                continue;
            }

            taken.Add(spot);
            canvas.Save();
            canvas.Translate(place);
            canvas.RotateDegrees(name.Rotation);
            DrawText(canvas, name.Text, 0, placeFont.Size * 0.36f, SKTextAlign.Center, placeFont, new SKColor(0xF2, 0xEF, 0xE4));
            canvas.Restore();
        }
    }

    // With a dark outline, so it can be read on any background.
    public static void DrawText(SKCanvas canvas, string text, float x, float y, SKTextAlign align, SKFont font, SKColor color)
    {
        using var outline = new SKPaint
        {
            Color = SKColors.Black.WithAlpha((byte)(color.Alpha * 0.85f)),
            IsAntialias = true,
            IsStroke = true,
            StrokeWidth = 3,
            StrokeJoin = SKStrokeJoin.Round,
        };
        using var fill = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawText(text, x, y, align, font, outline);
        canvas.DrawText(text, x, y, align, font, fill);
    }

    public static SKFont CreateFont(float size) => new(TextFace, size);
}
