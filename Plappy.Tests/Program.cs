using Plappy.Library;
using Plappy.Tests;

// "--scan <mods folder>" lists what the guesser finds in a real library; it only reads.
if (args is ["--scan", var root, ..])
{
    var animations = new List<PairAnimation>();
    foreach (var folder in Directory.EnumerateDirectories(root))
    {
        try
        {
            if (File.Exists(Path.Combine(folder, "meta.json")) && ModData.Load(folder) is { } mod)
                animations.AddRange(RoleGuess.Find(mod));
        }
        catch (Exception e)
        {
            Console.WriteLine($"! {Path.GetFileName(folder)}: {e.Message}");
        }
    }
    RoleGuess.Match(animations);
    foreach (var animation in animations.Where(animation => animation.Paired || args.Contains("--all")))
        Console.WriteLine($"{animation.Roles.Count} | {animation.Name} | {string.Join(" ; ", animation.Roles.Select(role => $"{role.Name} = {role.Key}{string.Concat(role.Options.Select(pick => $" [{pick.Key}: {string.Join('+', pick.Value)}]"))}"))}");
    Console.WriteLine($"{animations.Count} found, {animations.Count(animation => animation.Paired)} paired, {animations.Count(animation => animation.Paired && animation.Roles.Count > 1)} with every role.");
    return 0;
}

Support.Run(LibraryScenarios.Paths);
Support.Run(LibraryScenarios.TwoPoses);
Support.Run(LibraryScenarios.OnePose);
Support.Run(LibraryScenarios.OnePoseByName);
Support.Run(LibraryScenarios.RoleGroups);
Support.Run(LibraryScenarios.RoleVersions);
Support.Run(LibraryScenarios.TwoMods);
Support.Run(LibraryScenarios.Solo);
Support.Run(PickupScenarios.Folders);
Support.Run(PickupScenarios.OneEmote);
Support.Run(PickupScenarios.EmotesPerPerson);
Support.Run(PickupScenarios.Packs);
Support.Run(PickupScenarios.ThreePeople);
Support.Run(PickupScenarios.TwoMods);
Support.Run(PickupScenarios.Variants);
Support.Run(PickupScenarios.LeadIns);
Support.Run(LibraryScenarios.Options);
Support.Run(LibraryScenarios.Store);
Support.Run(LibraryScenarios.Moved);
Support.Run(LibraryScenarios.SavedPlaces);
Support.Run(LibraryScenarios.Links);
Support.Run(LibraryScenarios.Locked);
Support.Run(LibraryScenarios.Looks);
Support.Run(LibraryScenarios.Adults);
Support.Run(ClipMoveScenarios.Renames);
Support.Run(ClipMoveScenarios.Several);
Support.Run(ClipMoveScenarios.Damaged);
Support.Run(DpsScenarios.Shaft);
Support.Run(DpsScenarios.Posture);
Support.Run(DpsScenarios.Names);
Support.Run(DpsScenarios.Groups);
Support.Run(DpsScenarios.ByHand);
Support.Run(FacingScenarios.Pairs);
Support.Run(FacingScenarios.Several);
Support.Run(FacingScenarios.Places);
Support.Run(FacingScenarios.Hosted);
Support.Run(FacingScenarios.ByHand);
Support.Run(FacingScenarios.After);
Support.Run(FacingScenarios.Real);
Support.Run(SyncScenarios.Packets);
Support.Run(SyncScenarios.Session);
Support.Run(SyncScenarios.Refusals);
Support.Run(SyncScenarios.Consent);
Support.Run(SyncScenarios.Phases);
Support.Run(SyncScenarios.LinesUp);
Support.Run(SyncScenarios.Places);
Support.Run(SyncScenarios.Shoes);
Support.Run(SyncScenarios.Wires);
Support.Run(ChangelogScenarios.Releases);
return Support.Finish();
