namespace TarkovHelper.Core;

// Tarkov sometimes gives a quest a new ID. Until tarkov.dev has it too, the
// quest can't be found by the ID in the logs, and it looks as if the player
// never accepted it. Progress is always saved under the old one.
public static class QuestIds
{
    // To add one: the app counts accepted quests it doesn't know. The logs say
    // when it was accepted and from which trader (the message's "uid"), which
    // can be matched with the game's own task list.
    private static readonly Dictionary<string, string> NewToOld = new()
    {
        // Burning Rubber, since the season of December 2026.
        ["6b2bad7af652d77d0f1ee8e0"] = "657315e270bb0b8dba00cc48",
    };

    public static string Known(string id) => NewToOld.GetValueOrDefault(id, id);
}
