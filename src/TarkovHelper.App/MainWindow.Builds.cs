using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// The builds page: the best parts for a weapon.
public partial class MainWindow
{
    private sealed record BuildWeapon(string Id, string Name);

    // A goal of the player's own, or what a quest asks for.
    private sealed record BuildChoice(string Name, BuildGoal Goal, TaskObjective? Quest = null);

    private static readonly BuildChoice[] BuildGoals =
    {
        new("Lowest recoil", BuildGoal.LowestRecoil),
        new("Low recoil, good ergonomics", BuildGoal.Balanced),
        new("Best ergonomics", BuildGoal.BestErgonomics),
    };

    private WeaponBuilder? _weaponBuilder;
    private GameMode? _weaponBuilderMode;
    private bool _isFillingBuilds;

    // The parts still to get for a build, to show over the game.
    private RaidBriefing? _shoppingList;
    private RaidBriefing? _shownShoppingList;

    // Opens the page on a weapon, and on what a quest wants it to be like.
    private async void ShowBuildFor(string? weaponId, TaskObjective? quest = null)
    {
        BuildsNav.IsChecked = true;
        await LoadWeaponPartsAsync();
        if ((BuildWeaponComboBox.ItemsSource as List<BuildWeapon>)?.Find(w => w.Id == weaponId) is not { } weapon)
        {
            return;
        }

        BuildWeaponComboBox.SelectedItem = weapon;
        if ((BuildGoalComboBox.ItemsSource as List<BuildChoice>)?.Find(c => c.Quest?.Id == quest?.Id) is { } choice)
        {
            BuildGoalComboBox.SelectedItem = choice;
        }
    }

    private async void RefreshBuilds()
    {
        await LoadWeaponPartsAsync();
        FillBuildGoals();
        ShowBuild();
    }

    // It's a lot of data for one page, so only once that's opened.
    private async Task LoadWeaponPartsAsync()
    {
        var mode = _currentGameMode;
        if (_items.Count == 0 || (_weaponBuilder is not null && _weaponBuilderMode == mode))
        {
            return;
        }

        try
        {
            var parts = await _weaponPartRepository.LoadAsync(mode);
            var builder = await Task.Run(() => new WeaponBuilder(parts));
            if (mode != _currentGameMode || _weaponBuilderMode == mode)
            {
                return;
            }

            _weaponBuilder = builder;
            _weaponBuilderMode = mode;
            var selected = (BuildWeaponComboBox.SelectedItem as BuildWeapon)?.Id ??
                _allTasks.Where(t => t.IsActive).SelectMany(t => t.Objectives).FirstOrDefault(o => o.Limits is not null && !o.IsComplete)?.Parts.FirstOrDefault()?.Id;
            var weapons = builder.Weapons.Where(w => _items.ContainsKey(w.Id))
                .Select(w => new BuildWeapon(w.Id, _items[w.Id].Name))
                .OrderBy(w => w.Name, StringComparer.OrdinalIgnoreCase).ToList();
            BuildWeaponComboBox.ItemsSource = weapons;
            BuildWeaponComboBox.SelectedItem = weapons.Find(w => w.Id == selected) ?? weapons.FirstOrDefault();
        }
        catch (Exception ex)
        {
            AppLog.Write("Loading weapon parts", ex);
            BuildStatusText.Text = "Couldn't load the weapon parts. Check your internet connection, then open this page again.";
        }
    }

    private void OnBuildWeaponChanged(object sender, SelectionChangedEventArgs e)
    {
        FillBuildGoals();
        ShowBuild();
    }

