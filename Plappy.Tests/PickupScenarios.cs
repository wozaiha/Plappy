using System.Text.Json;
using Plappy.Library;
using Plappy.Sync;
using static Plappy.Tests.Support;

namespace Plappy.Tests;

/// <summary>Mods laid out like real ones the scan once missed or got wrong.</summary>
internal static class PickupScenarios
{
    private static readonly PeopleHint Two = new(true, 2), Three = new(true, 3);

    private static ModData Named(string name, string files, params string[] groups) => ModData.Read(name, JsonDocument.Parse($$"""
        { "FileVersion": 4, "Name": "{{name}}", "DefaultData": { "Files": { {{files}} } }, "Groups": [ {{string.Join(", ", groups)}} ] }
        """).RootElement)!;

    private static string Group(string name, params string[] options) => $$"""{ "Name": "{{name}}", "Type": "Single", "Options": [ {{string.Join(", ", options)}} ] }""";

    private static string Option(string name, params string[] files) => $$"""{ "Name": "{{name}}", "Files": { {{string.Join(", ", files)}} } }""";

    /// <summary>Animations as "Top=dance01 + Bottom=dance02(dance02,dance03)", one per line.</summary>
    private static string Said(IEnumerable<PairAnimation> found) => string.Join("; ", found.Select(animation => string.Join(" + ", animation.Roles.Select(role =>
        $"{role.Name}={Short(role.Key)}{(role.Variants.Count > 1 ? $"({string.Join(',', role.Variants.Select(Short))})" : "")}"))));

    private static string Short(string key) => key[(key.LastIndexOf('/') + 1)..];

    public static void Folders()
    {
        Same(new PeopleHint(true, 2), PeopleHint.Of("Animations/Sex/2P/Hug", PeopleHint.Default), "a folder for two");
        Same(new PeopleHint(true, 3), PeopleHint.Of("Animations/2P/3p extras/Hug", PeopleHint.Default), "the innermost folder counts");
        Same(new PeopleHint(false, 0), PeopleHint.Of("Animations/Sex/1P/Hug", PeopleHint.Default), "one person");
        Same(null, PeopleHint.Of("Animations/Idles/Hug 2P", PeopleHint.Default), "the mod's own name is no folder");
        Same(null, PeopleHint.Of("Animations/12P/X2P/Hug", PeopleHint.Default), "only as a word");
        Same(null, PeopleHint.Of("Hug", PeopleHint.Default), "no folder");
        Same(null, PeopleHint.Of(null, PeopleHint.Default), "a mod Penumbra doesn't know");
        Same(null, PeopleHint.Of("Sex/2P/Hug", ""), "folders turned off");
        Same(new PeopleHint(true, 0), PeopleHint.Of("Poses/Couples (new)/Hug", "#P, Couples"), "a folder of the user's own, without a number");
        Same(new PeopleHint(true, 4), PeopleHint.Of("Poses/Group of 4/Hug", "Couples, Group of #"), "or with one");

        var dance = Named("Hips", $"{Pap("emote/dance01", "a.pap")}, {Pap("emote/dance02", "b.pap")}");
        Check(RoleGuess.Find(dance) is [{ Paired: false, Roles.Count: 1 }, { Paired: false, Roles.Count: 1 }], "a solo dance on two emotes stays under the others");
        Same("Role 1=dance01 + Role 2=dance02", Said(RoleGuess.Find(dance, Two)), "in a folder for two it is one for two");
        Check(RoleGuess.Find(Named("Front hug", Pap("emote/pose01_loop", "1.pap")), new PeopleHint(false, 0)) is [{ Paired: false }], "a folder for one counts more than the name");
        var dad = Named("[K] Be Home Soon, Dad! (GSit 2 & 3)", $"{Pap("emote/j_pose02_loop", "a.pap")}, {Pap("emote/j_pose03_loop", "b.pap")}");
        Same("Role 1=j_pose02 + Role 2=j_pose03", Said(RoleGuess.Find(dad, Two)), "a name that says nothing");
        Check(RoleGuess.Find(dad).TrueForAll(animation => !animation.Paired), "and without the folder no pair");
    }

