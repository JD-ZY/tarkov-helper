using System.Windows;
using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// The season page: what's different this season, how to get along with the UN,
// and working out which perks to pick. Only there for PvP Season.
public partial class MainWindow
{
    // The season the rules about UN soldiers below are for.
    private const string UntarSeasonId = "6ae4930d8814ccf1cd045e5b";

    // Not in tarkov.dev's data. From the 1.4 patch notes and players' guides.
    private static readonly string[] UntarDislikes =
    {
        "Shooting near them, or killing a PMC while you don't have their radio",
        "Running, aiming or hanging around at their checkpoints",
        "Getting too close, or ignoring their warning",
        "Hitting one of them, even by accident",
        "Going past \"Sealed by UNTAR\" signs, posters and tape",
        "Opening their crates",
    };

    private static readonly string[] UntarFacts =
    {
        "They leave PMCs alone until you break a rule. After that they're enemies for the rest of the raid, and the UN's extracts are shut to you.",
        "They always shoot Scavs, and that includes you on a Scav run.",
        "Peacekeeper's first quest gives you a UNTAR radio. With it on you, they check each kill you make and let it go if it was a Scav, or if the other player shot first.",
        "Car extracts are theirs and cost euros.",
        "Mortar strikes are back: get indoors when one starts.",
    };

    public sealed record PerkRow(SeasonPerk Perk, bool IsPicked, SeasonPerk? Clash)
    {
        public string Name => Perk.Name;
        public string Description => Perk.Description;
        public string? Picture => Perk.PictureLink;
        public string Points => Perk.Points.ToString("+0;-0");
        public bool GivesPoints => Perk.Points > 0;
        public bool CanPick => IsPicked || Clash is null;
        public string Note => CanPick || Clash is null ? string.Empty : $"Can't go with {Clash.Name}";
    }

    private Season? _season;

    private async Task LoadSeasonAsync(bool forceRefresh)
    {
        var isSeason = _currentGameMode == GameMode.PvpSeason;
        SeasonNav.Visibility = isSeason ? Visibility.Visible : Visibility.Collapsed;
        if (!isSeason)
        {
            if (SeasonNav.IsChecked == true)
            {
                QuestsNav.IsChecked = true;
            }
            return;
        }

        try
        {
            _season = await _seasonRepository.LoadAsync(forceRefresh);
            RefreshPage();
        }
        catch (Exception ex)
        {
            AppLog.Write("Loading the season", ex);
            SeasonHintText.Text = "Couldn't load the season. Check your internet connection, then press Refresh game data in Settings.";
        }
    }

    private void RefreshSeason()
    {
        if (_season is not { } season)
        {
            return;
        }

        var ends = season.EndsAt.ToLocalTime();
        var days = (int)Math.Ceiling((ends - DateTime.Now).TotalDays);
        SeasonHintText.Text = days > 0 ? $"{season.Name}, until {ends:d MMMM yyyy} ({days} {(days == 1 ? "day" : "days")} left)" : season.Name;
        WebPicture.SetLink(SeasonPicture, season.PictureLink);

        SeasonInfoPanel.Children.Clear();
        if (season.Id == UntarSeasonId)
        {
            AddSection(SeasonInfoPanel, "UN soldiers turn on you for", UntarDislikes);
            AddSection(SeasonInfoPanel, "Good to know", UntarFacts);
        }
        AddHeading(SeasonInfoPanel, "What's different for everyone");
        foreach (var rule in season.Rules)
        {
            AddText(SeasonInfoPanel, rule.Name);
            AddText(SeasonInfoPanel, rule.Description, "DimBrush");
        }

        ShowPerks();
    }

    private void OnPerkViewChanged(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
        {
            ShowPerks();
        }
    }

    private void ShowPerks()
    {
        if (_season is not { } season)
        {
            return;
        }

        var picked = _settings.Display.SeasonPerks.ToHashSet();
        PerkList.ItemsSource = season.Perks
            .Where(p => PickedPerksButton.IsChecked == true ? picked.Contains(p.Id)
                : HardPerksButton.IsChecked == true ? p.Points > 0
                : HelpfulPerksButton.IsChecked != true || p.Points <= 0)
            .OrderBy(p => p.Points > 0)
            .ThenByDescending(p => Math.Abs(p.Points))
            .ThenBy(p => p.Name)
            .Select(p => new PerkRow(p, picked.Contains(p.Id), season.ClashOf(p, picked)))
            .ToList();

        var left = season.PointsLeft(picked);
        PerkPointsText.Text = left.ToString();
        PerkPointsText.Foreground = (System.Windows.Media.Brush)FindResource(left < 0 ? "BadBrush" : "GoodBrush");
        PerkPointsHint.Text = left < 0 ? $"points short. Add something from \"Harder\" worth {-left} or more."
            : picked.Count == 0 ? "points left. Helpful perks cost points, the ones that make it harder give them."
            : $"points left, with {picked.Count} {(picked.Count == 1 ? "perk" : "perks")} picked.";
        ClearPerksButton.Visibility = picked.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnPerkClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PerkRow row })
        {
            if (!_settings.Display.SeasonPerks.Remove(row.Perk.Id))
            {
                _settings.Display.SeasonPerks.Add(row.Perk.Id);
            }
            _settings.Save();
            ShowPerks();
        }
    }

    private void OnClearPerksClick(object sender, RoutedEventArgs e)
    {
        _settings.Display.SeasonPerks.Clear();
        _settings.Save();
        ShowPerks();
    }
}
