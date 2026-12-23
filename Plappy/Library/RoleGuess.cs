using System.Text.RegularExpressions;

namespace Plappy.Library;

/// <summary>
/// Finds the animations in a mod and who plays which part. Mods have no field for it, so this goes by how their authors lay them out: two
/// poses in one mod, one group per role, one option per role on the same pose, or only one side, whose partner's may be a mod of its own
/// (<see cref="Match"/>). Whatever it gets wrong, the user puts right in the editor. No game access: the offline tests compile this file.
/// </summary>
internal static partial class RoleGuess
{
    public const int MaxRoles = 6;

    // Names a partner animation has and a solo dance or idle doesn't.
    [GeneratedRegex(@"\b(kiss\w*|smooch\w*|hug\w*|embrac\w*|cuddl\w*|snuggl\w*|spoon\w*|couple\w*|partner\w*|duo|pair\w*|threesome|foursome|orgy|2p|3p|4p|ff?m|mm?f|fxf|mxf|fxm|mxm|" +
        @"lap\s?(pillow|cat|dog|sit|dance|sex)|lapcat|carry|piggyback|princess|sex|fuck\w*|doggy\w*|missionary|cowgirl|blowjob|handjob|bj|breeding|mating|riding|69|sandwich|" +
        @"high\s?five|holding hands|hand\s?hold\w*|slow\s?dance|waltz|massage|spank\w*|slam|plap\w*|thigh\s?job|boob\w*\scuddles|giver|receiver)\b", RegexOptions.IgnoreCase)]
    private static partial Regex PairedName();

