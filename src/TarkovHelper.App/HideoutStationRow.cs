using System.ComponentModel;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

public class HideoutStationRow : INotifyPropertyChanged
{
    public sealed record NeededItem(string? ItemId, string Text);

    public HideoutStationRow(HideoutStation station) => Station = station;

    public HideoutStation Station { get; }

    public string Name => Station.Name;
    public int MaxLevel => Station.Levels.Count > 0 ? Station.Levels.Max(l => l.Level) : 0;

    public int CurrentLevel
    {
        get => Station.CurrentLevel;
        set
        {
            Station.CurrentLevel = Math.Clamp(value, 0, MaxLevel);

            // Empty name = every property: what the next level needs follows
            // from this one.
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private HideoutLevel? Next => Station.Levels.Find(l => l.Level == CurrentLevel + 1);

    public string NextLevelStatus => Next is null ? "Fully built" : $"For level {CurrentLevel + 1} of {MaxLevel}:";

    public List<NeededItem> NextItems => (Next?.ItemRequirements ?? new())
        .Select(r => new NeededItem(r.Item.Id, $"{r.Count:N0}x {r.Item.Name}" + (r.FoundInRaid ? " (found in raid)" : string.Empty)))
        .ToList();

    public string NextOther => string.Join("\n", (Next?.StationRequirements ?? new())
        .Select(r => $"{r.StationName ?? r.StationId} level {r.Level}")
        .Concat((Next?.TraderRequirements ?? new()).Select(r => $"{r.TraderName} loyalty level {r.Level}")));
}
