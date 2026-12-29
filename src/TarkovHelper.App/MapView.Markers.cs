using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using SkiaSharp;
using TarkovHelper.Core;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;
using TarkovHelper.Core.Position;

namespace TarkovHelper.App;

// What's drawn on the map: which kinds of thing are switched on, what the
// mouse is over, and the player's pin.
public partial class MapView
{
    // So that a single spot still gets a circle that can be seen.
    private const float MinBossAreaMetres = 20;

    private MapNote? _pinnedNote;

    // Not saved: a raid turns it on and off by itself.
    private readonly CheckBox _spawnsCheckBox = new();
    private readonly CheckBox _locksCheckBox = new();

    // Only PvP Season has these.
    private readonly CheckBox _mortarsCheckBox = new();
    private readonly CheckBox _padlocksCheckBox = new();

    private void SetUpLayers()
    {
        var d = _display;
        AddLayer("Extracts", MapScene.PmcColor, null, d.ShowExtracts, v => d.ShowExtracts = v);
        AddLayer("Transits to other maps", MapScene.SharedColor, null, d.ShowTransits, v => d.ShowTransits = v);
        AddLayer("My quests", MapScene.QuestColor, null, d.ShowQuests, v => d.ShowQuests = v);
        AddLayer("My notes", MapScene.PinColor, "Right-click the map and give the pin a name to keep it", d.ShowNotes, v => d.ShowNotes = v);
        AddLayer("Boss areas", MapScene.BossColor, null, d.ShowBosses, v => d.ShowBosses = v);
        AddLayer("Sniper Scavs", MapScene.ScavColor, "Scavs that stay up high and shoot from far away", d.ShowSniperScavs, v => d.ShowSniperScavs = v);
        AddLayer("Other Scavs", MapScene.ScavColor, "Every spot Scavs can appear in, for when you have to find some", d.ShowScavs, v => d.ShowScavs = v);
        AddLayer("Mines and border snipers", MapScene.MineColor, "Red for mines and traps, orange for where snipers guard the edge of the map", d.ShowDangers, v => d.ShowDangers = v);
        AddLayer("Mortar strikes", MapScene.MortarColor, "The areas shells can land in this season", d.ShowMortars, v => d.ShowMortars = v, _mortarsCheckBox);
        AddLayer("PMC spawns", MapScene.SpawnColor, "Where PMCs can start. Comes on by itself for the first 5 minutes of a raid.", false, _ => UpdateSpawns(), _spawnsCheckBox);
        AddLayer("Locked doors", MapScene.PlainColor, "Point at one to see which key it needs. Green ones are for keys you have, which you tick on the Keys page.", d.ShowLocks, v => d.ShowLocks = v, _locksCheckBox);
        AddLayer("Padlocks", MapScene.PlainColor, "Opened with a multitool, if you have the Lockpicker perk", d.ShowPadlocks, v => d.ShowPadlocks = v, _padlocksCheckBox);
        AddLayer("Switches", MapScene.PlainColor, "Power, alarms and extract levers", d.ShowSwitches, v => d.ShowSwitches = v);
        AddLayer("Mounted guns and BTR stops", MapScene.PlainColor, null, d.ShowGuns, v => d.ShowGuns = v);
        AddLayer("Items I need", MapScene.ItemColor, "Where things for your quests and next hideout upgrades can lie around", d.ShowWantedItems, v => d.ShowWantedItems = v);
        AddLayer("Best loot", MapScene.GoodLootColor, "Safes, weapon boxes, bags, PCs and registers", d.ShowBestLoot, v => d.ShowBestLoot = v);
        AddLayer("Other loot", MapScene.PlainColor, null, d.ShowOtherLoot, v => d.ShowOtherLoot = v);
        AddLayer("Place names", MapScene.PlainColor, null, d.ShowPlaceNames, v => d.ShowPlaceNames = v);
        AddLayer("Where I've been", MapScene.PlayerColor, "Joins up the places you took a screenshot this raid", d.ShowTrail, v => d.ShowTrail = v);
        AddLayer("Distance rings around me", SKColors.White, "50, 100 and 200 metres from where you took your last screenshot", d.ShowRings, v => d.ShowRings = v);
        AddLayer("Keep the map on me", MapScene.PlayerColor, "Moves the map when you take a screenshot while zoomed in", d.FollowPlayer, v => d.FollowPlayer = v);
    }

