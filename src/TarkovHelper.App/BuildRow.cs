using System.Globalization;
using System.Windows;
using TarkovHelper.Core;
using TarkovHelper.Core.Models;

namespace TarkovHelper.App;

// Where the player would get a part, and about what it costs them.
public sealed record PartSource(string Text, double PriceRub, bool IsLocked = false)
{
    // For parts that nobody sells: used when there's nothing else.
    private const double NotSoldPrice = 1_000_000;

    public static PartSource Find(ItemDetails? item, IEnumerable<ItemTrade> trades, PlayerCharacter character, IReadOnlySet<string> completedQuests, bool useFlea)
    {
        if (item is null)
        {
            return new("Not sold", NotSoldPrice, IsLocked: true);
        }

        var flea = item.FleaPriceRub ?? item.NormalFleaPriceRub;
        var barters = trades.Where(t => !t.IsCraft).OrderBy(t => t.Level).ToList();
        var sources = item.BuyOffers.Where(o => AmmoGuide.IsOpen(o, character, completedQuests))
            .Select(o => new PartSource($"{o.TraderName} level {o.LoyaltyLevel}, {o.PriceRub:N0}₽", o.PriceRub)).ToList();
        if (useFlea && flea is { } price && (character.Level is not { } level || level >= item.MinFleaLevel))
        {
            sources.Add(new($"Flea market{(item.FleaPriceRub is null ? " (normal PvP price)" : string.Empty)}, about {price:N0}₽", price));
        }
        if (sources.Count == 0)
        {
            // What the things for it cost isn't added up, so this is a guess.
            sources.AddRange(barters.Where(t => t.Level <= character.LevelWith(t.Source) && (t.RequiredQuestName is not { } quest || completedQuests.Contains(quest)))
                .Select(t => new PartSource($"Barter with {t.Source} level {t.Level}", flea ?? 20_000)));
        }
        if (sources.Count > 0)
        {
            return sources.MinBy(s => s.PriceRub)!;
        }

        if (item.BuyOffers.OrderBy(o => o.RequiredQuestName is not null).ThenBy(o => o.LoyaltyLevel).ThenBy(o => o.PriceRub).FirstOrDefault() is { } locked)
        {
            return new($"{locked.TraderName} level {locked.LoyaltyLevel}" + (locked.RequiredQuestName is { } after ? $" after {after}" : string.Empty) +
                $", {locked.PriceRub:N0}₽ (not open to you yet)", locked.PriceRub, IsLocked: true);
        }
        if (flea is { } fleaPrice)
        {
            return new($"Flea market, about {fleaPrice:N0}₽", fleaPrice, IsLocked: true);
        }
        return barters.Count > 0
            ? new($"Barter with {barters[0].Source} level {barters[0].Level} (not open to you yet)", NotSoldPrice / 10, IsLocked: true)
            : new("Not sold, only found in raid", NotSoldPrice, IsLocked: true);
    }
}

// One part of a build.
public sealed class BuildRow
{
    // source is null for what's on the weapon when it's bought.
    public BuildRow(BuildPart part, string name, PartSource? source, bool isWanted = false, bool isTakenOff = false)
    {
        Id = part.Part.Id;
        Name = name;
        Indent = new Thickness(8 + part.Depth * 18, 4, 8, 4);
        Recoil = Change(part.Part.Recoil, "%");
        Ergonomics = Change(part.Part.Ergonomics, string.Empty);
        IsOnWeapon = source is null;
        IsLocked = source?.IsLocked == true;
        Source = source?.Text ?? (isTakenOff ? "Comes with the weapon: take it off" : "Comes with the weapon");
        IsTakenOff = isTakenOff;
        IsWanted = isWanted;
    }

    public string Id { get; }
    public string Name { get; }

    // Parts that go on another part are set in from it.
    public Thickness Indent { get; }
    public string Recoil { get; }
    public string Ergonomics { get; }
    public string Source { get; }
    public bool IsOnWeapon { get; }
    public bool IsLocked { get; }
    public bool IsWanted { get; }
    public bool IsTakenOff { get; }

    private static string Change(double value, string unit) =>
        value == 0 ? "-" : (value > 0 ? "+" : string.Empty) + value.ToString("0.#", CultureInfo.InvariantCulture) + unit;
}