    public static void OneEmote()
    {
        var mod = Named("[B] Couple Cuddle", $"{Pap("emote/pose06_loop", "m.pap")}, {Pap("emote/pose06_loop", "m.pap", "c0701")}, {Pap("emote/pose06_loop", "f.pap", "c0201")}, {Pap("emote/pose06_loop", "f.pap", "c0801")}");
        var found = RoleGuess.Find(mod, Two);
        Same("Male=pose06 + Female=pose06", Said(found), "a clip for men and one for women are two people");
        Check(found[0].Roles is [{ Female: false }, { Female: true }], "each held to its own");
        foreach (var race in new[] { "c0101", "c0801" })
            Same(@"C:\M\m.pap, C:\M\f.pap", string.Join(", ", found[0].Roles.Select(role => OptionPick.Files(mod, @"C:\M", role, Race.Of(race)!, null, null)?.Main)), $"whoever plays it, {race}");
        Same(1, RoleGuess.Find(mod, Two, _ => "same").Single().Roles.Count, "the same clip under two names is one role");
        Same(1, RoleGuess.Find(Named("Couple Cuddle Top", $"{Pap("emote/pose06_loop", "m.pap")}, {Pap("emote/pose06_loop", "f.pap", "c0201")}"), Two).Single().Roles.Count, "one side by its name has a clip per body");

        // One role: a clip for Roegadyn, one for every other race.
        foreach (var (name, key) in new[] { ("[N] Roe Riding [CheerOn]", "emote_sp/sp10"), ("[N] Roe Riding Loop [CheerJump]", "emote_sp/sp12") })
        {
            mod = Named(name, $"{Pap(key, "all.pap")}, {Pap(key, "roe.pap", "c0901")}");
            found = RoleGuess.Find(mod, Two);
            Check(found is [{ Paired: true, Roles: [{ Female: null }] }], $"{name}: a clip per race is one role");
            Same(@"C:\M\roe.pap", OptionPick.Files(mod, @"C:\M", found[0].Roles[0], Race.Of("c0901")!, null, null)?.Main, $"{name}: a Roegadyn's own");
            foreach (var race in new[] { "c0101", "c0701", "c0801", "c0201" })
                Same(@"C:\M\all.pap", OptionPick.Files(mod, @"C:\M", found[0].Roles[0], Race.Of(race)!, null, null)?.Main, $"{name}: {race} gets the other");
        }

        Same("Partner F=j_pose01 + Partner M=j_pose01", Said(RoleGuess.Find(Named("Dinner", "", Group("Actors", Option("F", Pap("emote/j_pose01_loop", "f.pap")), Option("M", Pap("emote/j_pose01_loop", "m.pap")))), Two)), "actors by sex as before");
    }

    public static void EmotesPerPerson()
    {
        var treat = Named("Cuckold Treat 3 [Sweat, Hum, Gsit1]", "",
            Group("Dominant Animation Toggle", Option("Hum", Pap("emote/loop_emot19", "a.pap")), Option("Sweat", Pap("emote/loop_emot17", "b.pap"))),
            Group("Submissive Pose Toggle", Option("On", Pap("emote/j_pose01_loop", "c.pap"), Pap("emote/j_pose01_loop", "d.pap", "c0801"))));
        Same("Bottom=j_pose01 + Top=loop_emot17(loop_emot17,loop_emot19)", Said(RoleGuess.Find(treat, Two)), "one with variants");

        // The same motion on several emotes: what tells the files apart is what is in them.
        var amazon = Named("[C]Amazon Pose 1(MaleXFemale)", $"{Pap("emote/loop_emot11", "m.pap")}, {Pap("emote/loop_emot08", "f1.pap", "c0201")}, {Pap("emote/dance03", "f2.pap", "c0201")}");
        Same("Female=dance03(dance03,loop_emot08) + Male=loop_emot11", Said(RoleGuess.Find(amazon, Two, file => file[..1])), "one motion on two emotes is one role");
        var same = RoleGuess.Find(Named("[I] Cuddle", $"{Pap("emote/loop_emot07", "a.pap")}, {Pap("emote/loop_emot08", "b.pap")}, {Pap("emote/loop_emot09", "c.pap")}"), Two).Single();
        Check(same.Roles.Count == 2 && same.Roles.TrueForAll(role => role is { KeyByHand: true, Variants.Count: 3 }) && same.Roles[0].Key != same.Roles[1].Key, "three emotes for two, nobody knows whose: each may take any, and starts with another");
    }

