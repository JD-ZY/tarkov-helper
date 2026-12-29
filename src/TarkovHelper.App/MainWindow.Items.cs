using System.Windows;
using System.Windows.Controls;
using TarkovHelper.Core;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// The items page: what something is worth, whether to keep it, and how to
// get it. Also where the item-lookup key ends up.
public partial class MainWindow
{
    private Dictionary<string, ItemDetails> _items = new();
    private Dictionary<string, string> _itemNames = new();
    private List<ItemTrade> _trades = new();
    private GameMode _itemsMode;
    private LooseLoot? _looseLoot;

    private async Task LoadItemsAsync(bool forceRefresh)
    {
        var mode = _currentGameMode;
        if (_items.Count > 0 && !forceRefresh && _itemsMode == mode)
        {
            return;
        }

        ItemsHintText.Text = "Loading items...";
        try
        {
            var items = await _itemRepository.LoadAsync(mode, forceRefresh);

            // The player may have switched mode while this was loading.
            if (mode != _currentGameMode)
            {
                return;
            }

            _items = items;
            _itemsMode = mode;
            _itemNames = items.ToDictionary(i => i.Key, i => i.Value.Name);
            _map.SetItemNames(_itemNames);
            ItemsHintText.Text = "Search for one here, or point at it in Tarkov and press the item key.";
            RefreshPage();
        }
        catch (Exception ex)
        {
            AppLog.Write("Loading items", ex);
            ItemsHintText.Text = "Couldn't load the items. Check your internet connection, then press Refresh game data in Settings.";
        }
    }

    // Last, when everything the player is waiting for has loaded.
    private async Task GetNewItemPicturesAsync()
    {
        try
        {
            var items = _items;
            var ids = await _itemPictures.DownloadMissingAsync(items.Keys);
            foreach (var item in ids.Select(id => items[id]))
            {
                _hoverLookup?.AddIcon(item.Id, item.Name, item.Width, item.Height, _itemPictures.PathOf(item.Id));
            }
            if (ids.Count > 0)
            {
                ItemIcons.ForgetMissing();
            }
        }
        catch (Exception ex)
        {
            AppLog.Write("Getting pictures of new items", ex);
        }
    }

    private async Task LoadTradesAsync(bool forceRefresh)
    {
        try
        {
            var mode = _currentGameMode;
            var trades = await _tradeRepository.LoadAsync(mode, forceRefresh);
            if (mode == _currentGameMode)
            {
                _trades = trades;
                ShowSelectedItem();
                RefreshPage();
            }
        }
        catch (Exception ex)
        {
            // Prices and what to keep are still there without these.
            AppLog.Write("Loading barters and crafts", ex);
        }
    }

    // The same in every mode.
    private async Task LoadLooseLootAsync(bool forceRefresh)
    {
        if (_looseLoot is not null && !forceRefresh)
        {
            return;
        }

        try
        {
            _looseLoot = await _lootRepository.LoadLooseAsync(forceRefresh);
            _map.SetLooseLoot(_looseLoot);
            ShowSelectedItem();
            RefreshPage();
        }
        catch (Exception ex)
        {
            AppLog.Write("Loading where items can be found", ex);
        }
    }

