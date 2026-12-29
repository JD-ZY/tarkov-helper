using System.Text.Json;
using TarkovHelper.Core.JsonFallback;
using TarkovHelper.Core.Models;

namespace TarkovHelper.Core.Tests;

// Cut down from the real tasks file.
public class QuestNotesTests
{
    private static QuestTask Parse(string task) => JsonTarkovDevClient.ParseTasks(
        JsonSerializer.Deserialize<JsonElement>("""{"data":{"tasks":{"q1":""" + task + "}}}"),
        new Dictionary<string, string> { ["q1 name"] = "Big Customer", ["q2 name"] = "Chemical - Part 4" },
        new Dictionary<string, string>(),
        new Dictionary<string, string> { ["hk"] = "HK 416A5 5.56x45 assault rifle", ["peq"] = "L3Harris LA-5B/PEQ", ["cat"] = "Silencer", ["svd"] = "Dragunov SVDS" },
        shortNames: new Dictionary<string, string> { ["hk"] = "HK 416A5", ["svd"] = "SVDS", ["svd2"] = "SVDS" }).Single();

    [Fact]
    public void WeaponBuild_ListsOnlyWhatIsAskedFor()
    {
        var task = Parse("""
            {"id":"q1","objectives":[{"id":"o","type":"buildWeapon","item":"hk","containsAll":["peq"],"containsCategory":["cat"],
             "buildAttributes":{"ergonomics":{"value":50,"compareMethod":">="},"recoil":{"value":310,"compareMethod":"<="},
             "weight":{"value":3.8,"compareMethod":"<="},"accuracy":{"value":0,"compareMethod":">="}}}]}
            """);

        Assert.Equal(new[]
        {
            "Ergonomics: 50 or more",
            "Recoil: 310 or less",
            "Weight: 3.8 kg or less",
            "With any suppressor",
        }, task.Objectives[0].Conditions);
        Assert.Equal(new[] { "hk", "peq" }, task.Objectives[0].Parts.Select(p => p.Id));
        var limits = task.Objectives[0].Limits!;
        Assert.Equal((50d, 310d, 3.8), (limits.MinErgonomics, limits.MaxRecoil, limits.MaxWeightKg));
        Assert.Equal((null, null), (limits.MinMagazine, limits.MaxWidth));
        Assert.Equal(new[] { "peq" }, limits.Parts);
    }

    [Fact]
    public void Weapons_AreListedOnce_AndOnlyWhenThereIsAChoice()
    {
        var task = Parse("""
            {"id":"q1","objectives":[{"id":"a","type":"shoot","usingWeapon":["svd","hk","svd2"],"usingWeaponMods":[["peq"]]},
                                     {"id":"b","type":"shoot","usingWeapon":["svd"],"usingWeaponMods":[[]]}]}
            """);

        Assert.Equal(new[] { "These count: HK 416A5, SVDS", "With this on the weapon: L3Harris LA-5B/PEQ" }, task.Objectives[0].Conditions);
        Assert.Empty(task.Objectives[1].Conditions);
    }

    [Fact]
    public void FailConditions_AreInWords()
    {
        var task = Parse("""
            {"id":"q1","restartable":true,"kappaRequired":true,"availableDelaySecondsMin":36000,"taskImageLink":"https://assets.tarkov.dev/q1.webp",
             "failConditions":[{"type":"taskStatus","task":"q2","status":["complete"]},{"type":"extract"},
                {"type":"shoot","shotType":"hit","targetNames":["bossBoar","bossKolontay"]},
                {"type":"shoot","shotType":"kill","targetNames":["somebodyNew"]},{"type":"new"}]}
            """);

        Assert.Equal(new[]
        {
            "You finish Chemical - Part 4",
            "You die, leave the raid early or run out of time",
            "You hit Kaban or Kollontay",
            "You kill someone the quest tells you to leave alone",
        }, task.FailsIf);
        Assert.True(task.CanRestart);
        Assert.True(task.KappaRequired);
        Assert.Equal(10, task.HoursUntilOpen);
        Assert.Equal("https://assets.tarkov.dev/q1.webp", task.PictureLink);
    }
}