    [GeneratedRegex(@"\b(top|bottom|giver|giving|receiver|receiving|taker|taking|middle|front|back|left|right|center|centre|hugging|hugged|massaging|massaged|sitting on|sat on|lap pillow|on lap|dom|sub|" +
        @"big spoon|little spoon|held person|standing person|partner|actor|person|player)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RoleWord();

    // "Head Position" is a pose's detail.
    [GeneratedRegex(@"\b(i want to be|i am|i'm|role|which one|who are you|(?<!\b(head|hands?|arms?|legs?|ears?|eyes?|tail|hair|body)\s+)position|actor|partner number)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RoleGroup();

    // "Actors: F / M" picks a role, but some authors name a solo mod's only group that way too: not enough to make one a partner animation.
    [GeneratedRegex(@"\b(roles|positions|actors|partners)\b", RegexOptions.IgnoreCase)]
    private static partial Regex RolesGroup();

    // An option that is only a body's sex ("F", "M (no sounds)"): one per role when the mod has a single emote.
    [GeneratedRegex(@"^(f|m|fem|female|male|masc|woman|man|girl|boy)$")]
    private static partial Regex SexOnly();

    [GeneratedRegex(@"\b(?:(?<f>f|fem|female|feminine|woman|girl)|m|male|masc|masculine|man|boy)\b", RegexOptions.IgnoreCase)]
    private static partial Regex SexWord();

    // The two sides of a mod's name, when each side is a mod of its own.
    [GeneratedRegex(@"\b(?:(?<a0>top)|(?<b0>bottom)|(?<a1>giver|giving)|(?<b1>receiver|receiving|taker|taking)|(?<a2>dom)|(?<b2>sub)|(?<a3>hugging)|(?<b3>hugged)|(?<a4>big spoon)|(?<b4>little spoon)|" +
        @"(?<a5>sitting on)|(?<b5>sat on))\b", RegexOptions.IgnoreCase)]
    private static partial Regex SideWord();

    // What may differ between the two: the version, and "VA" for one with voices.
    [GeneratedRegex(@"\bv?\d+(\.\d+)+\w?\b|\bv\d+\w?\b|\bva\b", RegexOptions.IgnoreCase)]
    private static partial Regex VersionWord();

    [GeneratedRegex(@"[\W_]+")]
    private static partial Regex Between();

    [GeneratedRegex(@"\[[^\]]*\]|\([^)]*\)")]
    private static partial Regex Bracketed();

    [GeneratedRegex(@"^\W*(off|none|disabled?|no|vanilla|-+)\W*$", RegexOptions.IgnoreCase)]
    private static partial Regex OffName();

    public static bool IsOff(string option) => option.Length == 0 || OffName().IsMatch(option);

    /// <summary>One set of files in the mod and the emotes it holds.</summary>
    private sealed record Part(ModGroup? Group, ModOption Option, List<string> Keys);

    public static List<PairAnimation> Find(ModData mod)
    {
        var parts = new List<Part> { new(null, mod.Default, Keys(mod.Default)) };
        foreach (var group in mod.Groups)
            foreach (var option in group.Kind == GroupKind.Combining ? group.Containers : group.Options)
                parts.Add(new Part(group, option, Keys(option)));
        parts.RemoveAll(part => part.Keys.Count == 0);
        var all = Order(parts.SelectMany(part => part.Keys));
        if (all.Count == 0)
            return [];

        var paired = PairedName().IsMatch(mod.Name) ||
                     parts.Any(part => part.Group is { } group && (RoleWord().IsMatch(part.Option.Name) && part.Option.Name.Length < 60 || RoleGroup().IsMatch(group.Name)));
        var found = !paired ? [] : all.Count == 1 ? SameKey(mod, parts, all[0]) : Variants(mod, parts) ?? Groups(mod, parts) ?? Keyed(mod, parts, all);
        if (found.Count == 0)
            // Nothing says who does what: every emote on its own, to be put together by hand.
            found = [.. all.Take(12).Select(key => Make(mod, all.Count == 1 ? null : AnimPaths.Label(key), key, [Role(mod, AnimPaths.Label(key), key)]))];
        foreach (var animation in found)
            animation.Paired = paired;
        return found;
    }

    private const int SideKinds = 6, MostMatches = 12;

    /// <summary>
    /// Puts single-sided mods together whose names differ only in the side ("Bed Top [Bomb Dance]", "Bed Bottom Female V1.1 [Gold Dance]"): one
    /// more animation for each top and bottom that fit. The sides themselves stay, among the animations that aren't a partner one.
    /// </summary>
    public static void Match(List<PairAnimation> found)
    {
        var sides = new Dictionary<(int Kind, string Name), (List<(PairAnimation Of, Match Word)> First, List<(PairAnimation Of, Match Word)> Second)>();
        foreach (var single in found.Where(animation => animation.Roles.Count == 1 && animation.Name == animation.Source))
        {
            if (SideWord().Matches(single.Source) is not [var word])
                continue;
            var kind = Enumerable.Range(0, SideKinds).First(i => word.Groups[$"a{i}"].Success || word.Groups[$"b{i}"].Success);
            var name = Common(single.Source, word);
            if (name.Length < 3)
                continue;
            if (!sides.TryGetValue((kind, name), out var both))
                sides[(kind, name)] = both = ([], []);
            (word.Groups[$"a{kind}"].Success ? both.First : both.Second).Add((single, word));
        }
        foreach (var (first, second) in sides.Values.Where(both => both.First.Count > 0 && both.Second.Count > 0))
        {
            var only = first.Count == 1 && second.Count == 1;
            foreach (var ((a, word), (b, other)) in first.SelectMany(a => second.Select(b => (a, b))).Take(MostMatches))
            {
                var title = a.Source[..word.Index].TrimEnd(' ', '-', '[', '(', '|');
                if (title.Length < 3)
                    title = b.Source;
                var (mine, theirs) = (a.Roles[0].Clone(), b.Roles[0].Clone());
                (mine.Name, theirs.Name) = (Capital(word.Value), Capital(other.Value));
                found.Add(new PairAnimation
                {
                    Id = $"{mine.Mod}|{mine.Key}|{theirs.Mod}|{theirs.Key}",
                    Name = only ? title : $"{title}: {a.Source[word.Index..]} + {b.Source[other.Index..]}",
                    Source = $"{a.Source} + {b.Source}",
                    Author = a.Author,
                    Roles = [mine, theirs],
                    Paired = true,
                });
            }
            foreach (var (single, _) in first.Concat(second))
                single.Paired = false;
        }
    }

    /// <summary>A mod's name without its side, version, body and what is in brackets, but for the author's in front.</summary>
    private static string Common(string name, Match side)
    {
        var rest = name.Remove(side.Index, side.Length);
        var author = rest.StartsWith('[') && rest.IndexOf(']') is > 0 and var end && end < side.Index ? rest[..(end + 1)] : string.Empty;
        rest = VersionWord().Replace(Bracketed().Replace(rest[author.Length..], " "), " ");
        return (author + " " + string.Join(' ', Between().Split(rest).Where(word => word.Length > 0 && !OptionPick.IsBody(word)))).Trim().ToLowerInvariant();
    }

    private static List<string> Keys(ModOption option) =>
        Order(option.Files.Keys.Select(AnimPaths.Parse).OfType<PapPath>().Select(pap => AnimPaths.Family(pap.Key)));

    private static List<string> Order(IEnumerable<string> keys) => [.. keys.Distinct(StringComparer.Ordinal).OrderBy(key => key, StringComparer.Ordinal)];

    /// <summary>
    /// Options that hold both halves: a size or speed is one animation, while options on different poses ("Bed", "Bench") are one animation each.
    /// </summary>
    private static List<PairAnimation>? Variants(ModData mod, List<Part> parts)
    {
        var whole = parts.Where(part => part.Group != null && part.Keys.Count is >= 2 and <= MaxRoles).ToList();
        if (whole.Count == 0)
            return null;
        var sets = whole.GroupBy(part => string.Join('|', part.Keys)).ToList();
        return [.. sets.Take(12).Select(set =>
        {
            var first = set.First();
            var fixedPick = set.Count() == 1 && sets.Count > 1;
            var roles = first.Keys.Select((key, i) =>
            {
                var role = Role(mod, $"Role {i + 1}", key);
                if (fixedPick)
                    role.Options[first.Group!.Name] = [first.Option.Name];
                return role;
            });
            return Make(mod, sets.Count > 1 ? first.Option.Name : null, set.Key, [.. roles]);
        })];
    }

    /// <summary>One group per role ("Animation Toggle Top", "Animation Toggle Bottom"), paired in each posture both have.</summary>
    private static List<PairAnimation>? Groups(ModData mod, List<Part> parts)
    {
        var groups = parts.Where(part => part.Group != null).GroupBy(part => part.Group!)
            .Select(group => (Group: group.Key, Keys: Order(group.SelectMany(part => part.Keys)))).ToList();
        if (groups.Count is < 2 or > MaxRoles || groups.SelectMany(group => group.Keys).GroupBy(key => key).Any(key => key.Count() > 1) ||
            groups.Any(group => !RoleWord().IsMatch(group.Group.Name)))
            return null;
        var found = new List<PairAnimation>();
        foreach (var posture in Enum.GetValues<Posture>())
        {
            var rows = groups.Select(group => (group.Group, Keys: group.Keys.Where(key => AnimPaths.PoseOf(key).Posture == posture).ToList()))
                .Where(row => row.Keys.Count > 0).ToList();
            if (rows.Count < 2)
                continue;
            for (var i = 0; i < rows.Min(row => row.Keys.Count); i++)
            {
                var roles = rows.Select(row => Role(mod, RoleName(row.Group.Name), row.Keys[i])).ToList();
                found.Add(Make(mod, string.Join(" + ", roles.Select(role => AnimPaths.Label(role.Key))), string.Join('|', roles.Select(role => role.Key)), roles));
            }
        }
        if (found.Count == 1)
            found[0].Name = mod.Name;
        return found.Count == 0 ? null : found;
    }

    /// <summary>
    /// One emote per role. More than four are taken as several animations on neighbouring poses, and four in two postures as the same one twice,
    /// such as on two emotes and on two chair poses.
    /// </summary>
    private static List<PairAnimation> Keyed(ModData mod, List<Part> parts, List<string> all)
    {
        AnimRole Named(string key, int i)
        {
            // The only option on this emote names the role ("big m giver back").
            var own = parts.Where(part => part.Keys.Count == 1 && part.Keys[0] == key && part.Group != null).Select(part => part.Option.Name).Distinct().ToList();
            return Role(mod, own.Count == 1 && !IsOff(own[0]) && RoleWord().IsMatch(own[0]) ? own[0] : $"Role {i + 1}", key);
        }

        var postures = all.GroupBy(key => AnimPaths.PoseOf(key).Posture).ToList();
        var twice = all.Count == 4 && postures.Count == 2 && postures.All(posture => posture.Count() == 2);
        if (all.Count <= 4 && !twice)
            return [Make(mod, null, string.Join('|', all), [.. all.Select(Named)])];
        var found = new List<PairAnimation>();
        foreach (var posture in postures)
            foreach (var pair in posture.Where(key => twice || AnimPaths.PoseOf(key) is not (not Posture.Emote, 0)).Chunk(2).Where(pair => pair.Length == 2))
                found.Add(Make(mod, $"{AnimPaths.Label(pair[0])} + {AnimPaths.Label(pair[1])}", string.Join('|', pair), [.. pair.Select(Named)]));
        return found;
    }

    /// <summary>One emote for everyone, the role an option of a group: "I want to be: On Top / On Bottom", "1 / 2".</summary>
    private static List<PairAnimation> SameKey(ModData mod, List<Part> parts, string key)
    {
        foreach (var group in parts.Where(part => part.Group is { Kind: not GroupKind.Combining }).GroupBy(part => part.Group!))
        {
            var options = group.Select(part => part.Option.Name).Where(name => !IsOff(name)).Distinct().ToList();
            if (Versions(mod, group.Key, options, key) is { } versions)
                return versions;
            var roles = options.Where(name => RoleWord().IsMatch(name) || SexOnly().IsMatch(Plain(name))).ToList();
            if ((RoleGroup().IsMatch(group.Key.Name) || RolesGroup().IsMatch(group.Key.Name)) && options.Count is >= 2 and <= MaxRoles)
                roles = options;
            else if (roles.Count > 1 && roles.TrueForAll(name => RoleWord().IsMatch(name)) && roles.Select(RoleName).Distinct().ToList() is [not ("Person" or "Player" or "Partner" or "Actor")])
                // The same word in each is no role ("Throwing it back", "Throwing it back slow"), unless it only says that they are people ("Tall person").
                continue;
            // "Bottom (no sounds)" is the bottom again.
            if (roles.DistinctBy(Plain).ToList() is { Count: >= 2 } distinct)
                roles = distinct;
            if (roles.Count is < 2 or > MaxRoles)
                continue;
            return [Make(mod, null, key, [.. roles.Select(name =>
            {
                var role = Role(mod, name.Length <= 2 ? $"Partner {name}" : name, key);
                role.Options[group.Key.Name] = [name];
                return role;
            })])];
        }
        return OwnGroups(mod, parts, key);
    }

    /// <summary>
    /// Options that are several versions of each role: "Bottom", "Top x1", "Top x2" are two people, and "Slow TOP", "Slow BOTTOM", "Fast TOP",
    /// "Fast BOTTOM" two animations of two. A role with versions left has all of them picked, and the body decides. Null for anything else.
    /// </summary>
    private static List<PairAnimation>? Versions(ModData mod, ModGroup group, List<string> options, string key)
    {
        var named = new List<(string Option, string Role, string Version)>();
        foreach (var option in options)
        {
            var plain = Bracketed().Replace(option, " ");
            // Two role words are one role more exactly told ("Top left"), not a version.
            if (RoleWord().Matches(plain) is not [var word])
                return null;
            named.Add((option, Capital(word.Value), string.Join(' ', Between().Split(plain.Remove(word.Index, word.Length)).Where(rest => rest.Length > 0 && !OptionPick.IsBody(rest)))));
        }
        var roles = named.Select(each => each.Role).Distinct().ToList();
        if (roles.Count is < 2 or > MaxRoles || named.Count == roles.Count)
            return null;
        var sets = named.GroupBy(each => each.Version, StringComparer.OrdinalIgnoreCase).Where(set => roles.TrueForAll(role => set.Any(each => each.Role == role))).ToList();
        return sets.Count < 2 ? [Of(null, key, named)] : [.. sets.Take(12).Select(set => Of(set.Key.Length == 0 ? "Normal" : set.Key, $"{key}|{set.Key}", [.. set]))];

        PairAnimation Of(string? part, string id, List<(string Option, string Role, string Version)> from) => Make(mod, part, id, [.. roles.Select(name =>
        {
            var role = Role(mod, name, key);
            role.Options[group.Name] = [.. from.Where(each => each.Role == name).Select(each => each.Option)];
            return role;
        })]);
    }

    /// <summary>
    /// One emote, a group or more per role ("TOP Option", "Bottom Option"; "Male Options", "F Option"): each role picks in its own groups and
    /// nothing in the others'.
    /// </summary>
    private static List<PairAnimation> OwnGroups(ModData mod, List<Part> parts, string key)
    {
        var groups = parts.Select(part => part.Group).OfType<ModGroup>().Where(group => group.Kind != GroupKind.Combining).Distinct()
            .Select(group => (Group: group, Role: GroupRole(group.Name))).Where(row => row.Role != null).ToList();
        var roles = groups.Select(row => row.Role!).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (roles.Count is < 2 or > MaxRoles)
            return [];
        return [Make(mod, null, key, [.. roles.Select(name =>
        {
            var role = Role(mod, name, key);
            foreach (var other in groups.Where(row => !string.Equals(row.Role, name, StringComparison.OrdinalIgnoreCase)))
                role.Options[other.Group.Name] = [];
            return role;
        })])];
    }

    /// <summary>The role a group's name gives, or null: a role word, else a single sex outside its brackets ("Male Options").</summary>
    private static string? GroupRole(string group)
    {
        var plain = Bracketed().Replace(group, " ");
        if (RoleWord().IsMatch(plain))
            return RoleName(plain);
        var sexes = SexWord().Matches(plain).Select(match => match.Groups["f"].Success ? "F" : "M").Distinct().ToList();
        return sexes is [var sex] ? $"Partner {sex}" : null;
    }

    private static string Plain(string option) => option.IndexOf('(') is > 0 and var at ? option[..at].Trim().ToLowerInvariant() : option.ToLowerInvariant();

    private static string RoleName(string group) => RoleWord().Match(group) is { Success: true } word ? Capital(word.Value) : group;

    private static string Capital(string word) => char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant();

    private static AnimRole Role(ModData mod, string name, string key) => new() { Name = name, Mod = mod.Folder, Key = key };

    private static PairAnimation Make(ModData mod, string? part, string id, List<AnimRole> roles) => new()
    {
        Id = $"{mod.Folder}|{id}",
        Name = part == null ? mod.Name : $"{mod.Name}: {part}",
        Source = mod.Name,
        Author = mod.Author,
        Roles = roles,
    };
}