    public static void Packs()
    {
        string Pose(string name, string key) => Group(name, Option($"[Top] {name}", Pap(key, "t.pap")), Option($"[Bottom] {name}", Pap(key, "b.pap")));
        var pack = RoleGuess.Find(Named("[N] Bored Pack V1", "", Pose("Standing Arms Held Back", "emote/loop_emot30"), Pose("Another Doggy Style", "emote_sp/sp60"), Pose("Bondage Pose", "emote/loop_emot26"), Pose("Orgasm", "emote/loop_emot24")), Two);
        Same(4, pack.Count, "an animation per emote");
        Check(pack.TrueForAll(animation => animation.Roles is [{ Name: "Top" }, { Name: "Bottom" }] && animation.Roles[0].Key == animation.Roles[1].Key), "with its own top and bottom, also where a place is in the name");
        Same(4, pack.Select(animation => animation.Id).Distinct().Count(), "and an id each");
        Same(4, pack.Select(animation => animation.Name).Distinct().Count(), "and a name each");

        var cuddles = RoleGuess.Find(Named("[P] Chair/Couch Cuddles", "",
            Group("Chair Cuddles Animation", Option("Hugger", Pap("emote/s_pose01_loop", "1.pap")), Option("Hugged", Pap("emote/s_pose04_loop", "4.pap"))),
            Group("Couch Cuddles Animation", Option("Hugger", Pap("emote/s_pose02_loop", "2.pap")), Option("Hugged", Pap("emote/s_pose03_loop", "3.pap")))), Two);
        Same("Hugger=s_pose01 + Hugged=s_pose04; Hugger=s_pose02 + Hugged=s_pose03", Said(cuddles), "a group with both of them is an animation");

        string[] Sits(string file) => [Pap("emote/s_pose01_loop", file + "1.pap"), Pap("emote/s_pose02_loop", file + "2.pap"), Pap("emote/s_pose03_loop", file + "3.pap")];
        Same("Giving=s_pose01 + Receiving=s_pose01; Giving=s_pose02 + Receiving=s_pose02; Giving=s_pose03 + Receiving=s_pose03",
            Said(RoleGuess.Find(Named("Seated Idle", "", Group("Giving", Option("Miqo F", Sits("g"))), Group("Receiving", Option("Standard M", Sits("r")))), Two)), "a group per role that both have every pose");
        var kitties = RoleGuess.Find(Named("Kitties", "", Group("I am a SMALL Kitty:", Option("Hugging a LARGE kitty", Sits("a")), Option("Hugging a SMALL kitty", Sits("b")))), Two);
        Check(kitties is [{ Roles: [{ KeyByHand: true, Variants.Count: 3 }, { KeyByHand: true, Variants.Count: 3 }] }], "options that hold every pose are bodies, not roles");
    }

    public static void ThreePeople()
    {
        var mod = Named("[K] Threesome (Animation)", $"{Pap("emote/dance_elezen", "a.pap")}, {Pap("emote/dance_female", "c.pap")}, {Pap("emote/dance_male", "d.pap")}",
            Group("Middle Actor", Option("Female", Pap("emote/dance_female", "c.pap")), Option("Male/Fem Elezen/FemRoe", Pap("emote/dance_female", "e.pap"))),
            Group("Top Actor", Option("Alternative", Pap("emote/dance_elezen", "f.pap"))));
        Same("Middle=dance_female + Top=dance_elezen + Role 3=dance_male", Said(RoleGuess.Find(mod, Three)), "whoever has no choice is there too");
        Same(3, RoleGuess.Find(mod).Single().Roles.Count, "also without a folder");
    }

    public static void TwoMods()
    {
        string Match(params ModData[] mods)
        {
            var found = mods.SelectMany(mod => RoleGuess.Find(mod, Two)).ToList();
            RoleGuess.Match(found);
            return Said(found.Where(animation => animation.Paired));
        }

        var back = Named("[K] Pet The Kitty (Back) (Squats)", Pap("emote/loop_emot10", "a.pap"),
            Group("Back Actor", Option("Female", Pap("emote/loop_emot10", "b.pap")), Option("Male", Pap("emote/loop_emot10", "c.pap"))));
        Same("Back=loop_emot10", Said(RoleGuess.Find(back, Two)), "a role's group with a version per sex is one role");
        Same("Front=loop_emot09 + Back=loop_emot10", Match(back, Named("[K] PetTheKitty (Front) (Situps)", Pap("emote/loop_emot09", "a.pap"))), "front and back, one name with spaces");
        Same("Female=loop_emot20 + Male=loop_emot20", Match(Named("[N] Good Kitten v1.1 [Female][Confirm]", Pap("emote/loop_emot20", "f.pap", "c0201")), Named("[N] Good Kitten v1.1 [Male][Confirm]", Pap("emote/loop_emot20", "m.pap"))),
            "a sex as the side");
        Same("Top=bed_liedown + Sub=l_pose01", Match(Named("[I] Trib Sub Bottom (For Females)", Pap("emote/l_pose01_loop", "b.pap", "c0201")), Named("[I] Trib Top Dom (For Females)", Pap("emote/bed_liedown_loop", "t.pap", "c0201"))),
            "two words for one side");
        Same("Loop emot09=loop_emot09; Loop emot10=loop_emot10", Match(Named("[K] Kitty Top", Pap("emote/loop_emot09", "a.pap")), Named("[K] Kitty Top Bottom", Pap("emote/loop_emot10", "b.pap"))), "both sides in a name are none");

        var walks = new[] { Named("[J] Walk Female", Pap("emote/pose01_loop", "f.pap", "c0201")), Named("[J] Walk Male", Pap("emote/pose01_loop", "m.pap")) }.SelectMany(mod => RoleGuess.Find(mod)).ToList();
        RoleGuess.Match(walks);
        Same(2, walks.Count, "two idles for two sexes aren't a pair");
    }

