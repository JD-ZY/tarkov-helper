using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.JsonFallback;

// The app's only source of tarkov.dev data. json.tarkov.dev is a static
// Cloudflare R2-backed REST mirror that tarkov.dev's own website is built on.
// (This began as the fallback for api.tarkov.dev/graphql, hence the
// namespace; that API has since been retired and answers HTTP 410.)
//
// Quirks verified against real live responses, not assumed:
// - Endpoints return raw internal IDs in "name"/"description" fields
//   (e.g. "<id> name") instead of real text - actual localized strings live
//   in a SEPARATE sibling file at {endpoint}_{langCode} (e.g. "tasks_en"),
//   as a flat dictionary keyed by those exact placeholder strings.
// - Query params/headers for language selection do nothing - it's static
//   file storage, not a dynamic API.
// - Trader/item references inside tasks are bare ID strings, not nested
//   objects - a separate traders/items fetch + translation pass is needed
//   to resolve names.
public partial class JsonTarkovDevClient
{
    private const string BaseUrl = "https://json.tarkov.dev";
    private readonly HttpClient _http;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters =
        {
            new BlankNumberConverter<int>(), new BlankNumberConverter<float>(), new BlankNumberConverter<double>(), new BlankNumberConverter<bool>(),
        },
    };

    // tarkov.dev's files shrink to about a tenth of their size when
    // compressed, which HttpClient doesn't ask for by itself.
    private static readonly Lazy<HttpClient> CompressedHttp = new(() => new HttpClient(new SocketsHttpHandler
    {
        AutomaticDecompression = System.Net.DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(10),
    }));

    // Quests, hideout, ammo, items and maps are all built from a handful of
    // the same files, so at startup one download serves everyone who asks for
    // it. Dropped after a minute: these are big.
    private static readonly TimeSpan ShareFor = TimeSpan.FromMinutes(1);
    private readonly Dictionary<string, Task<JsonElement>> _shared = new();
    private readonly bool _canShare;

    public JsonTarkovDevClient(HttpClient? httpClient = null)
    {
        _http = httpClient ?? CompressedHttp.Value;
        _canShare = httpClient is null;
    }

    private static string PathFor(GameMode mode) => mode switch
    {
        GameMode.Pve => "pve",
        GameMode.PvpSeason => "pvp-season",
        _ => "regular",
    };

    public async Task<List<QuestTask>> GetTasksAsync(GameMode mode, CancellationToken ct = default)
    {
        var gameMode = PathFor(mode);
        var tasksJson = await FetchJsonAsync($"{BaseUrl}/{gameMode}/tasks", ct);
        var translations = await FetchTranslationDictionaryAsync($"{BaseUrl}/{gameMode}/tasks_en", ct);
        var traderNames = await FetchTraderNamesAsync(gameMode, ct);
        var itemNames = await FetchItemNamesAsync(gameMode, ct);
        var mapsJson = await FetchJsonAsync($"{BaseUrl}/{gameMode}/maps", ct);

        var shortNames = await FetchItemNamesAsync(gameMode, ct, " ShortName");

        return ParseTasks(tasksJson, translations, traderNames, itemNames, ParseMapNormalizedNames(mapsJson), shortNames, ParseExits(mapsJson));
    }

    // Every item with its flea and trader prices, keyed by item ID.
    public async Task<Dictionary<string, ItemDetails>> GetItemDetailsAsync(GameMode mode, CancellationToken ct = default)
    {
        var gameMode = PathFor(mode);
        var itemsJson = await FetchJsonAsync($"{BaseUrl}/{gameMode}/items", ct);
        var translations = await FetchTranslationDictionaryAsync($"{BaseUrl}/{gameMode}/items_en", ct);
        var traderNames = await FetchTraderNamesAsync(gameMode, ct);

        return ParseItemDetails(itemsJson, translations, traderNames, await FetchTaskNamesAsync(gameMode, ct));
    }

    // Internal (not private) so tests can feed captured JSON fixtures directly.
    internal static Dictionary<string, ItemDetails> ParseItemDetails(
        JsonElement itemsRoot, IReadOnlyDictionary<string, string> translations, IReadOnlyDictionary<string, string> traderNames,
        IReadOnlyDictionary<string, string>? taskNames = null)
    {
        var result = new Dictionary<string, ItemDetails>();

        if (!itemsRoot.TryGetProperty("data", out var dataElement) ||
            !dataElement.TryGetProperty("items", out var itemsElement))
        {
            return result;
        }

        var fleaMarket = dataElement.TryGetProperty("fleaMarket", out var fleaElement)
            ? fleaElement.Deserialize<JsonFleaMarketDto>(JsonOptions)
            : null;

        var categories = !dataElement.TryGetProperty("itemCategories", out var categoriesElement)
            ? new Dictionary<string, string>()
            : categoriesElement.EnumerateObject().ToDictionary(c => c.Name, c => PropertyOf(c.Value, "normalizedName") ?? string.Empty);

        // PvP Season's flea market only takes euros, and avg24hPrice is in them.
        // Not low24hPrice though: that's the normal market's, in roubles.
        var isInEuros = fleaMarket?.AllowedCurrencies is ["EUR"];
        var euroInRub = isInEuros && itemsElement.TryGetProperty(KeepList.EuroId, out var euroElement)
            ? euroElement.Deserialize<JsonItemDto>(JsonOptions)?.BasePrice ?? 0
            : 0;

        foreach (var itemProperty in itemsElement.EnumerateObject())
        {
            var dto = itemProperty.Value.Deserialize<JsonItemDto>(JsonOptions);
            if (dto?.Id is null)
            {
                continue;
            }

            var name = dto.Name is not null && translations.TryGetValue(dto.Name, out var translatedName)
                ? translatedName
                : dto.Id;

            TraderOffer? bestOffer = null;
            foreach (var offer in dto.SellToTrader ?? new List<JsonSellToTraderDto>())
            {
                if (offer.PriceRub is not { } priceRub || offer.Trader is null)
                {
                    continue;
                }

                if (bestOffer is null || priceRub > bestOffer.PriceRub)
                {
                    var traderName = traderNames.TryGetValue(offer.Trader, out var resolvedName) ? resolvedName : offer.Trader;
                    bestOffer = new TraderOffer { TraderName = traderName, PriceRub = priceRub };
                }
            }

            var fleaPriceRub = !isInEuros ? dto.Avg24hPrice
                : euroInRub > 0 && dto.Avg24hPrice is { } euros ? (int)Math.Round(euros * euroInRub)
                : null;

            // A complete weapon only has what its parts change.
            var weapon = PropertyOf(dto.Properties, "baseItem") is { } baseId && itemsElement.TryGetProperty(baseId, out var baseItem) &&
                baseItem.TryGetProperty("properties", out var baseProperties) ? baseProperties : dto.Properties;
            var caliber = PropertyOf(weapon, "propertiesType") == "ItemPropertiesWeapon" ? PropertyOf(weapon, "caliber") : null;
            var stats = ItemStats.Describe(dto.Properties);
            if (caliber is not null && PropertyOf(dto.Properties, "caliber") is null)
            {
                stats.Insert(0, ItemStats.Describe(weapon)[0]);
            }

            result[dto.Id] = new ItemDetails
            {
                Stats = stats,
                Caliber = caliber,
                WeightKg = dto.Weight,
                Id = dto.Id,
                Name = name,
                ShortName = dto.ShortName is not null ? translations.GetValueOrDefault(dto.ShortName, string.Empty) : string.Empty,
                WikiLink = dto.WikiLink,
                Types = dto.Types ?? new List<string>(),
                FleaPriceRub = fleaPriceRub,
                FleaPriceEuros = isInEuros ? dto.Avg24hPrice : null,
                PriceChangePercent = dto.ChangeLast48hPercent,
                BestTraderOffer = bestOffer,
                BuyOffers = BuildBuyOffers(dto.BuyFromTrader, traderNames, taskNames),
                Gear = Gear.Read(itemProperty.Value, itemsElement, categories),
                Width = Math.Max(1, dto.Width),
                Height = Math.Max(1, dto.Height),
                StackSize = Math.Max(1, dto.StackMaxSize),
                FleaFeeRub = fleaMarket is not null && fleaPriceRub is { } fleaPrice
                    ? ItemValue.FleaFee(dto.BasePrice, fleaPrice, fleaMarket.SellOfferFeeRate, fleaMarket.SellRequirementFeeRate)
                    : 0,
                MinFleaLevel = Math.Max(fleaMarket?.MinPlayerLevel ?? 0, dto.MinLevelForFlea ?? 0),
            };
        }

        Gear.FindHeadsets(result.Where(r => r.Value.Gear is not null).ToDictionary(r => r.Key, r => r.Value.Gear!), itemsElement);
        return result;
    }

    private static string? PropertyOf(JsonElement properties, string name) =>
        properties.ValueKind == JsonValueKind.Object && properties.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    // Ammo has no dedicated endpoint on json.tarkov.dev (unlike GraphQL's
    // separate `ammo` query) - verified directly against a live fetch of
    // /regular/items: ballistic data lives inside each item's own
    // "properties" object, tagged propertiesType == "ItemPropertiesAmmo".
    // Filtering the full item catalog by that tag is the only way to get
    // "every ammo round" from this data source.
    public async Task<List<Ammo>> GetAmmoAsync(GameMode mode, CancellationToken ct = default)
    {
        var gameMode = PathFor(mode);
        var itemsJson = await FetchJsonAsync($"{BaseUrl}/{gameMode}/items", ct);
        var translations = await FetchTranslationDictionaryAsync($"{BaseUrl}/{gameMode}/items_en", ct);
        var traderNames = await FetchTraderNamesAsync(gameMode, ct);
        var taskNames = await FetchTaskNamesAsync(gameMode, ct);

        return ParseAmmo(itemsJson, translations, traderNames, taskNames);
    }

    // Internal (not private) so tests can feed captured JSON fixtures directly.
    internal static List<Ammo> ParseAmmo(
        JsonElement itemsRoot,
        IReadOnlyDictionary<string, string> translations,
        IReadOnlyDictionary<string, string> traderNames,
        IReadOnlyDictionary<string, string> taskNames)
    {
        var result = new List<Ammo>();

        if (!itemsRoot.TryGetProperty("data", out var dataElement) ||
            !dataElement.TryGetProperty("items", out var itemsElement))
        {
            return result;
        }

        foreach (var itemProperty in itemsElement.EnumerateObject())
        {
            var dto = itemProperty.Value.Deserialize<JsonAmmoItemDto>(JsonOptions);
            if (dto?.Id is null || dto.Properties?.PropertiesType != "ItemPropertiesAmmo")
            {
                continue;
            }

            var props = dto.Properties;
            var name = dto.Name is not null && translations.TryGetValue(dto.Name, out var translatedName) ? translatedName : dto.Id;
            var shortName = dto.ShortName is not null && translations.TryGetValue(dto.ShortName, out var translatedShortName) ? translatedShortName : name;

            result.Add(new Ammo
            {
                Id = dto.Id,
                Name = name,
                ShortName = shortName,
                Caliber = props.Caliber ?? "Unknown",
                Damage = props.Damage,
                Pellets = Math.Max(1, props.ProjectileCount ?? 1),
                ArmorDamage = props.ArmorDamage,
                PenetrationPower = props.PenetrationPower,
                FragmentationChance = props.FragmentationChance,
                RicochetChance = props.RicochetChance,
                InitialSpeed = props.InitialSpeed,
                AccuracyModifier = props.AccuracyModifier,
                RecoilModifier = props.RecoilModifier,
                Tracer = props.Tracer,
                TraderOffers = BuildBuyOffers(dto.BuyFromTrader, traderNames, taskNames),
            });
        }

        return result;
    }

    private static List<AmmoTraderOffer> BuildBuyOffers(
        List<JsonBuyFromTraderDto>? offers, IReadOnlyDictionary<string, string> traderNames, IReadOnlyDictionary<string, string>? taskNames) =>
        (offers ?? new List<JsonBuyFromTraderDto>())
            .Where(o => o.PriceRub is not null && o.Trader is not null && o.MinTraderLevel is not null)
            .Select(o => new AmmoTraderOffer
            {
                TraderName = traderNames.GetValueOrDefault(o.Trader!, o.Trader!),
                LoyaltyLevel = o.MinTraderLevel!.Value,
                PriceRub = o.PriceRub!.Value,
                RequiredQuestName = o.TaskUnlock is not null ? taskNames?.GetValueOrDefault(o.TaskUnlock) : null,
            })
            .ToList();

    // Every trader barter and hideout craft.
    public async Task<List<ItemTrade>> GetItemTradesAsync(GameMode mode, CancellationToken ct = default)
    {
        var gameMode = PathFor(mode);
        var barters = await FetchJsonAsync($"{BaseUrl}/{gameMode}/barters", ct);
        var crafts = await FetchJsonAsync($"{BaseUrl}/{gameMode}/crafts", ct);
        var hideout = await FetchJsonAsync($"{BaseUrl}/{gameMode}/hideout", ct);
        var hideoutTranslations = await FetchTranslationDictionaryAsync($"{BaseUrl}/{gameMode}/hideout_en", ct);

        return ParseItemTrades(
            barters, crafts, await FetchTraderNamesAsync(gameMode, ct), ParseStationNames(hideout, hideoutTranslations),
            await FetchTaskNamesAsync(gameMode, ct));
    }

    private static Dictionary<string, string> ParseStationNames(JsonElement hideoutRoot, IReadOnlyDictionary<string, string> translations) =>
        hideoutRoot.TryGetProperty("data", out var data)
            ? data.EnumerateObject()
                .Select(p => p.Value.Deserialize<JsonHideoutStationDto>(JsonOptions))
                .Where(s => s?.Id is not null && s.Name is not null)
                .ToDictionary(s => s!.Id!, s => translations.GetValueOrDefault(s!.Name!, s.Name!))
            : new Dictionary<string, string>();

    // Internal (not private) so tests can feed captured JSON fixtures directly.
    internal static List<ItemTrade> ParseItemTrades(
        JsonElement bartersRoot, JsonElement craftsRoot, IReadOnlyDictionary<string, string> traderNames,
        IReadOnlyDictionary<string, string> stationNames, IReadOnlyDictionary<string, string> taskNames)
    {
        static IEnumerable<JsonTradeDto> Read(JsonElement root) =>
            root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array
                ? data.EnumerateArray().Select(t => t.Deserialize<JsonTradeDto>(JsonOptions)).OfType<JsonTradeDto>()
                : Enumerable.Empty<JsonTradeDto>();

        static ItemAmount ToAmount(JsonTradeItemDto item) => new() { ItemId = item.Item!, Count = (int)Math.Ceiling(item.Count) };

        ItemTrade? ToTrade(JsonTradeDto dto, bool isCraft)
        {
            var sourceId = isCraft ? dto.Station : dto.Trader;
            var gives = isCraft ? dto.ProductItem : dto.OfferedItem;
            if (sourceId is null || gives?.Item is null)
            {
                return null;
            }

            return new ItemTrade
            {
                IsCraft = isCraft,
                Source = (isCraft ? stationNames : traderNames).GetValueOrDefault(sourceId, sourceId),
                Level = isCraft ? dto.Level : dto.MinTraderLevel,
                RequiredQuestName = dto.TaskUnlock is not null ? taskNames.GetValueOrDefault(dto.TaskUnlock) : null,
                DurationSeconds = dto.Duration,
                Needs = (dto.RequiredItems ?? new List<JsonTradeItemDto>()).Where(i => i.Item is not null).Select(ToAmount).ToList(),
                Gives = ToAmount(gives),
            };
        }

        return Read(bartersRoot).Select(b => ToTrade(b, isCraft: false))
            .Concat(Read(craftsRoot).Select(c => ToTrade(c, isCraft: true)))
            .OfType<ItemTrade>()
            .ToList();
    }

    // Task translation keys use "<id> name" (lowercase) - same convention
    // GetTasksAsync's own translation pass relies on (see
    // FetchTranslationDictionaryAsync's call site in GetTasksAsync),
    // confirmed again here against a live fetch of tasks_en (a taskUnlock
    // ID resolved to "5a68665c86f774255929b4c7 name" -> a real quest name).
    private async Task<Dictionary<string, string>> FetchTaskNamesAsync(string gameMode, CancellationToken ct)
    {
        var translations = await FetchTranslationDictionaryAsync($"{BaseUrl}/{gameMode}/tasks_en", ct);

        var result = new Dictionary<string, string>();
        foreach (var (key, value) in translations)
        {
            if (key.EndsWith(" name", StringComparison.Ordinal))
            {
                var id = key[..^" name".Length];
                result[id] = value;
            }
        }

        return result;
    }

    public async Task<List<HideoutStation>> GetHideoutStationsAsync(string gameMode = "regular", CancellationToken ct = default)
    {
        var hideoutJson = await FetchJsonAsync($"{BaseUrl}/{gameMode}/hideout", ct);
        var translations = await FetchTranslationDictionaryAsync($"{BaseUrl}/{gameMode}/hideout_en", ct);
        var traderNames = await FetchTraderNamesAsync(gameMode, ct);
        var itemNames = await FetchItemNamesAsync(gameMode, ct);

        return ParseHideoutStations(hideoutJson, translations, traderNames, itemNames);
    }

    // Internal (not private) so tests can feed captured JSON fixtures directly.
    internal static List<HideoutStation> ParseHideoutStations(
        JsonElement hideoutRoot,
        IReadOnlyDictionary<string, string> translations,
        IReadOnlyDictionary<string, string> traderNames,
        IReadOnlyDictionary<string, string> itemNames)
    {
        var result = new List<HideoutStation>();

        if (!hideoutRoot.TryGetProperty("data", out var dataElement))
        {
            return result;
        }

        string Translate(string key) => translations.TryGetValue(key, out var text) ? text : key;

        var stationDtos = new Dictionary<string, JsonHideoutStationDto>();
        foreach (var stationProperty in dataElement.EnumerateObject())
        {
            var dto = stationProperty.Value.Deserialize<JsonHideoutStationDto>(JsonOptions);
            if (dto?.Id is not null)
            {
                stationDtos[dto.Id] = dto;
            }
        }

        // Station-level requirements (e.g. "Workbench needs Security level
        // 2") reference other stations by ID - resolve names using the
        // same batch, now that every station DTO is loaded.
        //
        // Unlike tasks/items/traders (where the translation KEY is built as
        // "<id> <suffix>"), hideout stations' own "name" field already IS
        // the translation key verbatim (e.g. "hideout_area_13_name" ->
        // "Library") - verified against a live fetch. Constructing a key
        // from the ID instead (matching the other endpoints' pattern) looks
        // plausible but silently resolves to nothing, since no such key
        // exists in the translation dictionary.
        string? ResolveStationName(string? stationId) =>
            stationId is not null && stationDtos.TryGetValue(stationId, out var s) && s.Name is not null
                ? Translate(s.Name)
                : null;

        foreach (var dto in stationDtos.Values)
        {
            var station = new HideoutStation
            {
                Id = dto.Id!,
                Name = dto.Name is not null ? Translate(dto.Name) : dto.Id!,
                NormalizedName = dto.NormalizedName ?? string.Empty,
                Levels = (dto.Levels ?? new List<JsonHideoutLevelDto>()).Select(l => new HideoutLevel
                {
                    Level = l.Level,
                    ItemRequirements = (l.ItemRequirements ?? new List<JsonHideoutItemRequirementDto>())
                        .Where(r => r.Item is not null)
                        .Select(r => new HideoutItemRequirement
                        {
                            Item = new Item
                            {
                                Id = r.Item,
                                Name = itemNames.TryGetValue(r.Item!, out var itemName) ? itemName : r.Item!,
                            },
                            Count = r.Count,
                            FoundInRaid = r.Attributes?.FoundInRaid ?? false,
                        }).ToList(),
                    StationRequirements = (l.StationLevelRequirements ?? new List<JsonHideoutStationRequirementDto>())
                        .Select(r => new HideoutStationRequirement
                        {
                            StationId = r.Station,
                            StationName = ResolveStationName(r.Station),
                            Level = r.Level,
                        }).ToList(),
                    TraderRequirements = (l.TraderRequirements ?? new List<JsonHideoutTraderRequirementDto>())
                        .Where(r => r.Trader is not null)
                        .Select(r => new HideoutTraderRequirement
                        {
                            TraderName = traderNames.TryGetValue(r.Trader!, out var traderName) ? traderName : r.Trader!,
                            Level = r.Value,
                        }).ToList(),
                    SkillRequirements = (l.SkillRequirements ?? new List<JsonSkillRequirementDto>())
                        .Where(r => r.Skill is not null)
                        .Select(r => $"{SkillName(r.Skill!)} skill level {r.Level}")
                        .ToList(),
                    BuildSeconds = l.ConstructionTime ?? 0,
                    Bonuses = (l.Bonuses ?? new List<JsonBonusDto>())
                        .Select(b => DescribeBonus(b, Translate, id => itemNames.GetValueOrDefault(id, id)))
                        .OfType<string>().Distinct().ToList(),
                }).ToList(),
            };

            result.Add(station);
        }

        return result;
    }

    // Objective zones reference maps by raw internal ID (e.g.
    // "653e6760052c01c1c805532f"), not normalizedName - resolve via the
    // same /maps endpoint used for extracts.
    private async Task<Dictionary<string, string>> FetchMapNormalizedNamesAsync(string gameMode, CancellationToken ct)
    {
        var mapsJson = await FetchJsonAsync($"{BaseUrl}/{gameMode}/maps", ct);
        return ParseMapNormalizedNames(mapsJson);
    }

    // Where every extract and transit is, by map ID and the name quests use for it.
    internal static Dictionary<(string Map, string Exit), JsonZoneDto> ParseExits(JsonElement mapsRoot)
    {
        var result = new Dictionary<(string Map, string Exit), JsonZoneDto>();
        if (!mapsRoot.TryGetProperty("data", out var data) || !data.TryGetProperty("maps", out var maps))
        {
            return result;
        }

        var names = ParseMapNormalizedNames(mapsRoot);
        foreach (var map in maps.EnumerateObject())
        {
            if (map.Value.TryGetProperty("extracts", out var extracts))
            {
                foreach (var extract in extracts.Deserialize<List<JsonExitDto>>(JsonOptions)!.Where(e => e.Name is not null))
                {
                    result.TryAdd((map.Name, extract.Name!), extract.In(map.Name));
                }
            }
            if (map.Value.TryGetProperty("transits", out var transits))
            {
                // Quests say "WOO_TRANSIT_17" where the map has "WOO_TRANSIT_17_DESC".
                foreach (var transit in transits.Deserialize<List<JsonExitDto>>(JsonOptions)!.Where(t => t.Description is not null))
                {
                    result.TryAdd((map.Name, transit.Description!.Replace("_DESC", string.Empty, StringComparison.Ordinal)), transit.In(map.Name));
                    if (transit.Map is not null && names.TryGetValue(transit.Map, out var target))
                    {
                        result.TryAdd((map.Name, $"to {MapNames.Display(target)}"), transit.In(map.Name));
                    }
                }
            }
        }
        return result;
    }

    // Internal (not private) so tests can feed captured JSON fixtures directly.
    internal static Dictionary<string, string> ParseMapNormalizedNames(JsonElement mapsRoot)
    {
        var result = new Dictionary<string, string>();

        if (!mapsRoot.TryGetProperty("data", out var dataElement) ||
            !dataElement.TryGetProperty("maps", out var mapsElement))
        {
            return result;
        }

        foreach (var mapProperty in mapsElement.EnumerateObject())
        {
            if (mapProperty.Value.TryGetProperty("normalizedName", out var nameElement) &&
                nameElement.ValueKind == JsonValueKind.String)
            {
                var normalizedName = nameElement.GetString()!;
                result[mapProperty.Name] = MapNames.BaseName(normalizedName);
            }
        }

        return result;
    }

    // Extracts live in the /maps endpoint (not maps.json's calibration
    // data, which has no extract info at all) - keyed by map normalizedName
    // so callers can look up "extracts for the current map" directly.
    public async Task<Dictionary<string, List<MapExtract>>> GetExtractsByMapAsync(GameMode mode, CancellationToken ct = default)
    {
        var gameMode = PathFor(mode);
        var mapsJson = await FetchJsonAsync($"{BaseUrl}/{gameMode}/maps", ct);
        var translations = await FetchTranslationDictionaryAsync($"{BaseUrl}/{gameMode}/maps_en", ct);
        var itemNames = await FetchItemNamesAsync(gameMode, ct);

        return ParseExtracts(mapsJson, translations, itemNames, isSeason: mode == GameMode.PvpSeason);
    }

    // Raid length, hazards and bosses, keyed by map normalizedName.
    public async Task<Dictionary<string, MapDetails>> GetMapDetailsAsync(GameMode mode, CancellationToken ct = default)
    {
        var gameMode = PathFor(mode);
        var mapsJson = await FetchJsonAsync($"{BaseUrl}/{gameMode}/maps", ct);
        var translations = await FetchTranslationDictionaryAsync($"{BaseUrl}/{gameMode}/maps_en", ct);

        return ParseMapDetails(
            mapsJson, translations, await FetchItemNamesAsync(gameMode, ct), ParseArmorClasses(await FetchJsonAsync($"{BaseUrl}/{gameMode}/items", ct)));
    }

    // Item ID -> armour class, for armour, plates, rigs, helmets and masks.
    internal static Dictionary<string, int> ParseArmorClasses(JsonElement itemsRoot)
    {
        var classes = new Dictionary<string, int>();
        if (itemsRoot.TryGetProperty("data", out var data) && data.TryGetProperty("items", out var items))
        {
            foreach (var item in items.EnumerateObject())
            {
                if (item.Value.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object &&
                    properties.TryGetProperty("class", out var armorClass) && armorClass.ValueKind == JsonValueKind.Number &&
                    armorClass.TryGetInt32(out var value) && value > 0)
                {
                    classes[item.Name] = value;
                }
            }
        }
        return classes;
    }

    // Where players reported the Goons, by MapNames.BaseName.
    public async Task<List<GoonReport>> GetGoonReportsAsync(GameMode mode, CancellationToken ct = default) =>
        ParseGoonReports(await FetchJsonAsync($"{BaseUrl}/{PathFor(mode)}/maps", ct));

    internal static List<GoonReport> ParseGoonReports(JsonElement mapsRoot)
    {
        var reports = new List<GoonReport>();
        if (!mapsRoot.TryGetProperty("data", out var data) || !data.TryGetProperty("maps", out var maps) || !data.TryGetProperty("goonReports", out var list))
        {
            return reports;
        }

        foreach (var report in list.Deserialize<List<JsonGoonReportDto>>(JsonOptions) ?? new List<JsonGoonReportDto>())
        {
            if (report.Map is not null && maps.TryGetProperty(report.Map, out var map) &&
                map.TryGetProperty("normalizedName", out var name) && name.GetString() is { } normalizedName &&
                long.TryParse(report.Timestamp.ToString(), out var milliseconds))
            {
                reports.Add(new GoonReport
                {
                    Map = MapNames.BaseName(normalizedName),
                    SeenAt = DateTimeOffset.FromUnixTimeMilliseconds(milliseconds).UtcDateTime,
                });
            }
        }
        return reports;
    }

    // Internal (not private) so tests can feed captured JSON fixtures directly.
    internal static Dictionary<string, MapDetails> ParseMapDetails(
        JsonElement mapsRoot, IReadOnlyDictionary<string, string> translations, IReadOnlyDictionary<string, string>? itemNames = null,
        IReadOnlyDictionary<string, int>? armorClasses = null)
    {
        var result = new Dictionary<string, MapDetails>();

        if (!mapsRoot.TryGetProperty("data", out var dataElement) ||
            !dataElement.TryGetProperty("maps", out var mapsElement))
        {
            return result;
        }

        // Some have no translation, or the key itself as one, and an internal
        // name like "tr_woods_eol_01_DESC" means nothing to a player.
        string NameOr(string? key, string fallback) =>
            key is not null && translations.GetValueOrDefault(key) is { Length: > 0 } name && name != key ? name : fallback;

        List<MapPlace> ToPlaces(List<JsonPlaceDto>? places, Func<JsonPlaceDto, string?> nameKey, Func<JsonPlaceDto, string> fallback) =>
            (places ?? new List<JsonPlaceDto>())
                .Where(p => p.Position is not null)
                .Select(p => ToPlace(p.Position!, NameOr(nameKey(p), fallback(p))))
                .ToList();

        string TransitTo(string? mapId) =>
            mapId is not null && mapsElement.TryGetProperty(mapId, out var map) &&
            map.TryGetProperty("normalizedName", out var name) && name.GetString() is { } to
                ? $"Transit to {MapNames.Display(MapNames.BaseName(to))}"
                : "Transit";

        var mobs = dataElement.TryGetProperty("mobs", out var mobsElement)
            ? mobsElement.Deserialize<Dictionary<string, JsonMobDto>>(JsonOptions) ?? new Dictionary<string, JsonMobDto>()
            : new Dictionary<string, JsonMobDto>();

        foreach (var mapProperty in mapsElement.EnumerateObject())
        {
            var dto = mapProperty.Value.Deserialize<JsonMapDto>(JsonOptions);
            if (dto?.NormalizedName is null)
            {
                continue;
            }

            var scavs = (dto.Spawns ?? new List<JsonSpawnDto>())
                .Where(s => s.Position is not null && s.Sides?.Contains("scav") == true && s.Categories?.Contains("bot") == true)
                .ToLookup(s => s.Categories!.Contains("sniper") || s.ZoneName?.Contains("snipe", StringComparison.OrdinalIgnoreCase) == true, s => s.Position!);

            result[dto.NormalizedName] = new MapDetails
            {
                ScavSpawns = ToPoints(scavs[false].ToList()),
                SniperScavs = ToPoints(scavs[true].ToList()),
                AccessItems = dto.AccessKeys ?? new List<string>(),
                Hazards = (dto.Hazards ?? new List<JsonHazardDto>())
                    .Where(h => h.HazardType is not null && h.Outline is { Count: >= 3 })
                    .Select(h => new HazardZone { Type = h.HazardType!, Outline = ToPoints(h.Outline) })
                    .ToList(),
                MortarZones = (dto.Artillery?.Zones ?? new List<JsonHazardDto>())
                    .Where(z => z.Outline is { Count: >= 3 })
                    .Select(z => new HazardZone { Type = "mortar", Outline = ToPoints(z.Outline) })
                    .ToList(),
                Padlocks = ToPoints((dto.Padlocks ?? new List<JsonSpawnDto>()).Select(p => p.Position).OfType<JsonPositionDto>().ToList()),
                Bosses = BuildBosses(dto, translations, mobs, armorClasses ?? new Dictionary<string, int>()),
                Players = dto.Players ?? string.Empty,
                PmcSpawns = PmcSpawns.Group(ToPoints((dto.Spawns ?? new List<JsonSpawnDto>())
                    .Where(s => s.Position is not null && s.Categories?.Contains("player") == true &&
                        s.Sides?.Any(side => side is "pmc" or "all") == true)
                    .Select(s => s.Position!)
                    .ToList())),
                Transits = ToPlaces(dto.Transits, t => t.Description, t => TransitTo(t.Map)),
                Switches = ToPlaces(dto.Switches, s => s.Name, _ => "Switch"),
                BtrStops = (dto.BtrStops ?? new List<JsonBtrStopDto>())
                    .Select(b => new MapPlace { Name = NameOr(b.Name, "BTR stop"), X = b.X, Y = b.Y, Z = b.Z })
                    .ToList(),
                MountedGuns = (dto.StationaryWeapons ?? new List<JsonStationaryWeaponDto>())
                    .Where(w => w.Position is not null)
                    .Select(w => ToPlace(w.Position!, NameOr($"{w.StationaryWeapon} ShortName", "Mounted gun")))
                    .ToList(),
                Locks = (dto.Locks ?? new List<JsonLockDto>())
                    .Where(l => l.Position is not null && l.Key is not null)
                    .Select(l => new LockedDoor
                    {
                        KeyId = l.Key!,
                        KeyName = itemNames?.GetValueOrDefault(l.Key!) ?? "Unknown key",
                        Type = l.LockType ?? "door",
                        NeedsPower = l.NeedsPower,
                        X = l.Position!.X,
                        Y = l.Position.Y,
                        Z = l.Position.Z,
                    })
                    .ToList(),
            };
        }

        return result;
    }

    private static List<MapPoint> ToPoints(List<JsonPositionDto>? positions) =>
        (positions ?? new List<JsonPositionDto>()).Select(p => new MapPoint { X = p.X, Y = p.Y, Z = p.Z }).ToList();

    private static MapPlace ToPlace(JsonPositionDto position, string name) =>
        new() { Name = name, X = position.X, Y = position.Y, Z = position.Z };

    // The list also has the AI PMCs of PvE and the Christmas Santa, who aren't
    // bosses, and guards that come with a boss anyway.
    private static bool IsBoss(string mob) =>
        !mob.StartsWith("pmcUSEC", StringComparison.Ordinal) && !mob.StartsWith("pmcBEAR", StringComparison.Ordinal) &&
        !mob.StartsWith("follower", StringComparison.Ordinal) && mob != "gifter";

    // PvP Season's soldiers come as four kinds that are always on the map
    // together, which would crowd out the real bosses.
    private static string BossName(string mob, IReadOnlyDictionary<string, string> translations) =>
        mob.StartsWith("untar", StringComparison.Ordinal)
            ? "UNTAR soldiers"
            : string.Join(' ', translations.GetValueOrDefault(mob, mob).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
                .Replace("Black Div.", "Black Division", StringComparison.Ordinal);

    // Groups like raiders and rogues have an entry per squad; they become one
    // entry with the best chance of any squad, since adding them up would
    // claim more than the data says.
    private static List<BossSpawn> BuildBosses(
        JsonMapDto map, IReadOnlyDictionary<string, string> translations,
        IReadOnlyDictionary<string, JsonMobDto> mobs, IReadOnlyDictionary<string, int> armorClasses)
    {
        bool IsTriggered(JsonBossDto b) => b.SpawnTrigger is not null || b.SpawnTime >= map.RaidDuration * 60;

        return (map.Bosses ?? new List<JsonBossDto>())
            .Where(b => b.Mob is not null && b.SpawnChance > 0 && IsBoss(b.Mob))
            .GroupBy(b => BossName(b.Mob!, translations))
            .Select(group =>
            {
                // Leave out the triggered ones if there are any that come by themselves.
                var isTriggered = group.All(IsTriggered);
                var spawns = group.Where(b => isTriggered || !IsTriggered(b)).ToList();
                var kinds = spawns.Select(b => mobs.GetValueOrDefault(b.Mob!)).OfType<JsonMobDto>().Distinct().ToList();
                return new BossSpawn
                {
                    Name = group.Key,
                    Chance = spawns.Max(b => b.SpawnChance),
                    IsTriggered = isTriggered,
                    FromMinutes = isTriggered ? 0 : Math.Max(0, spawns.Min(b => b.SpawnTime)) / 60,
                    Locations = spawns
                        .SelectMany(b => (b.SpawnLocations ?? new List<JsonBossLocationDto>())
                            .Where(l => l.SpawnKey is not null && l.Positions is { Count: > 0 })
                            .Select(l => new BossLocation
                            {
                                Zone = l.SpawnKey!,
                                Chance = b.SpawnChance * l.Chance,
                                Positions = ToPoints(l.Positions),
                            }))
                        .GroupBy(l => l.Zone)
                        .Select(zone => zone.MaxBy(l => l.Chance)!)
                        .ToList(),
                    Health = kinds.Select(k => k.HealthOf(null)).DefaultIfEmpty().Max(),
                    HeadHealth = kinds.Select(k => k.HealthOf("Head")).DefaultIfEmpty().Max(),
                    ChestHealth = kinds.Select(k => k.HealthOf("Chest")).DefaultIfEmpty().Max(),
                    BodyArmor = ArmorClassesOf(kinds, armorClasses, "Front_plate", "ArmorVest", "TacticalVest"),
                    HeadArmor = ArmorClassesOf(kinds, armorClasses, "Headwear", "FaceCover"),
                    Guards = BuildGuards(spawns, translations),
                    MobIds = group.Select(b => b.Mob!).Concat(spawns.SelectMany(b => b.Escorts ?? new()).Select(e => e.Mob).OfType<string>()).Distinct().ToList(),
                    PictureLink = kinds.Select(k => k.Picture).FirstOrDefault(p => p is not null),
                    Loot = kinds.SelectMany(k => k.Items ?? new List<JsonMobLootDto>())
                        .Where(i => i.Id is not null && i.Attributes?.Prevalence >= 1)
                        .GroupBy(i => i.Id!)
                        .ToDictionary(g => g.Key, g => g.Max(i => i.Attributes!.Prevalence)),
                    Gear = GearOf(spawns, translations, mobs),
                };
            })
            .OrderByDescending(b => b.Chance)
            .ThenBy(b => b.Name, StringComparer.Ordinal)
            .ToList();
    }

    // The data has about 15 sets of gear for each. A class that's in fewer
    // than one in ten is left out: it says little about the next one.
    private static List<int> ArmorClassesOf(List<JsonMobDto> kinds, IReadOnlyDictionary<string, int> armorClasses, params string[] slots)
    {
        var seen = kinds.SelectMany(k => k.Equipment ?? new List<JsonMobItemDto>())
            .Where(e => e.Item is not null && slots.Contains(e.Attributes?.Slot) && armorClasses.ContainsKey(e.Item))
            .ToList();

        // What a vest does depends on the plate in it.
        if (seen.Exists(e => e.Attributes!.Slot == "Front_plate"))
        {
            seen.RemoveAll(e => e.Attributes!.Slot != "Front_plate");
        }
        return seen.GroupBy(e => armorClasses[e.Item!]).Where(g => g.Count() * 10 >= seen.Count).Select(g => g.Key).Order().ToList();
    }

    private static readonly string[] WornSlots =
    {
        "Headwear", "FaceCover", "Eyewear", "Earpiece", "ArmorVest", "TacticalVest", "Backpack",
        "FirstPrimaryWeapon", "SecondPrimaryWeapon", "Holster", "Scabbard",
    };

    // Only what's in at least a third of the sets: there are too few of them
    // to give a real chance.
    private static Dictionary<string, string> GearOf(
        List<JsonBossDto> spawns, IReadOnlyDictionary<string, string> translations, IReadOnlyDictionary<string, JsonMobDto> mobs)
    {
        var gear = new Dictionary<string, string>();
        foreach (var mob in spawns.Select(b => b.Mob!).Concat(spawns.SelectMany(b => b.Escorts ?? new()).Select(e => e.Mob).OfType<string>()).Distinct())
        {
            var worn = (mobs.GetValueOrDefault(mob)?.Equipment ?? new List<JsonMobItemDto>())
                .Where(e => e.Item is not null && WornSlots.Contains(e.Attributes?.Slot))
                .ToList();

            // The sets follow each other without anything in between, but each
            // has a slot only once.
            var sets = worn.GroupBy(e => e.Attributes!.Slot).Select(g => g.Count()).DefaultIfEmpty().Max();
            foreach (var item in worn.GroupBy(e => e.Item!).Where(g => g.Count() * 3 >= sets))
            {
                gear.TryAdd(item.Key, BossName(mob, translations).Split(" (")[0]);
            }
        }
        return gear;
    }

    private static List<BossGuards> BuildGuards(List<JsonBossDto> spawns, IReadOnlyDictionary<string, string> translations)
    {
        // "Glukhar Guard (Scout)" and "Glukhar Guard (Assault)" together.
        string Name(string mob) => BossName(mob, translations).Split(" (")[0];

        var perSpawn = spawns.Select(s => (s.Escorts ?? new List<JsonEscortDto>())
                .Where(e => e.Mob is not null && e.Amount is { Count: > 0 })
                .GroupBy(e => Name(e.Mob!))
                .ToDictionary(g => g.Key, g => (Min: g.Sum(e => e.Amount!.Min(a => a.Count)), Max: g.Sum(e => e.Amount!.Max(a => a.Count)))))
            .ToList();
        return perSpawn.SelectMany(s => s.Keys).Distinct()
            .Select(name => new BossGuards
            {
                Name = name,
                Min = perSpawn.Min(s => s.GetValueOrDefault(name).Min),
                Max = perSpawn.Max(s => s.GetValueOrDefault(name).Max),
            })
            .Where(g => g.Max > 0)
            .ToList();
    }

    // Loot container spawn points live in the same /maps endpoint as
    // extracts, plus a separate top-level container-type catalog
    // (data.lootContainers, keyed by container id) that gives each
    // container instance its display name/normalizedName - a "safe"
    // spawn point only carries the container id, not its type info.
    public async Task<Dictionary<string, List<LootContainerSpawn>>> GetLootContainersByMapAsync(
        string gameMode = "regular", CancellationToken ct = default)
    {
        var mapsJson = await FetchJsonAsync($"{BaseUrl}/{gameMode}/maps", ct);
        var translations = await FetchTranslationDictionaryAsync($"{BaseUrl}/{gameMode}/maps_en", ct);

        return ParseLootContainers(mapsJson, translations);
    }

    // Internal (not private) so tests can feed captured JSON fixtures directly.
    internal static Dictionary<string, List<LootContainerSpawn>> ParseLootContainers(
        JsonElement mapsRoot, IReadOnlyDictionary<string, string> translations)
    {
        var result = new Dictionary<string, List<LootContainerSpawn>>();

        if (!mapsRoot.TryGetProperty("data", out var dataElement))
        {
            return result;
        }

        var containerTypes = new Dictionary<string, JsonLootContainerTypeDto>();
        if (dataElement.TryGetProperty("lootContainers", out var containerTypesElement))
        {
            foreach (var property in containerTypesElement.EnumerateObject())
            {
                var typeDto = property.Value.Deserialize<JsonLootContainerTypeDto>(JsonOptions);
                if (typeDto is not null)
                {
                    containerTypes[property.Name] = typeDto;
                }
            }
        }

        if (!dataElement.TryGetProperty("maps", out var mapsElement))
        {
            return result;
        }

        string Translate(string key) => translations.TryGetValue(key, out var text) ? text : key;

        foreach (var mapProperty in mapsElement.EnumerateObject())
        {
            var dto = mapProperty.Value.Deserialize<JsonMapDto>(JsonOptions);
            if (dto?.NormalizedName is null)
            {
                continue;
            }

            var spawns = (dto.LootContainers ?? new List<JsonLootContainerPositionDto>())
                .Where(c => c.Position is not null && c.LootContainer is not null)
                .Select(c =>
                {
                    var containerId = c.LootContainer!;
                    var typeDto = containerTypes.GetValueOrDefault(containerId);
                    var normalizedName = typeDto?.NormalizedName ?? containerId;

                    // Fall back to normalizedName (e.g. "safe"), not the raw
                    // translation key (e.g. "<id> Name") - unlike extracts,
                    // which have no better fallback than their raw name,
                    // container types always have a normalizedName available.
                    var name = typeDto?.Name is not null && translations.ContainsKey(typeDto.Name)
                        ? Translate(typeDto.Name)
                        : normalizedName;

                    return new LootContainerSpawn
                    {
                        ContainerNormalizedName = normalizedName,
                        ContainerName = name,
                        X = c.Position!.X,
                        Y = c.Position.Y,
                        Z = c.Position.Z,
                    };
                })
                .ToList();

            result[dto.NormalizedName] = spawns;
        }

        return result;
    }

    public async Task<Dictionary<string, List<LooseLootSpot>>> GetLooseLootByMapAsync(CancellationToken ct = default) =>
        ParseLooseLoot(await FetchJsonAsync($"{BaseUrl}/regular/maps", ct));

    internal static Dictionary<string, List<LooseLootSpot>> ParseLooseLoot(JsonElement mapsRoot)
    {
        if (!mapsRoot.TryGetProperty("data", out var dataElement) || !dataElement.TryGetProperty("maps", out var mapsElement))
        {
            return new Dictionary<string, List<LooseLootSpot>>();
        }

        return mapsElement.EnumerateObject()
            .Select(m => m.Value.Deserialize<JsonMapDto>(JsonOptions))
            .Where(m => m?.NormalizedName is not null)
            .ToDictionary(m => m!.NormalizedName!, m => (m!.LooseLoot ?? new List<JsonLooseLootDto>())
                .Where(s => s.Position is not null && s.Items is { Count: > 0 })
                .Select(s => new LooseLootSpot { X = s.Position!.X, Y = s.Position.Y, Z = s.Position.Z, ItemIds = s.Items!.Distinct().ToList() })
                .ToList());
    }

    // Internal (not private) so tests can feed captured JSON fixtures directly.
    internal static Dictionary<string, List<MapExtract>> ParseExtracts(
        JsonElement mapsRoot, IReadOnlyDictionary<string, string> translations, IReadOnlyDictionary<string, string>? itemNames = null,
        bool isSeason = false)
    {
        var result = new Dictionary<string, List<MapExtract>>();

        if (!mapsRoot.TryGetProperty("data", out var dataElement) ||
            !dataElement.TryGetProperty("maps", out var mapsElement))
        {
            return result;
        }

        string Translate(string key) => translations.TryGetValue(key, out var text) ? text : key;

        var maps = mapsElement.EnumerateObject()
            .Select(m => m.Value.Deserialize<JsonMapDto>(JsonOptions))
            .Where(m => m?.NormalizedName is not null)
            .Select(m => m!)
            .ToList();
        foreach (var dto in maps)
        {
            var all = (dto.Extracts ?? new List<JsonExtractDto>()).Where(e => e.Position is not null).ToList();
            var extracts = all
                .Where(e => !IsOtherModesCar(e, all) && !IsFromAnotherMap(e, dto, maps))
                .Select(e => new MapExtract
                {
                    Id = e.Id ?? string.Empty,
                    Name = e.Name is not null ? Translate(e.Name) : string.Empty,
                    Faction = e.Faction ?? "shared",
                    IsHeldByUn = isSeason && e.Name is not null && Translate(e.Name).StartsWith("UN ", StringComparison.Ordinal),
                    PaidWith = KeepList.CurrencyName(e.TransferItem?.Item),
                    RequiredItemName = e.TransferItem?.Item is { } itemId && !KeepList.IsCurrency(itemId)
                        ? itemNames?.GetValueOrDefault(itemId) ?? "a special item"
                        : null,
                    X = e.Position!.X,
                    Y = e.Position.Y,
                    Z = e.Position.Z,
                })
                .ToList();

            result[dto.NormalizedName!] = extracts;
        }

        return result;
    }

    // Every car is listed twice in every mode: as usual, and as the UN's
    // ("..._UN"), which is PvP Season's. Only the one that's used has a price.
    private static bool IsOtherModesCar(JsonExtractDto extract, List<JsonExtractDto> all)
    {
        const string un = "_UN";
        var twin = extract.Name is not { } name ? null
            : name.EndsWith(un, StringComparison.Ordinal) ? name[..^un.Length]
            : name + un;
        return extract.TransferItem is null && all.Exists(e => e.Name == twin && e.TransferItem is not null);
    }

    // Ground Zero's list has a few of Woods' and Streets', far outside the map.
    private static bool IsFromAnotherMap(JsonExtractDto extract, JsonMapDto map, List<JsonMapDto> maps) =>
        MapNames.BaseName(map.NormalizedName!) == "ground-zero" &&
        maps.Exists(m => MapNames.BaseName(m.NormalizedName!) != "ground-zero" && (m.Extracts ?? new List<JsonExtractDto>()).Exists(e =>
            e.Name == extract.Name && e.Position is { } p && Math.Abs(p.X - extract.Position!.X) + Math.Abs(p.Z - extract.Position.Z) < 30));

    // Internal (not private) so tests can feed captured JSON fixtures directly.
    internal static List<QuestTask> ParseTasks(
        JsonElement tasksRoot,
        IReadOnlyDictionary<string, string> translations,
        IReadOnlyDictionary<string, string> traderNames,
        IReadOnlyDictionary<string, string> itemNames,
        IReadOnlyDictionary<string, string>? mapNames = null,
        IReadOnlyDictionary<string, string>? shortNames = null,
        IReadOnlyDictionary<(string Map, string Exit), JsonZoneDto>? exits = null)
    {
        mapNames ??= new Dictionary<string, string>();
        var result = new List<QuestTask>();

        if (!tasksRoot.TryGetProperty("data", out var dataElement) ||
            !dataElement.TryGetProperty("tasks", out var tasksElement))
        {
            return result;
        }

        string Translate(string key) => translations.TryGetValue(key, out var text) ? text : key;
        string TraderName(string id) => traderNames.TryGetValue(id, out var name) ? name : id;
        string ItemName(string id) => itemNames.TryGetValue(id, out var name) ? name : id;
        string ShortName(string id) => shortNames is not null && shortNames.TryGetValue(id, out var name) ? name : ItemName(id);
        Item ToItem(string id) => new() { Id = id, Name = ItemName(id) };

        foreach (var taskProperty in tasksElement.EnumerateObject())
        {
            var dto = taskProperty.Value.Deserialize<JsonTaskDto>(JsonOptions);
            if (dto is null)
            {
                continue;
            }

            var task = new QuestTask
            {
                Id = dto.Id,
                Name = Translate($"{dto.Id} name"),
                Trader = new Trader
                {
                    Id = dto.Trader,
                    Name = dto.Trader is not null ? TraderName(dto.Trader) : string.Empty,
                },
                Map = BuildTaskMap(dto.Map, mapNames),
                MinPlayerLevel = dto.MinPlayerLevel,
                WikiLink = dto.WikiLink,
                PictureLink = dto.TaskImageLink,
                KappaRequired = dto.KappaRequired,
                CanRestart = dto.Restartable,
                FailsIf = DescribeFailConditions(dto, id => Translate($"{id} name"), ItemName),
                HoursUntilOpen = (int)Math.Round((dto.AvailableDelaySecondsMin ?? 0) / 3600),
                TaskRequirements = (dto.TaskRequirements ?? new List<JsonTaskRequirementDto>()).Select(r =>
                    new TaskStatusRequirement
                    {
                        Task = new TaskRef { Id = r.Task },
                        Status = r.Status ?? new List<string>(),
                    }).ToList(),
                TraderRequirements = (dto.TraderRequirements ?? new List<JsonTaskTraderRequirementDto>())
                    .Where(r => r.RequirementType == "level" && r.Trader is not null)
                    .Select(r => new TaskTraderRequirement { TraderName = TraderName(r.Trader!), Level = (int)r.Value })
                    .ToList(),
                // "dialogue" just means the trader offers it in conversation.
                HasHiddenRequirement =
                    (dto.OtherRequirements ?? new List<JsonTaskOtherRequirementDto>()).Any(r => r.Type != "dialogue") ||
                    (dto.TraderRequirements ?? new List<JsonTaskTraderRequirementDto>()).Any(r => r.RequirementType != "level"),
                FactionName = dto.FactionName,
                Objectives = (dto.Objectives ?? new List<JsonObjectiveDto>()).Select(o => new TaskObjective
                {
                    Id = o.Id,
                    Type = o.Type ?? string.Empty,
                    Description = o.Description is not null ? Translate(o.Description) : string.Empty,
                    Optional = o.Optional,
                    Count = o.Count,
                    FoundInRaid = o.FoundInRaid,
                    Items = (o.Items ?? o.UseAny ?? new List<string>()).Select(ToItem).ToList(),
                    RequiredKeys = (o.RequiredKeys ?? new List<List<string>>()).Select(k => k.Select(ToItem).ToList()).ToList(),
                    MarkerItem = o.MarkerItem is not null ? ToItem(o.MarkerItem) : null,
                    Maps = (o.Maps ?? new List<string>()).Select(id => BuildTaskMap(id, mapNames)).OfType<GameMap>()
                        .DistinctBy(m => m.NormalizedName).ToList(),
                    Zones = BuildZones(o, mapNames, exits, TransitTarget(o.Description is not null ? Translate(o.Description) : string.Empty)),
                    TargetIds = o.TargetNames ?? new List<string>(),
                    Parts = (o.Item is not null && o.Type == "buildWeapon" ? new[] { o.Item } : Array.Empty<string>())
                        .Concat(o.ContainsAll ?? new List<string>()).Select(ToItem).ToList(),
                    Limits = o.Type == "buildWeapon" ? LimitsOf(o) : null,
                    Conditions = DescribeConditions(o, ItemName, ShortName),
                }).ToList(),
                Experience = dto.Experience,
                Rewards = DescribeRewards(dto.FinishRewards, TraderName, ItemName),
                StartRewards = DescribeRewards(dto.StartRewards, TraderName, ItemName),
            };

            result.Add(task);
        }

        return result;
    }

    private static List<string> DescribeRewards(JsonRewardsDto? rewards, Func<string, string> traderName, Func<string, string> itemName)
    {
        static string Number(double value, string format) => value.ToString(format, System.Globalization.CultureInfo.InvariantCulture);

        var lines = new List<string>();
        if (rewards is null)
        {
            return lines;
        }

        lines.AddRange((rewards.Items ?? new()).Where(i => i.Item is not null)
            .Select(i => KeepList.CurrencyName(i.Item) is { } currency
                ? $"{Number(i.Count, "N0")} {currency}"
                : $"{Number(i.Count, "N0")}x {itemName(i.Item!)}"));
        lines.AddRange((rewards.TraderStanding ?? new()).Where(s => s.Trader is not null && s.Standing != 0)
            .Select(s => $"{Number(s.Standing, "+0.##;-0.##")} standing with {traderName(s.Trader!)}"));
        lines.AddRange((rewards.SkillLevelReward ?? new()).Where(s => s.Skill is not null)
            .Select(s => $"+{Number(s.Level, "0.##")} {s.Skill} skill"));
        lines.AddRange((rewards.TraderUnlock ?? new()).Select(t => $"Unlocks {traderName(t)}"));
        lines.AddRange((rewards.OfferUnlock ?? new()).Where(o => o.Item is not null && o.Trader is not null)
            .Select(o => $"Lets you buy {itemName(o.Item!)} from {traderName(o.Trader!)} (level {o.Level})"));
        lines.AddRange((rewards.CraftUnlock ?? new()).Where(c => c.Item is not null)
            .Select(c => $"Lets you craft {itemName(c.Item!)}"));
        return lines;
    }

    // Resolves a task's top-level map ID (e.g. "653e6760052c01c1c805532f")
    // to a GameMap, or null for maps that apply to any/no specific map
    // (raw "map" field absent - some tasks genuinely aren't tied to one
    // map). No separate maps_en translation fetch for the display name -
    // title-casing the already-available normalizedName ("ground-zero" ->
    // "Ground Zero") avoids adding another network round-trip just for
    // this one column, and produces the same reasonable display text.
    private static GameMap? BuildTaskMap(string? mapId, IReadOnlyDictionary<string, string> mapNames)
    {
        if (mapId is null || !mapNames.TryGetValue(mapId, out var normalizedName))
        {
            return null;
        }

        return new GameMap
        {
            Id = mapId,
            NormalizedName = normalizedName,
            Name = MapNames.Display(normalizedName),
        };
    }

    // Combines two distinct position sources into one unified Zones list:
    // "zones" (a single fixed spot) and, for findQuestItem objectives only,
    // "possibleLocations" (multiple candidate spawn points, since the
    // actual item spawns randomly at one of several places each raid -
    // verified: only findQuestItem uses this field, 113 objectives across
    // the full dataset). Both represent "where might this objective be",
    // so callers that just want "candidate positions for this objective"
    // don't need to know which underlying field they came from.
    // "Use the transit from Customs to Factory (In one raid)" is "to Factory".
    private static string? TransitTarget(string description) =>
        TransitPattern.Match(description) is { Success: true } match ? match.Groups[1].Value : null;

    private static readonly System.Text.RegularExpressions.Regex TransitPattern = new(@"^Use the transit from .+ (to .+?)(?: \(|$)");

    private static List<ObjectiveZone> BuildZones(
        JsonObjectiveDto o, IReadOnlyDictionary<string, string> mapNames, IReadOnlyDictionary<(string Map, string Exit), JsonZoneDto>? exits,
        string? transitTarget)
    {
        // A step about leaving through a certain extract only has its name,
        // and one about a transit sometimes only its description.
        var exit = (o.ExitName ?? transitTarget) is not { } name || exits is null ? Array.Empty<JsonZoneDto>()
            : (o.Maps ?? new List<string>()).Select(m => exits.GetValueOrDefault((m, name))).OfType<JsonZoneDto>();
        var zones = (o.Zones ?? new List<JsonZoneDto>()).Concat(exit)
            .Where(z => z.Position is not null && z.Map is not null)
            .Select(z => new ObjectiveZone
            {
                MapNormalizedName = mapNames.TryGetValue(z.Map!, out var mapName) ? mapName : null,
                X = z.Position!.X,
                Y = z.Position.Y,
                Z = z.Position.Z,
                Outline = (z.Outline ?? new List<JsonPositionDto>()).Select(p => new MapPoint { X = p.X, Y = p.Y, Z = p.Z }).ToList(),
                Top = z.Top,
                Bottom = z.Bottom,
            });

        var possibleLocations = (o.PossibleLocations ?? new List<JsonPossibleLocationDto>())
            .Where(pl => pl.Map is not null)
            .SelectMany(pl => (pl.Positions ?? new List<JsonPositionDto>())
                .Select(pos => new ObjectiveZone
                {
                    MapNormalizedName = mapNames.TryGetValue(pl.Map!, out var mapName) ? mapName : null,
                    X = pos.X,
                    Y = pos.Y,
                    Z = pos.Z,
                }));

        // Raw data sometimes repeats the exact same zone entry verbatim
        // (verified: real "Work Smarter" objective data has the same
        // Customs position listed twice) - dedupe so clustering/centroid
        // math isn't skewed by a duplicate weighting one position higher
        // than a genuinely distinct one.
        return zones.Concat(possibleLocations)
            .Where(z => z.MapNormalizedName is not null)
            .DistinctBy(z => (z.MapNormalizedName, z.X, z.Z))
            .ToList();
    }

    private async Task<Dictionary<string, string>> FetchTraderNamesAsync(string gameMode, CancellationToken ct)
    {
        var tradersJson = await FetchJsonAsync($"{BaseUrl}/{gameMode}/traders", ct);
        var translations = await FetchTranslationDictionaryAsync($"{BaseUrl}/{gameMode}/traders_en", ct);

        var result = new Dictionary<string, string>();
        if (!tradersJson.TryGetProperty("data", out var dataElement))
        {
            return result;
        }

        foreach (var traderProperty in dataElement.EnumerateObject())
        {
            var id = traderProperty.Name;
            var nicknameKey = $"{id} Nickname";
            result[id] = translations.TryGetValue(nicknameKey, out var name) ? name : id;
        }

        return result;
    }

    private async Task<Dictionary<string, string>> FetchItemNamesAsync(string gameMode, CancellationToken ct, string suffix = " Name")
    {
        var translations = await FetchTranslationDictionaryAsync($"{BaseUrl}/{gameMode}/items_en", ct);

        // Item translation keys use "<id> Name" (capital N) - verified
        // against a live fetch. This differs from tasks' "<id> name"
        // (lowercase) - the suffix casing is not a uniform convention
        // across endpoints and must not be assumed.
        var result = new Dictionary<string, string>();
        foreach (var (key, value) in translations)
        {
            if (key.EndsWith(suffix, StringComparison.Ordinal))
            {
                var id = key[..^suffix.Length];
                result[id] = value;
            }
        }

        return result;
    }

    private Task<JsonElement> FetchJsonAsync(string url, CancellationToken ct)
    {
        if (!_canShare)
        {
            return DownloadJsonAsync(url, ct);
        }

        Task<JsonElement> download;
        lock (_shared)
        {
            if (!_shared.TryGetValue(url, out download!) || download.IsFaulted || download.IsCanceled)
            {
                // Not tied to ct: someone else may be waiting for it too.
                _shared[url] = download = DownloadJsonAsync(url, CancellationToken.None);
                _ = ForgetLaterAsync(url, download);
            }
        }

        return download.WaitAsync(ct);
    }

    private async Task ForgetLaterAsync(string url, Task<JsonElement> download)
    {
        try
        {
            await download.ConfigureAwait(false);
            await Task.Delay(ShareFor).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Whoever asked for it gets the error.
        }

        lock (_shared)
        {
            if (_shared.GetValueOrDefault(url) == download)
            {
                _shared.Remove(url);
            }
        }
    }

    private async Task<JsonElement> DownloadJsonAsync(string url, CancellationToken ct)
    {
        using var response = await _http.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: ct);
    }

    private async Task<Dictionary<string, string>> FetchTranslationDictionaryAsync(string url, CancellationToken ct)
    {
        var root = await FetchJsonAsync(url, ct);
        return ParseTranslationDictionary(root);
    }

    internal static Dictionary<string, string> ParseTranslationDictionary(JsonElement root)
    {
        var result = new Dictionary<string, string>();
        if (!root.TryGetProperty("data", out var dataElement))
        {
            return result;
        }

        foreach (var property in dataElement.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.String)
            {
                result[property.Name] = property.Value.GetString() ?? property.Name;
            }
        }

        return result;
    }

    private class JsonTaskDto
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("trader")]
        public string? Trader { get; set; }

        [JsonPropertyName("wikiLink")]
        public string? WikiLink { get; set; }

        [JsonPropertyName("minPlayerLevel")]
        public int? MinPlayerLevel { get; set; }

        [JsonPropertyName("taskRequirements")]
        public List<JsonTaskRequirementDto>? TaskRequirements { get; set; }

        [JsonPropertyName("objectives")]
        public List<JsonObjectiveDto>? Objectives { get; set; }

        [JsonPropertyName("traderRequirements")]
        public List<JsonTaskTraderRequirementDto>? TraderRequirements { get; set; }

        [JsonPropertyName("otherRequirements")]
        public List<JsonTaskOtherRequirementDto>? OtherRequirements { get; set; }

        [JsonPropertyName("factionName")]
        public string? FactionName { get; set; }

        // Raw map ID (e.g. "653e6760052c01c1c805532f"), not a normalizedName
        // or nested object - same raw-ID shape as objective zones' "map"
        // field, resolved via the same mapNames lookup. Real bug: this
        // property didn't exist at all until now, so System.Text.Json
        // silently dropped the raw JSON's "map" field on every task and
        // QuestTask.Map was never populated - the quest grid's Map column
        // showed "Any map" (its null-fallback text) for every single quest
        // regardless of the real data.
        [JsonPropertyName("map")]
        public string? Map { get; set; }

        [JsonPropertyName("experience")]
        public int Experience { get; set; }

        [JsonPropertyName("finishRewards")]
        public JsonRewardsDto? FinishRewards { get; set; }

        [JsonPropertyName("startRewards")]
        public JsonRewardsDto? StartRewards { get; set; }

        [JsonPropertyName("taskImageLink")]
        public string? TaskImageLink { get; set; }

        [JsonPropertyName("kappaRequired")]
        public bool? KappaRequired { get; set; }

        [JsonPropertyName("restartable")]
        public bool Restartable { get; set; }

        [JsonPropertyName("availableDelaySecondsMin")]
        public double? AvailableDelaySecondsMin { get; set; }

        [JsonPropertyName("failConditions")]
        public List<JsonFailConditionDto>? FailConditions { get; set; }
    }

    private class JsonRewardsDto
    {
        [JsonPropertyName("items")]
        public List<JsonTradeItemDto>? Items { get; set; }

        [JsonPropertyName("traderStanding")]
        public List<JsonStandingDto>? TraderStanding { get; set; }

        [JsonPropertyName("skillLevelReward")]
        public List<JsonSkillRewardDto>? SkillLevelReward { get; set; }

        [JsonPropertyName("traderUnlock")]
        public List<string>? TraderUnlock { get; set; }

        [JsonPropertyName("offerUnlock")]
        public List<JsonUnlockDto>? OfferUnlock { get; set; }

        [JsonPropertyName("craftUnlock")]
        public List<JsonUnlockDto>? CraftUnlock { get; set; }
    }

    private class JsonStandingDto
    {
        [JsonPropertyName("trader")]
        public string? Trader { get; set; }

        [JsonPropertyName("standing")]
        public double Standing { get; set; }
    }

    private class JsonSkillRewardDto
    {
        [JsonPropertyName("skill")]
        public string? Skill { get; set; }

        [JsonPropertyName("level")]
        public double Level { get; set; }
    }

    private class JsonUnlockDto
    {
        [JsonPropertyName("item")]
        public string? Item { get; set; }

        [JsonPropertyName("trader")]
        public string? Trader { get; set; }

        [JsonPropertyName("level")]
        public int Level { get; set; }
    }

    private class JsonTradeItemDto
    {
        [JsonPropertyName("item")]
        public string? Item { get; set; }

        [JsonPropertyName("count")]
        public double Count { get; set; }
    }

    // Barters and crafts have the same shape apart from a few names.
    private class JsonTradeDto
    {
        [JsonPropertyName("trader")]
        public string? Trader { get; set; }

        [JsonPropertyName("minTraderLevel")]
        public int MinTraderLevel { get; set; }

        [JsonPropertyName("station")]
        public string? Station { get; set; }

        [JsonPropertyName("level")]
        public int Level { get; set; }

        [JsonPropertyName("duration")]
        public int Duration { get; set; }

        [JsonPropertyName("taskUnlock")]
        public string? TaskUnlock { get; set; }

        [JsonPropertyName("requiredItems")]
        public List<JsonTradeItemDto>? RequiredItems { get; set; }

        [JsonPropertyName("offeredItem")]
        public JsonTradeItemDto? OfferedItem { get; set; }

        [JsonPropertyName("productItem")]
        public JsonTradeItemDto? ProductItem { get; set; }
    }

    private class JsonTaskRequirementDto
    {
        [JsonPropertyName("task")]
        public string? Task { get; set; }

        [JsonPropertyName("status")]
        public List<string>? Status { get; set; }
    }

    private class JsonTaskOtherRequirementDto
    {
        [JsonPropertyName("type")]
        public string? Type { get; set; }
    }

    private class JsonTaskTraderRequirementDto
    {
        [JsonPropertyName("trader")]
        public string? Trader { get; set; }

        // "level" is a loyalty level; other types (e.g. reputation) can have
        // fractional values.
        [JsonPropertyName("requirementType")]
        public string? RequirementType { get; set; }

        [JsonPropertyName("value")]
        public double Value { get; set; }
    }

    private class JsonObjectiveDto
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("type")]
        public string? Type { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("optional")]
        public bool Optional { get; set; }

        [JsonPropertyName("count")]
        public int? Count { get; set; }

        [JsonPropertyName("foundInRaid")]
        public bool? FoundInRaid { get; set; }

        [JsonPropertyName("items")]
        public List<string>? Items { get; set; }

        // The game's own name for the extract or transit to use.
        [JsonPropertyName("exitName")]
        public string? ExitName { get; set; }

        [JsonPropertyName("targetNames")]
        public List<string>? TargetNames { get; set; }

        // For "useItem" objectives, instead of items.
        [JsonPropertyName("useAny")]
        public List<string>? UseAny { get; set; }

        [JsonPropertyName("zones")]
        public List<JsonZoneDto>? Zones { get; set; }

        // Raw map IDs, like the task's own "map".
        [JsonPropertyName("maps")]
        public List<string>? Maps { get; set; }

        [JsonPropertyName("requiredKeys")]
        public List<List<string>>? RequiredKeys { get; set; }

        [JsonPropertyName("markerItem")]
        public string? MarkerItem { get; set; }

        [JsonPropertyName("possibleLocations")]
        public List<JsonPossibleLocationDto>? PossibleLocations { get; set; }

        [JsonPropertyName("usingWeapon")]
        public List<string>? UsingWeapon { get; set; }

        [JsonPropertyName("usingWeaponMods")]
        public List<List<string>>? UsingWeaponMods { get; set; }

        // The rest is for "buildWeapon" objectives.
        [JsonPropertyName("item")]
        public string? Item { get; set; }

        [JsonPropertyName("containsAll")]
        public List<string>? ContainsAll { get; set; }

        [JsonPropertyName("containsCategory")]
        public List<string>? ContainsCategory { get; set; }

        [JsonPropertyName("buildAttributes")]
        public JsonBuildDto? BuildAttributes { get; set; }
    }

    private class JsonPossibleLocationDto
    {
        [JsonPropertyName("map")]
        public string? Map { get; set; }

        [JsonPropertyName("positions")]
        public List<JsonPositionDto>? Positions { get; set; }
    }

    private class JsonExitDto : JsonZoneDto
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        // A transit's own "map" is where it goes.
        public JsonZoneDto In(string map) => new() { Map = map, Position = Position, Outline = Outline, Top = Top, Bottom = Bottom };
    }

    internal class JsonZoneDto
    {
        [JsonPropertyName("map")]
        public string? Map { get; set; }

        [JsonPropertyName("position")]
        public JsonPositionDto? Position { get; set; }

        [JsonPropertyName("outline")]
        public List<JsonPositionDto>? Outline { get; set; }

        [JsonPropertyName("top")]
        public float Top { get; set; }

        [JsonPropertyName("bottom")]
        public float Bottom { get; set; }
    }

    private class JsonMapDto
    {
        [JsonPropertyName("normalizedName")]
        public string? NormalizedName { get; set; }

        [JsonPropertyName("extracts")]
        public List<JsonExtractDto>? Extracts { get; set; }

        [JsonPropertyName("lootContainers")]
        public List<JsonLootContainerPositionDto>? LootContainers { get; set; }

        [JsonPropertyName("lootLoose")]
        public List<JsonLooseLootDto>? LooseLoot { get; set; }

        [JsonPropertyName("raidDuration")]
        public int RaidDuration { get; set; }

        [JsonPropertyName("hazards")]
        public List<JsonHazardDto>? Hazards { get; set; }

        [JsonPropertyName("artillery")]
        public JsonArtilleryDto? Artillery { get; set; }

        [JsonPropertyName("padlocks")]
        public List<JsonSpawnDto>? Padlocks { get; set; }

        [JsonPropertyName("bosses")]
        public List<JsonBossDto>? Bosses { get; set; }

        [JsonPropertyName("players")]
        public string? Players { get; set; }

        [JsonPropertyName("spawns")]
        public List<JsonSpawnDto>? Spawns { get; set; }

        [JsonPropertyName("accessKeys")]
        public List<string>? AccessKeys { get; set; }

        [JsonPropertyName("transits")]
        public List<JsonPlaceDto>? Transits { get; set; }

        [JsonPropertyName("switches")]
        public List<JsonPlaceDto>? Switches { get; set; }

        [JsonPropertyName("locks")]
        public List<JsonLockDto>? Locks { get; set; }

        [JsonPropertyName("stationaryWeapons")]
        public List<JsonStationaryWeaponDto>? StationaryWeapons { get; set; }

        [JsonPropertyName("btrStops")]
        public List<JsonBtrStopDto>? BtrStops { get; set; }
    }

    // A transit (named by its description) or a switch.
    private class JsonPlaceDto
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        // Where a transit goes.
        [JsonPropertyName("map")]
        public string? Map { get; set; }

        [JsonPropertyName("position")]
        public JsonPositionDto? Position { get; set; }
    }

    private class JsonLockDto
    {
        [JsonPropertyName("lockType")]
        public string? LockType { get; set; }

        [JsonPropertyName("key")]
        public string? Key { get; set; }

        [JsonPropertyName("needsPower")]
        public bool NeedsPower { get; set; }

        [JsonPropertyName("position")]
        public JsonPositionDto? Position { get; set; }
    }

    private class JsonStationaryWeaponDto
    {
        [JsonPropertyName("stationaryWeapon")]
        public string? StationaryWeapon { get; set; }

        [JsonPropertyName("position")]
        public JsonPositionDto? Position { get; set; }
    }

    private class JsonBtrStopDto
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("x")]
        public float X { get; set; }

        [JsonPropertyName("y")]
        public float Y { get; set; }

        [JsonPropertyName("z")]
        public float Z { get; set; }
    }

    private class JsonSpawnDto
    {
        [JsonPropertyName("position")]
        public JsonPositionDto? Position { get; set; }

        // "pmc", "scav" or "all".
        [JsonPropertyName("sides")]
        public List<string>? Sides { get; set; }

        // "player" is for real players; the rest is for bots.
        [JsonPropertyName("categories")]
        public List<string>? Categories { get; set; }

        // Few of the places for sniper Scavs have a category that says so.
        [JsonPropertyName("zoneName")]
        public string? ZoneName { get; set; }
    }

    private class JsonArtilleryDto
    {
        [JsonPropertyName("zones")]
        public List<JsonHazardDto>? Zones { get; set; }
    }

    private class JsonHazardDto
    {
        [JsonPropertyName("hazardType")]
        public string? HazardType { get; set; }

        [JsonPropertyName("outline")]
        public List<JsonPositionDto>? Outline { get; set; }
    }

    private class JsonBossDto
    {
        [JsonPropertyName("mob")]
        public string? Mob { get; set; }

        [JsonPropertyName("spawnChance")]
        public double SpawnChance { get; set; }

        // Seconds into the raid. -1 is from the start; 9999 means some event
        // brings it in.
        [JsonPropertyName("spawnTime")]
        public int SpawnTime { get; set; }

        [JsonPropertyName("spawnTrigger")]
        public string? SpawnTrigger { get; set; }

        [JsonPropertyName("spawnLocations")]
        public List<JsonBossLocationDto>? SpawnLocations { get; set; }

        [JsonPropertyName("escorts")]
        public List<JsonEscortDto>? Escorts { get; set; }
    }

    private class JsonEscortDto
    {
        [JsonPropertyName("mob")]
        public string? Mob { get; set; }

        // How many there can be.
        [JsonPropertyName("amount")]
        public List<JsonEscortAmountDto>? Amount { get; set; }
    }

    private class JsonEscortAmountDto
    {
        [JsonPropertyName("count")]
        public int Count { get; set; }
    }

    private class JsonMobDto
    {
        [JsonPropertyName("imagePortraitLink")]
        public string? Picture { get; set; }

        [JsonPropertyName("health")]
        public List<JsonMobHealthDto>? Health { get; set; }

        [JsonPropertyName("equipment")]
        public List<JsonMobItemDto>? Equipment { get; set; }

        [JsonPropertyName("items")]
        public List<JsonMobLootDto>? Items { get; set; }

        // Null for the whole body.
        public int HealthOf(string? part) => (int)(Health ?? new List<JsonMobHealthDto>()).Where(h => part is null || h.Id == part).Sum(h => h.Max);
    }

    private class JsonMobLootDto
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("attributes")]
        public JsonMobLootAttributesDto? Attributes { get; set; }
    }

    private class JsonMobLootAttributesDto
    {
        // Percent.
        [JsonPropertyName("prevalence")]
        public double Prevalence { get; set; }
    }

    private class JsonMobHealthDto
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("max")]
        public double Max { get; set; }
    }

    private class JsonMobItemDto
    {
        [JsonPropertyName("item")]
        public string? Item { get; set; }

        [JsonPropertyName("attributes")]
        public JsonMobItemAttributesDto? Attributes { get; set; }
    }

    private class JsonMobItemAttributesDto
    {
        [JsonPropertyName("slot")]
        public string? Slot { get; set; }
    }

    private class JsonGoonReportDto
    {
        [JsonPropertyName("map")]
        public string? Map { get; set; }

        // Milliseconds since 1970, as text.
        [JsonPropertyName("timestamp")]
        public JsonElement Timestamp { get; set; }
    }

    private class JsonBossLocationDto
    {
        [JsonPropertyName("spawnKey")]
        public string? SpawnKey { get; set; }

        [JsonPropertyName("chance")]
        public double Chance { get; set; }

        [JsonPropertyName("positions")]
        public List<JsonPositionDto>? Positions { get; set; }
    }

    private class JsonLootContainerPositionDto
    {
        // References an entry in the separate top-level lootContainers
        // catalog (container TYPE info) by id - a spawn point itself only
        // carries which container id occupies it, not its name/type.
        [JsonPropertyName("lootContainer")]
        public string? LootContainer { get; set; }

        [JsonPropertyName("position")]
        public JsonPositionDto? Position { get; set; }
    }

    private class JsonLooseLootDto
    {
        [JsonPropertyName("position")]
        public JsonPositionDto? Position { get; set; }

        [JsonPropertyName("items")]
        public List<string>? Items { get; set; }
    }

    private class JsonLootContainerTypeDto
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        // Literal translation key (e.g. "578f87a3245977356274f2cb Name"),
        // same "<id> Name" pattern as items - resolved via maps_en.
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("normalizedName")]
        public string? NormalizedName { get; set; }
    }

    private class JsonTransferItemDto
    {
        [JsonPropertyName("item")]
        public string? Item { get; set; }
    }

    private class JsonExtractDto
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("faction")]
        public string? Faction { get; set; }

        [JsonPropertyName("transferItem")]
        public JsonTransferItemDto? TransferItem { get; set; }

        [JsonPropertyName("position")]
        public JsonPositionDto? Position { get; set; }
    }

    internal class JsonPositionDto
    {
        [JsonPropertyName("x")]
        public float X { get; set; }

        [JsonPropertyName("y")]
        public float Y { get; set; }

        [JsonPropertyName("z")]
        public float Z { get; set; }
    }

    private class JsonHideoutStationDto
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        // The literal translation KEY (e.g. "hideout_area_13_name"), not
        // display text and not an ID-derived lookup key like other endpoints.
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("normalizedName")]
        public string? NormalizedName { get; set; }

        [JsonPropertyName("levels")]
        public List<JsonHideoutLevelDto>? Levels { get; set; }
    }

    private class JsonHideoutLevelDto
    {
        [JsonPropertyName("level")]
        public int Level { get; set; }

        [JsonPropertyName("itemRequirements")]
        public List<JsonHideoutItemRequirementDto>? ItemRequirements { get; set; }

        [JsonPropertyName("stationLevelRequirements")]
        public List<JsonHideoutStationRequirementDto>? StationLevelRequirements { get; set; }

        [JsonPropertyName("traderRequirements")]
        public List<JsonHideoutTraderRequirementDto>? TraderRequirements { get; set; }

        [JsonPropertyName("skillRequirements")]
        public List<JsonSkillRequirementDto>? SkillRequirements { get; set; }

        // Seconds.
        [JsonPropertyName("constructionTime")]
        public int? ConstructionTime { get; set; }

        [JsonPropertyName("bonuses")]
        public List<JsonBonusDto>? Bonuses { get; set; }
    }

    private class JsonHideoutItemRequirementDto
    {
        [JsonPropertyName("item")]
        public string? Item { get; set; }

        [JsonPropertyName("count")]
        public int Count { get; set; }

        [JsonPropertyName("attributes")]
        public JsonHideoutItemAttributesDto? Attributes { get; set; }
    }

    private class JsonHideoutItemAttributesDto
    {
        [JsonPropertyName("foundInRaid")]
        public bool? FoundInRaid { get; set; }
    }

    private class JsonHideoutStationRequirementDto
    {
        [JsonPropertyName("station")]
        public string? Station { get; set; }

        [JsonPropertyName("level")]
        public int Level { get; set; }
    }

    private class JsonHideoutTraderRequirementDto
    {
        [JsonPropertyName("trader")]
        public string? Trader { get; set; }

        // "value" is the level threshold for requirementType="level"
        // (verified against real data: {"requirementType":"level",
        // "compareMethod":">=","value":2,"trader":"..."}).
        [JsonPropertyName("value")]
        public int Value { get; set; }
    }

    private class JsonItemDto
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        // Literal translation key (e.g. "<id> Name"), resolved via items_en -
        // same pattern as tasks/hideout, "<id> Name" casing verified live.
        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("shortName")]
        public string? ShortName { get; set; }

        [JsonPropertyName("wikiLink")]
        public string? WikiLink { get; set; }

        [JsonPropertyName("types")]
        public List<string>? Types { get; set; }

        [JsonPropertyName("changeLast48hPercent")]
        public double? ChangeLast48hPercent { get; set; }

        [JsonPropertyName("buyFromTrader")]
        public List<JsonBuyFromTraderDto>? BuyFromTrader { get; set; }

        [JsonPropertyName("avg24hPrice")]
        public int? Avg24hPrice { get; set; }

        [JsonPropertyName("basePrice")]
        public double BasePrice { get; set; }

        [JsonPropertyName("weight")]
        public double Weight { get; set; }

        // Different for every kind of item.
        [JsonPropertyName("properties")]
        public JsonElement Properties { get; set; }

        [JsonPropertyName("width")]
        public int Width { get; set; }

        [JsonPropertyName("height")]
        public int Height { get; set; }

        [JsonPropertyName("stackMaxSize")]
        public int StackMaxSize { get; set; }

        [JsonPropertyName("minLevelForFlea")]
        public int? MinLevelForFlea { get; set; }

        [JsonPropertyName("sellToTrader")]
        public List<JsonSellToTraderDto>? SellToTrader { get; set; }
    }

    private class JsonFleaMarketDto
    {
        // Empty means any.
        [JsonPropertyName("allowedCurrencies")]
        public List<string>? AllowedCurrencies { get; set; }

        [JsonPropertyName("minPlayerLevel")]
        public int MinPlayerLevel { get; set; }

        [JsonPropertyName("sellOfferFeeRate")]
        public double SellOfferFeeRate { get; set; }

        [JsonPropertyName("sellRequirementFeeRate")]
        public double SellRequirementFeeRate { get; set; }
    }

    private class JsonSellToTraderDto
    {
        [JsonPropertyName("trader")]
        public string? Trader { get; set; }

        // Pre-converted to RUB regardless of the offer's real currency
        // (some traders pay in USD/EUR) - using this instead of "price"
        // avoids needing a currency conversion step to compare offers.
        [JsonPropertyName("priceRUB")]
        public int? PriceRub { get; set; }
    }

    // Separate from JsonItemDto - ammo needs BUY offers (buyFromTrader),
    // not sell offers, plus the ballistic properties block. Fields verified
    // against a real live fetch of https://json.tarkov.dev/regular/items
    // (a 5.56x45mm M855 entry): damage/armorDamage/penetrationPower are
    // duplicated both flattened on the item root AND nested under
    // "properties" - read from properties, since that's guaranteed to only
    // be present on genuine ammo items (propertiesType ==
    // "ItemPropertiesAmmo"), unlike the flattened root fields which could
    // coincidentally collide with another item type's own same-named field.
    private class JsonAmmoItemDto
    {
        [JsonPropertyName("id")]
        public string? Id { get; set; }

        [JsonPropertyName("name")]
        public string? Name { get; set; }

        [JsonPropertyName("shortName")]
        public string? ShortName { get; set; }

        [JsonPropertyName("properties")]
        public JsonAmmoPropertiesDto? Properties { get; set; }

        [JsonPropertyName("buyFromTrader")]
        public List<JsonBuyFromTraderDto>? BuyFromTrader { get; set; }
    }

    private class JsonAmmoPropertiesDto
    {
        [JsonPropertyName("propertiesType")]
        public string? PropertiesType { get; set; }

        [JsonPropertyName("caliber")]
        public string? Caliber { get; set; }

        [JsonPropertyName("damage")]
        public int Damage { get; set; }

        [JsonPropertyName("projectileCount")]
        public int? ProjectileCount { get; set; }

        [JsonPropertyName("armorDamage")]
        public int ArmorDamage { get; set; }

        [JsonPropertyName("penetrationPower")]
        public int PenetrationPower { get; set; }

        [JsonPropertyName("fragmentationChance")]
        public double FragmentationChance { get; set; }

        [JsonPropertyName("ricochetChance")]
        public double RicochetChance { get; set; }

        [JsonPropertyName("initialSpeed")]
        public double InitialSpeed { get; set; }

        [JsonPropertyName("accuracyModifier")]
        public double? AccuracyModifier { get; set; }

        [JsonPropertyName("recoilModifier")]
        public double? RecoilModifier { get; set; }

        [JsonPropertyName("tracer")]
        public bool Tracer { get; set; }
    }

    private class JsonBuyFromTraderDto
    {
        [JsonPropertyName("trader")]
        public string? Trader { get; set; }

        // Pre-converted to RUB regardless of the offer's real currency -
        // same rationale as JsonSellToTraderDto.PriceRub.
        [JsonPropertyName("priceRUB")]
        public int? PriceRub { get; set; }

        [JsonPropertyName("minTraderLevel")]
        public int? MinTraderLevel { get; set; }

        // Bare task ID string, not a nested object - verified against a
        // real live fetch (e.g. "taskUnlock": "5a68665c86f774255929b4c7"),
        // resolved against tasks_en separately, same pattern as
        // trader/item ID references elsewhere in this file.
        [JsonPropertyName("taskUnlock")]
        public string? TaskUnlock { get; set; }
    }
}