    // For when the player asks what a key opens.
    public void ShowLocks()
    {
        _display.ShowLocks = true;
        _locksCheckBox.IsChecked = true;
        _saveSettings();
        UpdateMarkers();
    }

    private void AddLayer(string name, SKColor color, string? tip, bool isOn, Action<bool> set, CheckBox? box = null)
    {
        box ??= new CheckBox();
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 9,
            Height = 9,
            Fill = ExtractRow.ToBrush(color),
            Margin = new Thickness(0, 1, 7, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        row.Children.Add(new TextBlock { Text = name });
        box.Content = row;
        box.ToolTip = tip;
        box.IsChecked = isOn;
        box.Margin = new Thickness(0, 5, 0, 5);
        box.Click += (_, _) =>
        {
            set(box.IsChecked == true);
            _saveSettings();
            UpdateMarkers();
        };
        LayerPanel.Children.Add(box);
    }

    private void UpdateTrail()
    {
        var position = PositionOnShownMap;
        Scene.Player = position;
        Scene.HasRings = _display.ShowRings;
        Scene.Trail = _display.ShowTrail && position is not null && Scene.Picture is not null
            ? _trail.Select(p => Scene.ToMap(p.X, p.Z)).ToList()
            : new();
        LocateButton.Visibility = position is null ? Visibility.Collapsed : Visibility.Visible;
        UpdatePinText();
    }

    // Everything on the map goes through here, so it only has to be worked
    // out when something changes and not every time it's drawn.
    private void UpdateMarkers()
    {
        if (Scene.Picture is null || CurrentCalibration is null)
        {
            Redraw();
            return;
        }

        UpdateTrail();
        var details = ShownDetails ?? new MapDetails();
        var markers = new List<MapMarker>();

        if (_display.ShowExtracts)
        {
            markers.AddRange(_currentExtracts.Select(row => new MapMarker
            {
                Kind = MarkerKind.Extract,
                World = new MapPoint { X = row.Extract.X, Y = row.Extract.Y, Z = row.Extract.Z },
                Place = Scene.ToMap(row.Extract.X, row.Extract.Z),
                Floor = FloorAt(row.Extract.X, row.Extract.Y, row.Extract.Z),
                Name = row.IsUncertain ? $"{row.Name} (?)" : row.Name,
                Details = string.Join("\n", new[] { row.Faction switch { "pmc" => "PMC extract", "scav" => "Scav extract", _ => "Extract for PMCs and Scavs" }, row.Note }
                    .Where(t => t.Length > 0)),
                Color = row.Faction switch { "pmc" => MapScene.PmcColor, "scav" => MapScene.ScavColor, _ => MapScene.SharedColor },
                IsHighlighted = row.Extract == _highlightedExtract,
                Extract = row.Extract,
            }));
        }

        if (_display.ShowTransits)
        {
            markers.AddRange(details.Transits.Select(t => Marker(MarkerKind.Transit, t, t.Name, MapScene.SharedColor, "Walk to another map")));
        }

        var quests = _display.ShowQuests && _currentMapName is not null ? ObjectiveMarkerFactory.BuildForMap(_quests, _currentMapName) : new();
        foreach (var quest in quests)
        {
            var text = string.Join("\n", quest.Keys.Select(k => DescribeKeys(k)).Prepend(quest.ObjectiveDescription));

            // A step that's about leaving through this very exit.
            var isAtExit = markers.Exists(m => m.Kind is MarkerKind.Extract or MarkerKind.Transit && PmcSpawns.Distance(m.World, quest.Place) < 2);
            markers.Add(Marker(MarkerKind.Quest, quest.Place, quest.QuestName, MapScene.QuestColor, text, isBelow: isAtExit));

            // Any that the marker itself would cover add nothing.
            markers.AddRange(quest.Place.Spots.Where(s => PmcSpawns.Distance(s, quest.Place) > 4)
                .Select(s => Marker(MarkerKind.QuestSpot, s, quest.QuestName, MapScene.QuestColor, text + "\nOne of several places for this step")));
        }

        if (_display.ShowNotes)
        {
            markers.AddRange(_display.MapNotes.Where(n => n.Map == _currentMapName).Select(n => new MapMarker
            {
                Kind = MarkerKind.Note,
                World = new MapPoint { X = n.X, Z = n.Z },
                Place = Scene.ToMap(n.X, n.Z),
                Name = n.Text,
                Details = "Your note. Click to change or delete it.",
                Color = MapScene.PinColor,
                Note = n,
            }));
        }

        markers.AddRange(LootMarkers());

        if (_spawnsCheckBox.IsChecked == true)
        {
            markers.AddRange(OtherSpawns().Select(s => Marker(MarkerKind.Spawn, s, "PMC spawn", MapScene.SpawnColor)));
        }

        if (_display.ShowScavs)
        {
            markers.AddRange(details.ScavSpawns.Select(s => Marker(MarkerKind.Scav, s, "Scavs", MapScene.ScavColor, "Can appear here")));
        }
        if (_display.ShowSniperScavs)
        {
            markers.AddRange(details.SniperScavs.Select(s => Marker(MarkerKind.SniperScav, s, "Sniper Scav", MapScene.ScavColor, "Can be up here, watching for players")));
        }

        if (_display.ShowLocks)
        {
            markers.AddRange(details.Locks.Select(l => Marker(
                _stash.CountOf(l.KeyId) > 0 ? MarkerKind.OpenLock : MarkerKind.Lock, l, l.KeyName,
                _stash.CountOf(l.KeyId) > 0 ? MapScene.ItemColor : MapScene.PlainColor,
                (_stash.CountOf(l.KeyId) > 0 ? "You have this key. " : string.Empty) + (l.Type == "trunk" ? "Locked car boot" : "Locked door") + (l.NeedsPower ? ", and the power has to be on" : string.Empty) + ". Click for the key.",
                l.KeyId)));
        }

        if (_display.ShowPadlocks && IsSeason)
        {
            markers.AddRange(details.Padlocks.Select(p => Marker(
                MarkerKind.Padlock, p, "Padlock", MapScene.PlainColor, "A multitool opens it if you have the Lockpicker perk")));
        }

        if (_display.ShowSwitches)
        {
            markers.AddRange(details.Switches.Select(s => Marker(MarkerKind.Switch, s, s.Name, MapScene.PlainColor, "Switch")));
        }

        if (_display.ShowGuns)
        {
            markers.AddRange(details.MountedGuns.Select(g => Marker(MarkerKind.Gun, g, g.Name, MapScene.PlainColor, "Mounted gun")));
            markers.AddRange(details.BtrStops.Select(b => Marker(MarkerKind.BtrStop, b, b.Name, MapScene.PlainColor, "BTR stop")));
        }

        if ((_display.ShowBestLoot || _display.ShowOtherLoot) && _currentMapName is not null)
        {
            foreach (var container in _lootContainersByMap?.GetValueOrDefault(_currentMapName) ?? new())
            {
                var isBest = LootContainerTiers.GetTier(container.ContainerNormalizedName) == LootTier.High;
                if (isBest ? _display.ShowBestLoot : _display.ShowOtherLoot)
                {
                    markers.Add(Marker(
                        isBest ? MarkerKind.BestLoot : MarkerKind.OtherLoot,
                        new MapPoint { X = container.X, Y = container.Y, Z = container.Z },
                        container.ContainerName,
                        isBest ? MapScene.GoodLootColor : MapScene.PlainColor));
                }
            }
        }

        Scene.Markers = markers;
        Scene.Areas.ForEach(h => h.Outline.Dispose());
        Scene.Areas = _display.ShowDangers
            ? details.Hazards.Select(h => new AreaShape(OutlineOf(h.Outline), h.Type == "sniper" ? MapScene.SniperColor : MapScene.MineColor)).ToList()
            : new();
        var mortars = _display.ShowMortars && IsSeason ? details.MortarZones : new();
        Scene.Areas.AddRange(mortars.Select(z => new AreaShape(OutlineOf(z.Outline), MapScene.MortarColor, IsDashed: true, Fill: 22)));
        Scene.Areas.AddRange(quests.SelectMany(q => q.Place.Spots).Where(s => s.Outline.Count > 2)
            .Select(s => new AreaShape(OutlineOf(s.Outline), MapScene.QuestColor, Fill: 40)));
        Scene.Bosses = _display.ShowBosses ? BossAreas(details) : new();
        Scene.PlaceNames = _display.ShowPlaceNames
            ? CurrentCalibration.Pois.Select(p => new PlaceName(Scene.ToMap(p.X, p.Z), p.Text, p.RotationDegrees, p.Size)).ToList()
            : new();

        // A few are partly or wholly past the edge of the map.
        Scene.PlaceNames.AddRange(mortars
            .Select(z => Scene.ToMap(z.Outline.Average(p => p.X), z.Outline.Average(p => p.Z)))
            .Where(p => p.X > 0 && p.Y > 0 && p.X < Scene.Picture.Width && p.Y < Scene.Picture.Height)
            .Select(p => new PlaceName(p, "Mortar strikes", 0, 75)));
        Redraw();
    }

    private MapLayer? FloorAt(float x, float y, float z) => MapCoordinateTransform.SelectLayer(x, y, z, CurrentCalibration!);

    private MapMarker Marker(MarkerKind kind, MapPoint place, string name, SKColor color, string? details = null, string? itemId = null, bool isBelow = false) => new()
    {
        IsBelow = isBelow,
        Kind = kind,
        World = place,
        Place = Scene.ToMap(place.X, place.Z),
        Floor = FloorAt(place.X, place.Y, place.Z),
        Name = name,
        Details = details,
        Color = color,
        ItemId = itemId,
    };

    private SKPath OutlineOf(List<MapPoint> outline)
    {
        var builder = new SKPathBuilder();
        for (var i = 0; i < outline.Count; i++)
        {
            var point = Scene.ToMap(outline[i].X, outline[i].Z);
            if (i == 0)
            {
                builder.MoveTo(point);
            }
            else
            {
                builder.LineTo(point);
            }
        }
        builder.Close();
        return builder.Detach();
    }

    // One circle per area, around every spot a boss can appear in, naming all
    // the bosses that use it. An area in several pieces gets a circle for each,
    // without chances: nothing says how they're divided.
    private List<BossArea> BossAreas(MapDetails details) =>
        details.Bosses
            .SelectMany(b => b.Locations.Where(l => l.Positions.Count > 0).Select(l => (Boss: b, Location: l)))
            .GroupBy(x => x.Location.Zone)
            .SelectMany(area =>
            {
                var pieces = BossLocation.Split(area.SelectMany(x => x.Location.Positions).ToList());
                var names = area.OrderBy(x => x.Location.Chance)
                    .Select(x => x.Boss.Name + (pieces.Count == 1 ? $" {FormatPercent(x.Location.Chance)}" : string.Empty))
                    .ToList();
                return pieces.Select(piece => (Spots: piece, Names: names));
            })
            .Select(area =>
            {
                var spots = area.Spots.Select(p => Scene.ToMap(p.X, p.Z)).ToList();
                var center = new SKPoint((spots.Min(p => p.X) + spots.Max(p => p.X)) / 2, (spots.Min(p => p.Y) + spots.Max(p => p.Y)) / 2);
                return new BossArea(
                    center,
                    Math.Max(SKPoint.Distance(Scene.ToMap(0, 0), Scene.ToMap(MinBossAreaMetres, 0)), spots.Max(p => SKPoint.Distance(p, center))),
                    area.Names);
            })
            .ToList();

    // The mouse

    private void ShowTipAt(Point mouse)
    {
        if (Scene.FindMarker(View, ToSkia(mouse)) is not { } marker)
        {
            HideTip();
            return;
        }

        MapCanvas.Cursor = marker.ItemId is not null || marker.Extract is not null || marker.Note is not null ? Cursors.Hand : Cursors.Arrow;
        var lines = new List<string>();
        if (marker.Details is { Length: > 0 } details)
        {
            lines.Add(details);
        }
        if (Scene.IsOnOtherFloor(marker))
        {
            lines.Add($"On another floor: {marker.Floor?.Name ?? "ground"}");
        }
        if (PositionOnShownMap is { } position)
        {
            var hasHeight = marker.Kind is not (MarkerKind.Extract or MarkerKind.Transit or MarkerKind.Note);
            lines.Add(hasHeight ? RelativePosition.Of(marker.World, position).Text : DescribeFrom(position, marker.World));
        }

        MarkerTipName.Text = marker.Name;
        MarkerTipText.Text = string.Join("\n", lines);
        MarkerTipText.Visibility = lines.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        MarkerTip.Visibility = Visibility.Visible;
        MarkerTip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = MarkerTip.DesiredSize;
        var (x, y) = (mouse.X / _textScale, mouse.Y / _textScale);
        Canvas.SetLeft(MarkerTip, x + 16 + size.Width > MapArea.ActualWidth ? Math.Max(0, x - 12 - size.Width) : x + 16);
        Canvas.SetTop(MarkerTip, y + 16 + size.Height > MapArea.ActualHeight ? Math.Max(0, y - 12 - size.Height) : y + 16);
    }

    private void HideTip()
    {
        MarkerTip.Visibility = Visibility.Collapsed;
        if (_dragStart is null)
        {
            MapCanvas.Cursor = Cursors.Hand;
        }
    }

    private void OnMarkerClicked(MapMarker marker)
    {
        if (marker.ItemId is { } itemId)
        {
            ItemRequested?.Invoke(this, itemId);
        }
        else if (marker.Note is { } note)
        {
            SetPin(new MapPoint { X = note.X, Z = note.Z }, note);
        }
        else if (marker.Extract is { } extract)
        {
            ExtractList.SelectedItem = extract == _highlightedExtract ? null : _currentExtracts.Find(r => r.Extract == extract);
        }
    }

    // The pin

    private void OnMapRightClick(object sender, MouseButtonEventArgs e)
    {
        if (Scene.Picture is null)
        {
            return;
        }

        var mouse = ToSkia(e.GetPosition(MapCanvas));
        var isOnPin = Scene.Pin is { } pin && SKPoint.Distance(View.ToScreen(Scene.ToMap(pin.X, pin.Z)) + new SKPoint(0, -14), mouse) < 16;
        SetPin(isOnPin ? null : Scene.ToWorld(View.ToMap(mouse)));
    }

    // note is the one the pin is on, if it's on one.
    private void SetPin(MapPoint? place, MapNote? note = null)
    {
        Scene.Pin = place;
        _pinnedNote = note;
        NoteBox.Text = note?.Text ?? string.Empty;
        SaveNoteButton.IsEnabled = false;
        DeleteNoteButton.Visibility = note is null ? Visibility.Collapsed : Visibility.Visible;
        UpdatePinText();
        Redraw();
    }

    private void OnRemovePinClick(object sender, RoutedEventArgs e) => SetPin(null);

    private void OnNoteChanged(object sender, TextChangedEventArgs e) =>
        SaveNoteButton.IsEnabled = NoteBox.Text.Trim() is { Length: > 0 } text && text != _pinnedNote?.Text;

    private void OnNoteKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && SaveNoteButton.IsEnabled)
        {
            SaveNote();
        }
    }

    private void OnSaveNoteClick(object sender, RoutedEventArgs e) => SaveNote();

    private void SaveNote()
    {
        if (Scene.Pin is not { } pin || _currentMapName is not { } map)
        {
            return;
        }

        if (_pinnedNote is null)
        {
            _pinnedNote = new MapNote { Map = map, X = pin.X, Z = pin.Z };
            _display.MapNotes.Add(_pinnedNote);
        }
        _pinnedNote.Text = NoteBox.Text.Trim();
        _saveSettings();
        SetPin(null);
        UpdateMarkers();
    }

    private void OnDeleteNoteClick(object sender, RoutedEventArgs e)
    {
        if (_pinnedNote is not null)
        {
            _display.MapNotes.Remove(_pinnedNote);
            _saveSettings();
        }
        SetPin(null);
        UpdateMarkers();
    }

    private void UpdatePinText()
    {
        PinPanel.Visibility = Scene.Pin is null ? Visibility.Collapsed : Visibility.Visible;
        PinText.Text = Scene.Pin is not { } pin ? string.Empty
            : PositionOnShownMap is { } position ? $"Pin: {DescribeFrom(position, pin)}"
            : "Pin: take a screenshot in game to see how far";
    }
}