    private void OnBuildChoiceChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded && !_isFillingBuilds)
        {
            ShowBuild();
        }
    }

    // Quests that are waiting for this weapon come first.
    private void FillBuildGoals()
    {
        if (BuildWeaponComboBox.SelectedItem is not BuildWeapon weapon)
        {
            return;
        }

        var before = BuildGoalComboBox.SelectedItem as BuildChoice;
        var quests = _allTasks
            .Where(t => !t.IsComplete && QuestAvailability.IsForFaction(t, _character))
            .OrderByDescending(t => t.IsActive)
            .SelectMany(t => t.Objectives
                .Where(o => o.Limits is not null && !o.IsComplete && o.Parts.FirstOrDefault()?.Id == weapon.Id)
                .Select(o => new BuildChoice($"{t.Name}{(t.IsActive ? " (active)" : string.Empty)}", BuildGoal.Cheapest, o)))
            .ToList();
        var choices = quests.Concat(BuildGoals).ToList();

        _isFillingBuilds = true;
        BuildGoalComboBox.ItemsSource = choices;
        BuildGoalComboBox.SelectedItem =
            (before?.Quest is { } quest ? choices.Find(c => c.Quest?.Id == quest.Id) : null) ??
            (quests.Count > 0 && quests[0].Name.EndsWith("(active)", StringComparison.Ordinal) ? quests[0] : null) ??
            choices.Find(c => c.Quest is null && c.Goal == before?.Goal) ?? BuildGoals[0];
        _isFillingBuilds = false;
    }

    private void ShowBuild()
    {
        BuildNumbers.Children.Clear();
        BuildGrid.ItemsSource = null;
        BuildStatusText.Text = string.Empty;
        BuildExtras.Visibility = Visibility.Collapsed;
        if (_weaponBuilder is null || BuildWeaponComboBox.SelectedItem is not BuildWeapon weapon ||
            BuildGoalComboBox.SelectedItem is not BuildChoice choice || _weaponBuilder.Default(weapon.Id) is not { } sold)
        {
            return;
        }

        BuildSilencedCheckBox.IsEnabled = choice.Quest is null;
        BuildPicture.Source = ItemIcons.Find(_items.GetValueOrDefault(weapon.Id)?.Gear?.CompleteId ?? weapon.Id) ?? ItemIcons.Find(weapon.Id);

        var own = sold.Parts.Select(p => p.Part.Id).ToHashSet();
        var completedQuests = _allTasks.Where(t => t.IsComplete).Select(t => t.Name).ToHashSet();
        var trades = _trades.ToLookup(t => t.Gives.ItemId);
        var useFlea = BuildSourceComboBox.SelectedIndex >= 1;
        var sources = new Dictionary<string, PartSource>();
        var isAnyPart = BuildSourceComboBox.SelectedIndex == 2;
        double? PriceOf(string id) => own.Contains(id) ? 0 : SourceOf(id) is var source && source.IsLocked && !isAnyPart ? null : source.PriceRub;

        var limits = choice.Quest?.Limits;
        var build = limits is not null
            ? _weaponBuilder.BuildFor(weapon.Id, limits, PriceOf)
            : _weaponBuilder.Build(weapon.Id, choice.Goal, BuildSilencedCheckBox.IsChecked == true, PriceOf);
        if (build is null)
        {
            BuildStatusText.Text = (limits is not null ? "It can't be built with these parts." : "There's no suppressor for it among these parts.") +
                (isAnyPart ? string.Empty : " Try parts from more places.");
            return;
        }

        var misses = limits is null ? new List<string>() : WeaponBuilder.Misses(build, limits);
        if (misses.Count > 0)
        {
            BuildStatusText.Text = $"This is the closest these parts get, but it isn't enough for the quest: {string.Join(", ", misses).ToLowerInvariant()}." +
                (isAnyPart ? string.Empty : " Try parts from more places.");
        }

        if (limits?.MaxRecoil is { } maxRecoil)
        {
            // Quests add the two up.
            ShowNumber("Recoil in all", $"{build.RecoilUp + build.RecoilSideways:0}", $"{maxRecoil:0} or less", !misses.Contains("Recoil"));
        }
        else
        {
            ShowNumber("Recoil up", $"{build.RecoilUp:0}", $"was {sold.RecoilUp:0}", IsBetter(sold.RecoilUp, build.RecoilUp));
            ShowNumber("Recoil sideways", $"{build.RecoilSideways:0}", $"was {sold.RecoilSideways:0}", IsBetter(sold.RecoilSideways, build.RecoilSideways));
        }
        if (limits?.MinErgonomics is { } minErgonomics)
        {
            ShowNumber("Ergonomics", $"{build.Ergonomics:0.#}", $"{minErgonomics:0} or more", !misses.Contains("Ergonomics"));
        }
        else
        {
            ShowNumber("Ergonomics", $"{build.Ergonomics:0.#}", $"was {sold.Ergonomics:0.#}", IsBetter(build.Ergonomics, sold.Ergonomics));
        }
        ShowNumber("Weight", $"{build.WeightKg:0.0#} kg",
            limits?.MaxWeightKg is { } maxWeight ? $"{maxWeight:0.0#} kg or less" : $"was {sold.WeightKg:0.0#}",
            limits?.MaxWeightKg is null ? null : !misses.Contains("Weight"));
        ShowNumber("Size", $"{build.Width}x{build.Height}", $"was {sold.Width}x{sold.Height}", null);

        var rows = build.Parts
            .Select(p => new BuildRow(
                p, _items.GetValueOrDefault(p.Part.Id)?.Name ?? p.Part.Id, own.Contains(p.Part.Id) ? null : SourceOf(p.Part.Id), limits?.Parts.Contains(p.Part.Id) == true))
            .ToList();
        var takenOff = sold.Parts.Where(p => !build.Parts.Exists(b => b.Part.Id == p.Part.Id)).DistinctBy(p => p.Part.Id)
            .Select(p => new BuildRow(p, _items.GetValueOrDefault(p.Part.Id)?.Name ?? p.Part.Id, null, isTakenOff: true)).ToList();
        rows.AddRange(takenOff);
        var bought = build.Parts.Where(p => !own.Contains(p.Part.Id)).Select(p => SourceOf(p.Part.Id)).ToList();
        ShowNumber("Parts to get", $"{bought.Sum(s => s.PriceRub):N0}₽", $"{bought.Count} {(bought.Count == 1 ? "part" : "parts")}", null);
        BuildGrid.ItemsSource = rows;

        BuildExtras.Visibility = Visibility.Visible;
        var caliber = _items.GetValueOrDefault(weapon.Id)?.Caliber;
        BuildAmmoButton.Tag = caliber;
        BuildAmmoButton.Content = caliber is null || _allAmmoRows.Count == 0 ? string.Empty : $"Ammo: {DescribeBestAmmo(caliber)}";
        var toGet = rows.Where(r => !r.IsOnWeapon).ToList();
        _shownShoppingList = toGet.Count == 0 ? null : new RaidBriefing(
            weapon.Name, limits is null ? "Parts to get" : $"Parts to get for {choice.Name.Replace(" (active)", string.Empty)}",
            toGet.Select(r => new BriefingLine(r.Name, r.Source))
                .Concat(takenOff.Count > 0 ? new[] { new BriefingLine("Take off", string.Join(", ", takenOff.Select(r => r.Name))) } : Array.Empty<BriefingLine>())
                .ToList());
        BuildOverGameCheckBox.IsEnabled = _shownShoppingList is not null;
        BuildOverGameCheckBox.Content = $"Show the parts over Tarkov with {RaidCardHotkeyButton.Content}";
        if (BuildOverGameCheckBox.IsChecked == true)
        {
            _shoppingList = _shownShoppingList;
        }

        PartSource SourceOf(string id)
        {
            if (!sources.TryGetValue(id, out var source))
            {
                sources[id] = source = PartSource.Find(_items.GetValueOrDefault(id), trades[id], _character, completedQuests, useFlea);
            }
            return source;
        }

        static bool? IsBetter(double higher, double lower) => Math.Abs(higher - lower) < 0.5 ? null : higher > lower;
    }

    private void ShowNumber(string label, string value, string note, bool? isGood)
    {
        var panel = new StackPanel();
        AddText(panel, label, "DimBrush");
        AddText(panel, value);
        AddText(panel, note, isGood switch { true => "GoodBrush", false => "BadBrush", null => "DimBrush" });
        var number = (TextBlock)panel.Children[1];
        number.FontSize = 20;
        number.FontWeight = FontWeights.SemiBold;
        BuildNumbers.Children.Add(new Border { Child = panel, Style = (Style)FindResource("Card"), MinWidth = 112, Margin = new Thickness(0, 0, 8, 8) });
    }

    private void OnBuildOverGameClick(object sender, RoutedEventArgs e) =>
        _shoppingList = BuildOverGameCheckBox.IsChecked == true ? _shownShoppingList : null;

    private void OnBuildAmmoClick(object sender, RoutedEventArgs e)
    {
        if (BuildAmmoButton.Tag is string caliber)
        {
            ShowAmmoFor(caliber);
        }
    }

    private void OnBuildDoubleClick(object sender, MouseButtonEventArgs e) => ShowItem(RowAt<BuildRow>(e.OriginalSource)?.Id);
}