    /// <summary>The clip that leads into a pose in another option than the pose.</summary>
    public static void LeadIns()
    {
        string Start(string local) => Pap("emote/j_pose01_start", local);
        string Loop(string local) => Pap("emote/j_pose01_loop", local);
        string Files(ModData mod, Dictionary<string, List<string>>? on = null) => OptionPick.Files(mod, @"C:\M", new AnimRole { Key = "emote/j_pose01" }, Race.Of("c0101")!, null, on) is { } files
            ? string.Join(", ", files.Paps.OrderBy(pap => pap.Key == files.Key ? 0 : 1).Select(pap => Path.GetFileName(pap.Value))) + $" ({files.Picked})" : "none";

        var doggy = Named("[M] Hanging Doggy [Gsit1_2]", "",
            Group("Core", Option("Core", Start("start.pap"), Pap("emote/j_pose02_start", "start2.pap"), Pap("emote/j_pose02_loop", "loop2.pap"))),
            Group("Giver Expression Toggle", Option("Grit Teeth", Loop("teeth.pap")), Option("Smug", Loop("smug.pap"))));
        Same("teeth.pap, start.pap (Giver Expression Toggle: Grit Teeth)", Files(doggy), "an option with only the start doesn't win over the pose");
        Same("smug.pap, start.pap (Giver Expression Toggle: Smug)", Files(doggy, new() { ["Core"] = ["Core"], ["Giver Expression Toggle"] = ["Smug"] }), "the one on in the collection, with it");

        var pinned = Named("[R] Pinned Down", "", Group("Animation", Option("M", Loop("m.pap"), Start("m-start.pap")), Option("F", Loop("f.pap"), Start("f-start.pap"))),
            Group("Shortened start", Option("Off"), Option("On", Start("short.pap"))));
        Same("m.pap, m-start.pap (Animation: M)", Files(pinned), "a start of its own");
        Same("m.pap, short.pap (Animation: M)", Files(pinned, new() { ["Animation"] = ["F"], ["Shortened start"] = ["On"] }), "one put over it, and never another version's");
        Same("loop.pap, start.pap ()", Files(Named("Hug", $"{Loop("loop.pap")}, {Start("old.pap")}", Group("Start", Option("On", Start("start.pap"))))), "over what is always on");
        Same("none", Files(Named("Hug", Start("start.pap"))), "a start alone is no animation");
    }

    public static void Variants()
    {
        var mod = Named("Treat", "", Group("Top", Option("Miqo F", Pap("emote/loop_emot17", "miqo.pap", "c0801")), Option("Roe M", Pap("emote/loop_emot19", "roe.pap", "c0901"))));
        var role = new AnimRole { Mod = "Treat", Key = "emote/loop_emot17", Variants = ["emote/loop_emot17", "emote/loop_emot19"] };
        Same("emote/loop_emot17", OptionPick.Files(mod, @"C:\M", role, Race.Of("c0801")!, null, null)?.Key, "the variant for a body");
        Same("emote/loop_emot19", OptionPick.Files(mod, @"C:\M", role, Race.Of("c0901")!, null, null)?.Key, "and the other's");
        role.KeyByHand = true;
        Same("emote/loop_emot17", OptionPick.Files(mod, @"C:\M", role, Race.Of("c0901")!, null, null)?.Key, "a picked one holds");
        role.Female = true;
        var copy = role.Clone();
        copy.Variants.Clear();
        Check(role.Variants.Count == 2 && copy is { KeyByHand: true, Female: true }, "a copy has its own");

        role.KeyByHand = false;
        var treat = new PairAnimation { Id = "Treat", Name = "Treat", Source = "Treat", Roles = [role, new AnimRole { Name = "Bottom", Key = "emote/j_pose01" }] };
        var told = new HostPacket("0123abcd", "Treat", "Treat", 0, [new PacketRole("uid0", "", "emote/loop_emot19", "", 1, "", default, 0), new PacketRole("uid1", "Bottom", "emote/j_pose01_loop", "", 1, "", default, 0)]);
        Same(new PlayedAs(treat, 1, 0), PlayedAs.Find([treat], told, "uid1"), "a partner's is found by whichever variant they play");

        var folder = Directory.CreateTempSubdirectory("plappy-tests").FullName;
        try
        {
            var store = new LibraryStore(Path.Combine(folder, "library.json"));
            store.Keep(treat);
            store.Save();
            var again = new LibraryStore(Path.Combine(folder, "library.json"));
            again.Load();
            Check(again.Find("Treat")?.Roles[0] is { Variants.Count: 2, KeyByHand: false, Female: true }, "and it is kept");
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }
}
