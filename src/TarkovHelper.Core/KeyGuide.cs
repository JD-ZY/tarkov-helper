using TarkovHelper.Core.Maps;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core;

public class KeyInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }

    // Map (base name) -> how many doors it opens there.
    public Dictionary<string, int> Doors { get; } = new();

    // Unfinished quests that need it, active ones first.
    public List<string> Quests { get; } = new();
    public bool IsNeededForActiveQuest { get; set; }
    public ItemDetails? Item { get; set; }
}

// "What does this key open, and do I need it?" for every key that opens
// something or that a quest asks for.
public static class KeyGuide
{
    public static List<KeyInfo> Build(
        IReadOnlyDictionary<string, MapDetails> maps,
        IEnumerable<QuestTask> tasks,
        IReadOnlyDictionary<string, ItemDetails> items,
        PlayerCharacter character)
    {
        var keys = new Dictionary<string, KeyInfo>();

        KeyInfo Get(string id, string name)
        {
            if (!keys.TryGetValue(id, out var key))
            {
                keys[id] = key = new KeyInfo { Id = id, Name = name, Item = items.GetValueOrDefault(id) };
            }
            return key;
        }

        // Variants of a map (night, high level) have the same doors, so the
        // one with the most is the whole list.
        foreach (var variants in maps.GroupBy(m => MapNames.BaseName(m.Key)))
        {
            foreach (var doors in variants.SelectMany(v => v.Value.Locks.GroupBy(l => l.KeyId)).GroupBy(g => g.Key))
            {
                Get(doors.Key, doors.First().First().KeyName).Doors[variants.Key] = doors.Max(g => g.Count());
            }
        }

        foreach (var task in tasks
            .Where(t => !t.IsComplete && QuestAvailability.IsForFaction(t, character))
            .OrderByDescending(t => t.IsActive).ThenBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
        {
            foreach (var item in KeepList.RequiredKeys(task).SelectMany(k => k).Where(i => i.Id is not null).DistinctBy(i => i.Id))
            {
                var key = Get(item.Id!, item.Name);
                key.Quests.Add(task.Name);
                key.IsNeededForActiveQuest |= task.IsActive;
            }
        }

        return keys.Values.OrderBy(k => k.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }
}