    private void OnItemFilterChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
        {
            RefreshItems();
        }
    }

    private void RefreshItems()
    {
        var query = ItemSearchBox.Text.Trim();
        var isByValue = ItemSortComboBox.SelectedIndex == 1;
        var isNeededOnly = ItemSortComboBox.SelectedIndex == 2;

        var items = _items.Values.Where(i =>
            (query.Length == 0 || i.Name.Contains(query, StringComparison.OrdinalIgnoreCase) || i.ShortName.Contains(query, StringComparison.OrdinalIgnoreCase)) &&
            (!isNeededOnly || _keepNotes.ContainsKey(i.Id)));

        // Names that start with what was typed come before ones that only have
        // it somewhere in them.
        items = isByValue
            ? items.OrderByDescending(ItemValue.PerSlot)
            : items.OrderBy(i => query.Length == 0 ? 0
                    : i.ShortName.Equals(query, StringComparison.OrdinalIgnoreCase) || i.Name.Equals(query, StringComparison.OrdinalIgnoreCase) ? 0
                    : i.Name.StartsWith(query, StringComparison.OrdinalIgnoreCase) ? 1
                    : 2)
                .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase);

        var selectedId = (ItemList.SelectedItem as ItemRow)?.Id;
        var rows = items.Select(i => new ItemRow(i, _keepNotes.GetValueOrDefault(i.Id))).ToList();
        ItemList.ItemsSource = rows;
        ItemList.SelectedItem = selectedId is not null ? rows.Find(r => r.Id == selectedId) : null;
        ItemCountText.Text = $"{rows.Count:N0} {(rows.Count == 1 ? "item" : "items")}";
        NoItemText.Text = _items.Count == 0 ? string.Empty
            : $"Pick an item to see what it's worth.\n\nIn Tarkov, point at one and press {_inputHook?.Binding ?? InputBinding.Default}.";
        ShowSelectedItem();
    }

    // Shows an item from anywhere in the app, whatever is being searched for.
    private void ShowItem(string? itemId)
    {
        if (itemId is null || !_items.TryGetValue(itemId, out var item))
        {
            return;
        }

        ItemSortComboBox.SelectedIndex = 0;
        ItemSearchBox.Text = item.Name;
        ItemsNav.IsChecked = true;
        RefreshItems();
        ItemList.SelectedItem = ItemList.Items.OfType<ItemRow>().FirstOrDefault(r => r.Id == itemId);
        ItemList.ScrollIntoView(ItemList.SelectedItem);
    }

    private void OnItemSelectionChanged(object sender, SelectionChangedEventArgs e) => ShowSelectedItem();

    private bool HasFleaFeeDiscount => _allStations.Exists(s => s.NormalizedName == "intelligence-center" && s.CurrentLevel >= 3);

    // Whether to keep an item, and how strongly.
    private (string Text, bool IsKeep) JudgeItem(string itemId)
    {
        if (_keepList.Count == 0)
        {
            return ("Can't tell whether to keep it yet: quests or hideout haven't loaded", false);
        }

        var verdict = KeepList.Describe(itemId, _keepList);
        if (_stash.CountOf(itemId) is > 0 and var have)
        {
            verdict += $". You have {have}";
        }
        return (verdict.Length > 0 ? verdict : "Money: spend or save it", verdict.Length > 0 && !verdict.StartsWith("OK to sell", StringComparison.Ordinal));
    }

    // What fits on the card in game under the verdict, most useful first.
    private string DescribeForCard(ItemDetails item)
    {
        var lines = new List<string>();
        if (KeepList.UsesOf(item.Id, _keepList) is { Count: > 0 } uses)
        {
            lines.Add($"Needed for: {string.Join(", ", uses.Take(4))}" + (uses.Count > 4 ? $" and {uses.Count - 4} more" : string.Empty));
        }
        if (DoorsFor(item.Id) is { Count: > 0 } doors)
        {
            lines.Add($"Opens doors on {string.Join(", ", doors.Select(d => MapNames.Display(d.Map)))}");
        }
        lines.Add(ItemValue.Describe(item, _character.Level, HasFleaFeeDiscount));
        lines.AddRange(item.Stats.Take(2));
        return string.Join("\n", lines.Where(l => l.Length > 0));
    }

    private List<(string Map, int Doors)> DoorsFor(string keyId) =>
        _mapDetails.GroupBy(m => MapNames.BaseName(m.Key))
            .Select(g => (Map: g.Key, Doors: g.Max(m => m.Value.Locks.Count(l => l.KeyId == keyId))))
            .Where(x => x.Doors > 0)
            .ToList();

    private void ShowSelectedItem()
    {
        var item = (ItemList.SelectedItem as ItemRow)?.Item;
        NoItemText.Visibility = item is null ? Visibility.Visible : Visibility.Collapsed;
        ItemDetailsPanel.Visibility = item is null ? Visibility.Collapsed : Visibility.Visible;
        if (item is null)
        {
            return;
        }

        ItemDetailsIcon.Source = ItemIcons.Find(item.Id);
        ItemDetailsName.Text = item.Name;
        ItemDetailsSummary.Text = $"{item.ShortName}  ·  {item.Width}x{item.Height}" + (item.WeightKg > 0 ? $"  ·  {item.WeightKg:0.###} kg" : string.Empty);

        var (verdict, isKeep) = JudgeItem(item.Id);
        ItemVerdictText.Text = verdict;
        ItemVerdictPanel.SetResourceReference(System.Windows.Controls.Border.BorderBrushProperty, isKeep ? "AccentBrush" : "GoodBrush");
        ItemHavePanel.Visibility = _keepNotes.ContainsKey(item.Id) || DoorsFor(item.Id).Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ItemHaveText.Text = _stash.CountOf(item.Id).ToString();
        ItemValueText.Text = ItemValue.Describe(item, _character.Level, HasFleaFeeDiscount);

        ItemDetailsBody.Children.Clear();
        AddSection(ItemDetailsBody, "What it does", item.Stats);
        if (item.Caliber is { } caliber && _allAmmoRows.Count > 0)
        {
            AddLinks(ItemDetailsBody, "Ammo for it", new[] { (DescribeBestAmmo(caliber), (Action)(() => ShowAmmoFor(caliber))) });
        }
        if (item.Gear?.ArmorClass > 0 && _allAmmoRows.Count > 0)
        {
            var finished = _allTasks.Where(t => t.IsComplete).Select(t => t.Name).ToHashSet();
            var rounds = AmmoGuide.GoesThrough(_allAmmoRows.Select(r => r.AmmoData), item.Gear.ArmorClass, _character, finished);
            if (rounds.Count == 0)
            {
                AddSection(ItemDetailsBody, "Goes through it", new[] { "Nothing traders sell you yet" });
            }
            AddLinks(ItemDetailsBody, "Goes through it, and you can buy it", rounds.Take(6)
                .Select(a => ($"{Calibers.NameOf(a.Caliber)} {a.ShortName}, damage {a.Damage}", (Action)(() => ShowAmmoFor(a.Caliber)))));
        }
        if (item.Gear?.CompleteId is { } completeId && _items.TryGetValue(completeId, out var complete))
        {
            AddLinks(ItemDetailsBody, "With all its parts", new[] { ($"{complete.Name}, {complete.Width}x{complete.Height}, {complete.WeightKg:0.##} kg", (Action)(() => ShowItem(completeId))) });
        }
        if (item.Gear?.Kind == GearKind.Weapon)
        {
            AddLinks(ItemDetailsBody, "Best parts", new[] { ("Put together a build", (Action)(() => ShowBuildFor(item.Id))) });
        }
        AddSection(ItemDetailsBody, "Prices", DescribePrices(item));

        var quests = _allTasks
            .Where(t => !t.IsComplete && QuestAvailability.IsForFaction(t, _character) &&
                (KeepList.ItemsUsedUp(t).Exists(u => u.Items.Exists(i => i.Id == item.Id)) ||
                 t.Objectives.Exists(o => !o.IsComplete && o.RequiredKeys.Exists(k => k.Exists(i => i.Id == item.Id)))))
            .OrderByDescending(t => t.IsActive).ThenBy(t => t.MinPlayerLevel ?? 0);
        AddLinks(ItemDetailsBody, "Quests that need it", quests.Select(t =>
        {
            var use = KeepList.ItemsUsedUp(t).FirstOrDefault(u => u.Items.Exists(i => i.Id == item.Id));
            return ((use.Items is null ? $"{t.Name}: opens a door" : $"{t.Name}: {use.Count}" + (use.FoundInRaid ? " found in raid" : string.Empty)) +
                (_character.Faction is null && t.FactionName is ("BEAR" or "USEC") ? $" ({t.FactionName})" : string.Empty) +
                (t.IsActive ? " (active)" : string.Empty), (Action)(() => ShowQuest(t)));
        }));

        AddSection(ItemDetailsBody, "Hideout upgrades that need it", ItemLookup.FindHideoutNeedsForItemId(_allStations, item.Id)
            .OrderByDescending(n => n.IsAvailableNow)
            .Select(n => $"{n.SourceName} {n.DetailText.ToLowerInvariant()}: {n.Count}" + (n.IsAvailableNow ? " (next upgrade)" : string.Empty)));

        AddLinks(ItemDetailsBody, "Opens doors on", DoorsFor(item.Id)
            .Select(x => ($"{MapNames.Display(x.Map)} ({x.Doors})", (Action)(() => ShowDoorsOn(x.Map)))));

        AddLinks(ItemDetailsBody, "Can lie around on", (_looseLoot?.MapsFor(item.Id) ?? new())
            .Select(m => ($"{MapNames.Display(m.Map)} ({m.Spots} {(m.Spots == 1 ? "spot" : "spots")})", (Action)(() => ShowSpotsOn(m.Map, item.Id)))));

        AddSection(ItemDetailsBody, "Often carried by", _mapDetails
            .SelectMany(m => m.Value.Bosses
                .Where(b => b.Loot.ContainsKey(item.Id))
                .Select(b => (b.Name, Map: MapNames.Display(MapNames.BaseName(m.Key)), Chance: b.Loot[item.Id])))
            .GroupBy(x => x.Name)
            .OrderByDescending(g => g.Max(x => x.Chance))
            .Select(g => $"{g.Key}, {g.Max(x => x.Chance):0}% ({string.Join(", ", g.Select(x => x.Map).Distinct().Order())})"));

        AddSection(ItemDetailsBody, "Often worn or used by", _mapDetails
            .SelectMany(m => m.Value.Bosses
                .Where(b => b.Gear.ContainsKey(item.Id))
                .Select(b => (Name: b.Gear[item.Id], Map: MapNames.Display(MapNames.BaseName(m.Key)))))
            .GroupBy(x => x.Name)
            .OrderBy(g => g.Key)
            .Select(g => $"{g.Key} ({string.Join(", ", g.Select(x => x.Map).Distinct().Order())})"));

        AddTrades("How to get it", _trades.Where(t => t.Gives.ItemId == item.Id));
        AddTrades("What it's used for", _trades.Where(t => t.Needs.Exists(n => n.ItemId == item.Id)));

        if (item.WikiLink is { } wiki)
        {
            AddLinks(ItemDetailsBody, "More", new[] { ("Wiki page", (Action)(() => OpenWebPage(wiki))) });
        }
    }

    private string DescribeBestAmmo(string caliber)
    {
        var completedQuests = _allTasks.Where(t => t.IsComplete).Select(t => t.Name).ToHashSet();
        var best = AmmoGuide.BestToBuy(_allAmmoRows.Select(r => r.AmmoData), caliber, _character, completedQuests);
        return best is null
            ? $"Traders don't sell you any yet. See all {Calibers.NameOf(caliber)} rounds"
            : $"Best you can buy: {best.ShortName}, penetration {best.PenetrationPower}. {AmmoGuide.Describe(best.PenetrationPower)}.";
    }

    private void ShowAmmoFor(string caliber)
    {
        AmmoSearchBox.Text = string.Empty;
        AmmoBuyableCheckBox.IsChecked = false;
        AmmoCaliberComboBox.SelectedItem = Calibers.NameOf(caliber);
        AmmoNav.IsChecked = true;
    }

    private void ShowSpotsOn(string map, string itemId)
    {
        _map.ShowItem(itemId);
        _map.PickMap(map);
        ShowMap();
    }

    private IEnumerable<string> DescribePrices(ItemDetails item)
    {
        if (item.FleaPriceRub is { } flea)
        {
            var change = item.PriceChangePercent is { } percent && Math.Abs(percent) >= 1
                ? $", {(percent > 0 ? "up" : "down")} {Math.Abs(percent):0}% in two days"
                : string.Empty;
            yield return $"Flea market: about {(item.FleaPriceEuros is { } euros ? $"{euros:N0}€, worth {flea:N0}₽" : $"{flea:N0}₽")}{change}";
        }
        else if (item.NormalFleaPriceRub is { } normal)
        {
            yield return $"Flea market: no season price known yet. In normal PvP it's about {normal:N0}₽.";
        }
        else
        {
            yield return "Can't be sold on the flea market";
        }

        if (item.BestTraderOffer is { } offer)
        {
            yield return $"Sells to {offer.TraderName} for {offer.PriceRub:N0}₽";
        }
        foreach (var buy in item.BuyOffers.OrderBy(o => o.PriceRub))
        {
            yield return $"Buy from {buy.TraderName} (level {buy.LoyaltyLevel}) for {buy.PriceRub:N0}₽" +
                (buy.RequiredQuestName is { } quest ? $", after finishing {quest}" : string.Empty);
        }
    }

    private void AddTrades(string heading, IEnumerable<ItemTrade> trades)
    {
        var all = trades.OrderBy(t => t.IsCraft).ThenBy(t => t.Source).ThenBy(t => t.Level).ToList();
        if (all.Count == 0)
        {
            return;
        }

        const int most = 12;
        AddHeading(ItemDetailsBody, heading);
        foreach (var trade in all.Take(most))
        {
            var time = TimeSpan.FromSeconds(trade.DurationSeconds);
            AddText(ItemDetailsBody, (trade.IsCraft ? "Craft: " : "Barter: ") + $"{trade.Source} level {trade.Level}" +
                (trade.IsCraft ? $", {(time.TotalHours >= 1 ? $"{(int)time.TotalHours} h " : string.Empty)}{time.Minutes} min" : string.Empty) +
                (trade.RequiredQuestName is { } quest ? $", after {quest}" : string.Empty), "DimBrush");
            AddText(ItemDetailsBody, trade.Needs.Count == 0
                ? $"Makes {Describe(trade.Gives)}"
                : $"{string.Join(" + ", trade.Needs.Select(Describe))}  →  {Describe(trade.Gives)}");
        }
        if (all.Count > most)
        {
            AddText(ItemDetailsBody, $"And {all.Count - most} more", "DimBrush");
        }

        string Describe(ItemAmount amount) =>
            (amount.Count == 1 ? string.Empty : $"{amount.Count:N0}x ") + (_itemNames.GetValueOrDefault(amount.ItemId) ?? "something");
    }

    // The item-lookup key

    private ItemHoverLookup? _hoverLookup;

    private bool _isLookingUpItem;

    private async Task LookUpItemAsync()
    {
        // A held key repeats.
        if (_isLookingUpItem || _hoverLookup is not { } lookup)
        {
            return;
        }

        _isLookingUpItem = true;
        ItemHoverResult? match = null;
        try
        {
            var names = _itemNames;
            match = await Task.Run(() => lookup.Resolve(names));
        }
        catch (Exception ex)
        {
            AppLog.Write("Looking up the item under the mouse", ex);
        }
        finally
        {
            _isLookingUpItem = false;
        }

        if (_isStopping)
        {
            return;
        }
        if (match is null)
        {
            AppLog.Write($"Item lookup found nothing: {lookup.LastIconMatchDiagnostic ?? "no details"}");
        }

        if (match is { } found && _items.TryGetValue(found.ItemId, out var item))
        {
            ShowItem(item.Id);
            if (_settings.Display.ShowCardInGame)
            {
                var (verdict, isKeep) = JudgeItem(item.Id);
                ShowCard(item.Name, verdict, DescribeForCard(item), item.Id, isKeep);
                return;
            }
        }
        else
        {
            const string problem = "Couldn't make out an item under the mouse";
            if (_settings.Display.ShowCardInGame)
            {
                ShowCard(problem, _itemNames.Count == 0 ? "The item list hasn't loaded yet." : "Try again with the mouse in the middle of it.");
                return;
            }

            ShowQuestMessage($"{problem}.");
        }

        BringForward(this);
    }
}
