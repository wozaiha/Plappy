using System.Text.RegularExpressions;

namespace Plappy.Library;

/// <summary>
/// Finds the animations in a mod and who plays which part. Mods have no field for it, so this goes by where the user sorted them
/// (<see cref="PeopleHint"/>) and how their authors lay them out: two poses in one mod, one group per role, one option per role on the same
/// pose, or only one side, whose partner's may be a mod of its own (<see cref="Match"/>). Whatever it gets wrong, the user puts right in the
/// editor. No game access: the offline tests compile this file.
/// </summary>
internal static partial class RoleGuess
{
    public const int MaxRoles = 6;

    // Names a partner animation has and a solo dance or idle doesn't, for mods in no folder that says so.
    [GeneratedRegex(@"\b(kiss\w*|smooch\w*|hug\w*|embrac\w*|cuddl\w*|snuggl\w*|spoon\w*|couple\w*|partner\w*|duo|pair\w*|threesome|foursome|orgy|2p|3p|4p|ff?m|mm?f|fxf|mxf|fxm|mxm|" +
        @"lap\s?(pillow|cat|dog|sit|dance|sex)|lapcat|carry|piggyback|princess|sex|fuck\w*|doggy\w*|missionary|cowgirl|blowjob|handjob|bj|breeding|mating|riding|69|sandwich|" +
        @"high\s?five|holding hands|hand\s?hold\w*|slow\s?dance|waltz|massage|spank\w*|slam|plap\w*|(thigh|foot|boob|tit)\s?job|boob\w*\scuddles|spit\s?roast|gang\s?bang|(3|three)some|scissoring|tribbing|face\s?sitting|making out|paizuri|giver|recei?ver|recie?ver|" +
        @"(female|male|futa)\s?(x|on)\s?(female|male|futa)|[fm]x[fm]x[fm])\b", RegexOptions.IgnoreCase)]
    private static partial Regex PairedName();

    [GeneratedRegex(@"\b(top|bottom|giver|giving|receiver|reciever|receiving|taker|taking|middle|front|back|left|right|center|centre|hugging|hugged|massaging|massaged|sitting on|sat on|lap pillow|on lap|dom|sub|dominant|submissive|hugger|" +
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
    [GeneratedRegex(@"\b(?:(?<a0>top)|(?<b0>bottom)|(?<a1>giver|giving)|(?<b1>receiver|reciever|receiving|taker|taking)|(?<a2>dom|dominant)|(?<b2>sub|submissive)|(?<a3>hugging|hugger)|(?<b3>hugged)|(?<a4>big spoon)|(?<b4>little spoon)|" +
        @"(?<a5>sitting on)|(?<b5>sat on))\b", RegexOptions.IgnoreCase)]
    private static partial Regex SideWord();

    // Weaker ones, for names without any of those: "Laying on Back Top" is a top.
    [GeneratedRegex(@"\b(?:(?<a>front)|(?<b>back))\b", RegexOptions.IgnoreCase)]
    private static partial Regex EndWord();

    [GeneratedRegex(@"\b(?:(?<a>female)|(?<b>male))\b", RegexOptions.IgnoreCase)]
    private static partial Regex SexSide();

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
    /// <param name="Whole">Whether it holds several emotes, so its name can't be one role's.</param>
    private sealed record Part(ModGroup? Group, ModOption Option, List<string> Keys, bool Whole);

    /// <param name="hint">What the user's folders say about the mod; without one its name decides whether it is a partner animation.</param>
    /// <param name="content">What tells one of the mod's files from another by what is in it; without it, their paths do.</param>
    public static List<PairAnimation> Find(ModData mod, PeopleHint? hint = null, Func<string, string?>? content = null)
    {
        var parts = new List<Part> { Of(null, mod.Default) };
        foreach (var group in mod.Groups)
            foreach (var option in group.Kind == GroupKind.Combining ? group.Containers : group.Options)
                parts.Add(Of(group, option));
        parts.RemoveAll(part => part.Keys.Count == 0);
        var all = KeysOf(parts);
        if (all.Count == 0)
            return [];

        var paired = hint?.Paired ?? (PairedName().IsMatch(mod.Name) ||
                     parts.Any(part => part.Group is { } group && (RoleWord().IsMatch(part.Option.Name) && part.Option.Name.Length < 60 || RoleGroup().IsMatch(group.Name))));
        var people = hint?.People ?? 0;
        var found = !paired ? [] : all.Count > 1 ? Several(mod, parts, all, people, content)
            : SameKey(mod, parts, all[0]) is { Count: > 0 } roles ? roles : people > 2 ? [] : TwoClips(mod, parts, all[0], content);
        if (found.Count == 0)
            // Nothing says who does what: every emote on its own, to be put together by hand.
            found = [.. all.Take(12).Select(key => Alone(mod, parts, key, all.Count > 1))];
        foreach (var animation in found)
            // One that is left over beside whole ones isn't half of a pair.
            animation.Paired = paired && (animation.Roles.Count > 1 || found.TrueForAll(other => other.Roles.Count == 1));
        return found;

        static Part Of(ModGroup? group, ModOption option)
        {
            var keys = Keys(option);
            return new Part(group, option, keys, keys.Count > 1);
        }
    }

    private static PairAnimation Alone(ModData mod, List<Part> parts, string key, bool named) =>
        Make(mod, named ? AnimPaths.Label(key) : null, key, [Role(mod, On(parts, [key]).Select(part => part.Group == null ? null : Said(part.Group.Name)?.Word).OfType<string>().Distinct().ToList() is [var word] ? word : AnimPaths.Label(key), key)]);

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
            if (SideOf(single.Source, single.Paired) is not { } side)
                continue;
            var name = Common(single.Source, side.Words);
            if (name.Length < 3)
                continue;
            if (!sides.TryGetValue((side.Kind, name), out var both))
                sides[(side.Kind, name)] = both = ([], []);
            (side.First ? both.First : both.Second).Add((single, side.Words[0]));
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

    /// <summary>
    /// The side a mod's name gives, or null for none or both. Several words are one side when they agree ("Sub Bottom"). Front and back, then
    /// female and male, only tell sides apart in names without a better word, and only of a partner animation.
    /// </summary>
    private static (int Kind, bool First, List<Match> Words)? SideOf(string name, bool paired)
    {
        foreach (var (words, weaker) in new[] { (SideWord().Matches(name).ToList(), 0), (EndWord().Matches(name).ToList(), 1), (SexSide().Matches(name).ToList(), 2) })
        {
            if (words.Count == 0)
                continue;
            if (weaker > 0)
                return paired && words.Select(word => word.Groups["a"].Success).Distinct().ToList() is [var front] ? (SideKinds + weaker, front, words) : null;
            var kinds = Enumerable.Range(0, SideKinds).Where(i => words.Any(word => word.Groups[$"a{i}"].Success || word.Groups[$"b{i}"].Success)).ToList();
            return words.Select(IsFirst).Distinct().ToList() is [var first] ? (kinds[0], first, words) : null;
        }
        return null;
    }

    /// <summary>
    /// What two sides' names have in common: without the side, version, body and what is in brackets, but for the author's in front, and
    /// without the spaces ("PetTheKitty", "Pet The Kitty").
    /// </summary>
    private static string Common(string name, List<Match> side)
    {
        var rest = name;
        foreach (var word in side.AsEnumerable().Reverse())
            rest = rest.Remove(word.Index, word.Length);
        var author = rest.StartsWith('[') && rest.IndexOf(']') is > 0 and var end && end < side[0].Index ? rest[..(end + 1)] : string.Empty;
        rest = VersionWord().Replace(Bracketed().Replace(rest[author.Length..], " "), " ");
        return (author + string.Concat(Between().Split(rest).Where(word => word.Length > 0 && !OptionPick.IsBody(word)))).ToLowerInvariant();
    }

    private static List<string> Keys(ModOption option) =>
        Order(option.Files.Keys.Select(AnimPaths.Parse).OfType<PapPath>().Select(pap => AnimPaths.Family(pap.Key)));

    private static List<string> Order(IEnumerable<string> keys) => [.. keys.Distinct(StringComparer.Ordinal).OrderBy(key => key, StringComparer.Ordinal)];

    private static List<string> KeysOf(IEnumerable<Part> parts) => Order(parts.SelectMany(part => part.Keys));

    /// <summary>The parts as far as they hold these emotes.</summary>
    private static List<Part> On(List<Part> parts, List<string> keys) =>
        [.. parts.Select(part => part with { Keys = [.. part.Keys.Where(keys.Contains)] }).Where(part => part.Keys.Count > 0)];

    /// <summary>The role an option is for, by its own name or its group's: null when neither says, or each names another side.</summary>
    private static string? Label(Part part)
    {
        if (part.Group == null)
            return null;
        var group = Said(part.Group.Name) is { } told && !IsPerson(told.Word) ? told : ((string Word, bool Side)?)null;
        if (part.Whole || Said(part.Option.Name) is not { } own || IsPerson(own.Word))
            return group?.Word;
        // "Arms Held Back" is a place, "[Top]" a side.
        if (group == null || own.Side && !group.Value.Side)
            return own.Word;
        return own.Side && own.Word != group.Value.Word ? null : group.Value.Word;
    }

    /// <summary>A word that only says it is about somebody, not who: "Tall person".</summary>
    private static bool IsPerson(string word) => word is "Person" or "Player" or "Partner" or "Actor";

    private static List<string> Labels(List<Part> parts) => [.. parts.Select(Label).OfType<string>().Distinct()];

    /// <summary>
    /// The role a name gives, the same for "giving" as for "giver": a side before a place ("[Top] Arms Held Back"), and what is in brackets
    /// only without another. Null for none, or both sides ("top x bottom").
    /// </summary>
    private static (string Word, bool Side)? Said(string name)
    {
        var texts = new[] { Bracketed().Replace(name, " "), name };
        if (texts.Select(text => SideWord().Matches(text).ToList()).FirstOrDefault(words => words.Count > 0) is { } sides)
            return sides.Select(IsFirst).Distinct().Count() > 1 ? null : (Capital(sides[0].Value) switch
            {
                "Giving" => "Giver",
                "Receiving" or "Reciever" => "Receiver",
                "Taking" => "Taker",
                "Dom" or "Dominant" => "Top",
                "Sub" or "Submissive" => "Bottom",
                var side => side,
            }, true);
        return texts.Select(text => RoleWord().Match(text)).FirstOrDefault(word => word.Success) is { } place ? (Capital(place.Value), false) : null;
    }

    private static bool IsFirst(Match side) => Enumerable.Range(0, SideKinds).Any(i => side.Groups[$"a{i}"].Success);

    /// <summary>
    /// A mod with several emotes. One that has every role in options of its own ("Top [Water]", "Bottom [Water]") is an animation by itself;
    /// the others are put together.
    /// </summary>
    private static List<PairAnimation> Several(ModData mod, List<Part> parts, List<string> all, int people, Func<string, string?>? content)
    {
        var found = new List<PairAnimation>();
        var rest = new List<string>();
        foreach (var key in all)
        {
            var own = On(parts, [key]);
            // An option with several emotes has both halves on them, and isn't half of one with another option.
            if (own.Exists(part => part.Whole) || Labels(own).Count < Math.Max(2, people))
            {
                rest.Add(key);
                continue;
            }
            found.AddRange(ByLabels(mod, own, key).Select(animation => OnEmote(mod, animation, key)));
        }
        if (found.Count == 0)
            return Together(mod, parts, all, people, content);
        if (rest.Count == 1)
            found.Add(Alone(mod, parts, rest[0], true));
        else if (rest.Count > 1)
            foreach (var animation in Together(mod, On(parts, rest), rest, people, content))
            {
                if (animation.Name == mod.Name)
                    animation.Name = $"{mod.Name}: {string.Join(" + ", animation.Roles.Select(role => AnimPaths.Label(role.Key)))}";
                found.Add(animation);
            }
        return found;
    }

    /// <summary>One of several emotes that are an animation each, named after it.</summary>
    private static PairAnimation OnEmote(ModData mod, PairAnimation animation, string key)
    {
        animation.Name = animation.Name == mod.Name ? $"{mod.Name}: {AnimPaths.Label(key)}" : $"{animation.Name}, {AnimPaths.Label(key)}";
        return animation;
    }

    /// <summary>More emotes than people, and every one of them has a group per role: an animation each.</summary>
    private static List<PairAnimation>? EachEmote(ModData mod, List<Part> parts, List<string> all, int people)
    {
        if (people == 0 || all.Count <= people)
            return null;
        var found = all.Select(key => OwnGroups(mod, On(parts, [key]), key).Select(animation => OnEmote(mod, animation, key)).ToList()).ToList();
        return found.TrueForAll(each => each is [var only] && only.Roles.Count == people) ? [.. found.SelectMany(each => each)] : null;
    }

    /// <summary>One emote with its roles in options, each role with those that name it, over all groups.</summary>
    private static List<PairAnimation> ByLabels(ModData mod, List<Part> own, string key)
    {
        var groups = own.Where(part => Label(part) != null).GroupBy(part => part.Group!).ToList();
        // Several animations when they are versions of it: "Slow TOP", "Slow BOTTOM", "Fast TOP", "Fast BOTTOM".
        if (groups.Count == 1 && SameKey(mod, own, key) is { Count: > 1 } versions)
            return versions;
        return [Make(mod, null, key, [.. Labels(own).Take(MaxRoles).Select(label =>
        {
            var role = Role(mod, label, key);
            foreach (var group in groups)
                if (group.Any(part => Label(part) != label))
                    role.Options[group.Key.Name] = [.. group.Where(part => Label(part) == label).Select(part => part.Option.Name).Distinct()];
            return role;
        })])];
    }

    private static List<PairAnimation> Together(ModData mod, List<Part> parts, List<string> all, int people, Func<string, string?>? content) =>
        EachGroup(mod, parts, all, people) ?? Counted(mod, parts, all, people) ?? Variants(mod, parts, people) ?? Groups(mod, parts, people) ?? EachEmote(mod, parts, all, people) ?? Motions(mod, parts, all, people, content) ?? Keyed(mod, parts, all, people);

    /// <summary>Groups that each have every role in their options are an animation each: "Chair: Hugger / Hugged", "Couch: Hugger / Hugged".</summary>
    private static List<PairAnimation>? EachGroup(ModData mod, List<Part> parts, List<string> all, int people)
    {
        // "Person licking", "Person sucking": an emote each needs nothing more than their names, whatever the number of people.
        if (parts.TrueForAll(part => part.Group == parts[0].Group && Said(part.Option.Name) is { } said && IsPerson(said.Word)) && parts.Count == all.Count)
            return Keyed(mod, parts, all, all.Count);
        var sets = parts.Where(part => part.Group != null).GroupBy(part => part.Group!).Where(group => group.All(part => !part.Whole && Said(part.Option.Name) != null))
            .Select(group => (Group: group.Key, Keys: KeysOf(group), Rows: Labelled([.. group]))).ToList();
        if (sets.Exists(set => set.Rows is not { Count: >= 2 } rows || rows.Count < set.Keys.Count && (people == 0 || rows.Count < people)) ||
            !sets.SelectMany(set => set.Keys).Order(StringComparer.Ordinal).SequenceEqual(all))
            return null;
        // One role per emote.
        if (sets is [var only] && only.Rows!.Count == all.Count)
            return Keyed(mod, parts, all, all.Count);
        return [.. sets.SelectMany(set => Rows(mod, sets.Count > 1 ? set.Group.Name : null, parts, set.Rows!))];
    }

    /// <summary>More emotes than people, but as many roles in the names or groups as people: the emotes of one are its variants.</summary>
    private static List<PairAnimation>? Counted(ModData mod, List<Part> parts, List<string> all, int people)
    {
        if (people == 0 || all.Count <= people)
            return null;
        if (Labelled(parts) is { } labelled && labelled.Count == people)
            return Rows(mod, null, parts, labelled);
        // An option with several emotes has more than one role in it.
        if (parts.Exists(part => part.Group == null || part.Whole))
            return null;
        var rows = new List<(string Name, List<string> Keys)>();
        foreach (var group in parts.GroupBy(part => part.Group!))
        {
            var (name, keys) = (Bracketed().Replace(group.Key.Name, " ").Trim(), KeysOf(group));
            foreach (var row in rows.Where(row => row.Keys.Intersect(keys).Any()).ToList())
            {
                rows.Remove(row);
                (name, keys) = (row.Name, Order(row.Keys.Concat(keys)));
            }
            rows.Add((name, keys));
        }
        // With enough emotes for everyone in each, they are rather versions of the animation.
        return rows.Count == people && rows.Exists(row => row.Keys.Count < people) ? Rows(mod, null, parts, rows) : null;
    }

    /// <summary>The emotes by the role their options name, or null unless each has exactly one.</summary>
    private static List<(string Name, List<string> Keys)>? Labelled(List<Part> parts)
    {
        var rows = new List<(string Name, List<string> Keys)>();
        foreach (var key in KeysOf(parts))
        {
            if (Labels(On(parts, [key])) is not [var label])
                return null;
            if (rows.Find(row => row.Name == label) is { Keys: { } keys })
                keys.Add(key);
            else
                rows.Add((label, [key]));
        }
        return rows;
    }

    /// <summary>
    /// Roles with the emotes of each: an animation per posture all of them have, and in one posture as many as they have emotes in it. Where
    /// they have different numbers, or choose one of theirs in a group, those are variants of the role.
    /// </summary>
    /// <param name="same">Whether the emotes of a role are known to be one and the same.</param>
    private static List<PairAnimation> Rows(ModData mod, string? part, List<Part> parts, List<(string Name, List<string> Keys)> rows, bool same = false)
    {
        var found = new List<PairAnimation>();
        foreach (var posture in same ? [] : Enum.GetValues<Posture>())
        {
            var here = rows.Select(row => (row.Name, Keys: row.Keys.FindAll(key => AnimPaths.PoseOf(key).Posture == posture))).ToList();
            var count = here[0].Keys.Count;
            if (here.Exists(row => row.Keys.Count == 0))
                continue;
            if (here.TrueForAll(row => row.Keys.Count == count) && (count == 1 || !here.Exists(row => Choice(row.Keys))))
                for (var i = 0; i < count; i++)
                    found.Add(One([.. here.Select(row => (row.Name, new List<string> { row.Keys[i] }))]));
            else
                found.Add(One(here));
        }
        if (found.Count == 0)
            found.Add(One(rows));
        if (found.Count > 1)
            foreach (var animation in found)
                animation.Name = $"{animation.Name}{(part == null ? ": " : ", ")}{string.Join(" + ", animation.Roles.Select(role => AnimPaths.Label(role.Key)))}";
        return found;

        PairAnimation One(List<(string Name, List<string> Keys)> of) => Make(mod, part, string.Join('|', of.SelectMany(row => row.Keys)), [.. of.Select(row =>
        {
            var role = Role(mod, row.Name, row.Keys[0]);
            if (row.Keys.Count > 1)
                role.Variants = row.Keys;
            return role;
        })]);

        // Whether a group lets you have one of them at a time.
        bool Choice(List<string> keys) => parts.Where(each => each.Group is { Kind: GroupKind.Single }).GroupBy(each => each.Group!)
            .Any(group => keys.TrueForAll(key => group.Any(each => each.Keys.Contains(key))) && group.All(each => each.Keys.Intersect(keys).Count() < 2));
    }

    /// <summary>
    /// Options that hold both halves: a size or speed is one animation, while options on different poses ("Bed", "Bench") are one animation each.
    /// </summary>
    private static List<PairAnimation>? Variants(ModData mod, List<Part> parts, int people)
    {
        var whole = parts.Where(part => part.Group != null && (people > 0 ? part.Keys.Count == people : part.Keys.Count is >= 2 and <= MaxRoles)).ToList();
        if (whole.Count == 0)
            return null;
        var sets = whole.GroupBy(part => string.Join('|', part.Keys)).ToList();
        return [.. sets.Take(12).Select(set =>
        {
            var first = set.First();
            var fixedPick = set.Count() == 1 && sets.Count > 1;
            var names = Names(parts, first.Keys);
            var roles = first.Keys.Select((key, i) =>
            {
                var role = Role(mod, names[i], key);
                if (fixedPick)
                    role.Options[first.Group!.Name] = [first.Option.Name];
                return role;
            });
            return Make(mod, sets.Count > 1 ? first.Option.Name : null, set.Key, [.. roles]);
        })];
    }

    /// <summary>
    /// One group per role ("Animation Toggle Top", "Animation Toggle Bottom"), paired in each posture they have. What is always on and in no
    /// group is one more role: a mod that lets only two of three people choose.
    /// </summary>
    private static List<PairAnimation>? Groups(ModData mod, List<Part> parts, int people)
    {
        var groups = parts.Where(part => part.Group != null).GroupBy(part => part.Group!).Select(group => (Group: group.Key, Keys: KeysOf(group))).ToList();
        if (groups.Count is < 2 or > MaxRoles || groups.SelectMany(group => group.Keys).GroupBy(key => key).Any(key => key.Count() > 1) ||
            groups.Any(group => !RoleWord().IsMatch(group.Group.Name)))
            return null;
        var rows = groups.Select(group => (Name: RoleName(group.Group.Name), group.Keys)).ToList();
        if (rows.DistinctBy(row => row.Name).Count() < rows.Count)
            rows = [.. groups.Select(group => (Bracketed().Replace(group.Group.Name, " ").Trim(), group.Keys))];
        if (KeysOf(parts).Except(rows.SelectMany(row => row.Keys)).ToList() is { Count: > 0 } others && rows.Count < (people > 0 ? people : MaxRoles))
            rows.Add(($"Role {rows.Count + 1}", others));
        return people > 0 && rows.Count != people ? null : Rows(mod, null, parts, rows);
    }

    /// <summary>
    /// One emote per role. With more emotes than people, neighbouring poses are an animation each, such as on two emotes and on two chair poses;
    /// when they don't come out even, everyone may take any of them. Without a number of people, up to four emotes are one animation.
    /// </summary>
    private static List<PairAnimation> Keyed(ModData mod, List<Part> parts, List<string> all, int people)
    {
        var names = Names(parts, all);
        var postures = all.GroupBy(key => AnimPaths.PoseOf(key).Posture).Select(posture => posture.ToList()).ToList();
        var twice = all.Count == 4 && postures.Count == 2 && postures.TrueForAll(posture => posture.Count == 2);
        if (people == 0 ? all.Count <= 4 && !twice : all.Count <= people)
            return [Make(mod, null, string.Join('|', all), [.. all.Select((key, i) => Role(mod, names[i], key))])];
        var each = people == 0 ? 2 : people;
        foreach (var posture in postures.Where(posture => people == 0 ? !twice : posture.Count % each != 0))
            // The posture's own idle is one that is there anyway.
            posture.RemoveAll(key => AnimPaths.PoseOf(key) is (not Posture.Emote, 0));
        if (people > 0 && postures.Exists(posture => posture.Count % each != 0))
            return [Make(mod, null, string.Join('|', all), [.. Enumerable.Range(0, people).Select(i =>
            {
                var role = Role(mod, $"Role {i + 1}", all[i]);
                (role.Variants, role.KeyByHand) = ([.. all], true);
                return role;
            })])];
        return [.. postures.SelectMany(posture => posture.Chunk(each)).Where(set => set.Length == each).Take(12).Select(set =>
            Make(mod, string.Join(" + ", set.Select(AnimPaths.Label)), string.Join('|', set), [.. Names(parts, [.. set]).Zip(set, (name, key) => Role(mod, name, key))]))];
    }

    /// <summary>What the roles on these emotes are called: as the options say when that tells them apart, else by number.</summary>
    private static List<string> Names(List<Part> parts, List<string> keys)
    {
        var told = keys.Select(key =>
        {
            // The only option on this emote names the role ("big m giver back").
            var on = On(parts, [key]).Where(part => part.Group != null).ToList();
            var own = on.Select(part => part.Whole ? string.Empty : part.Option.Name).Distinct().ToList();
            return own.Count == 1 && !IsOff(own[0]) && RoleWord().IsMatch(own[0]) ? (Name: own[0], Longer: own[0])
                : Labels(on) is [var label] ? (Name: label, Longer: on.Select(part => part.Group!.Name).Distinct().ToList() is [var group] ? group : label) : (Name: string.Empty, Longer: string.Empty);
        }).ToList();
        // "Giver" twice is told apart by the groups: "Giving (Vaginal)", "Giving (Blowjob)".
        return [.. told.Select((name, i) => Once(name.Name, other => other.Name) ? name.Name : Once(name.Longer, other => other.Longer) ? name.Longer : $"Role {i + 1}")];

        bool Once(string name, Func<(string Name, string Longer), string> of) => name.Length > 0 && told.Count(other => of(other) == name) == 1;
    }

    /// <summary>
    /// The same motion on several emotes, for whichever a body has: one role with variants, when that leaves as many as there are people.
    /// </summary>
    private static List<PairAnimation>? Motions(ModData mod, List<Part> parts, List<string> all, int people, Func<string, string?>? content)
    {
        if (people == 0 || all.Count <= people || content == null)
            return null;
        var rows = new List<(List<string> Keys, HashSet<string> Motions)>();
        foreach (var key in all)
        {
            var motions = Clips(parts, key).Select(clip => content(clip.Local) ?? clip.Local).ToHashSet();
            if (rows.Find(row => row.Motions.Overlaps(motions)) is { Keys: { } keys, Motions: { } known })
            {
                keys.Add(key);
                known.UnionWith(motions);
            }
            else
                rows.Add(([key], motions));
        }
        if (rows.Count != people)
            return null;
        // "Male" and "Female" where that tells them apart.
        var sexes = rows.Select(row => row.Keys.SelectMany(key => Clips(parts, key)).Select(clip => clip.Female).Distinct().ToList()).ToList();
        var told = sexes.TrueForAll(sex => sex.Count == 1) && sexes.DistinctBy(sex => sex[0]).Count() == people;
        return Rows(mod, null, parts, [.. rows.Select((row, i) => (told ? SexName(sexes[i][0]) : $"Role {i + 1}", row.Keys))], true);
    }

    /// <summary>
    /// One emote with one clip for men and another for women: a couple whose two halves are picked by the body. Clips by race or size within a
    /// sex are versions of one role, and so are all of a mod that is one side by its name.
    /// </summary>
    private static List<PairAnimation> TwoClips(ModData mod, List<Part> parts, string key, Func<string, string?>? content)
    {
        if (SideWord().IsMatch(mod.Name) || Labels(parts).Count > 0)
            return [];
        foreach (var part in parts)
            foreach (var clip in Clips([part], key).GroupBy(file => file.Key))
            {
                var clips = clip.Select(file => (file.Female, Content: content?.Invoke(file.Local) ?? file.Local)).Distinct().ToList();
                if (clips.Count != 2 || clips[0].Female == clips[1].Female || clips[0].Content == clips[1].Content)
                    return [];
            }
        return [Make(mod, null, key, [.. new[] { false, true }.Select(female =>
        {
            var role = Role(mod, SexName(female), key);
            role.Female = female;
            return role;
        })])];
    }

    /// <summary>The clips that play on on an emote, with whose they are.</summary>
    private static IEnumerable<(string Key, bool Female, string Local)> Clips(List<Part> parts, string key)
    {
        foreach (var (path, local) in parts.SelectMany(part => part.Option.Files))
            if (AnimPaths.Parse(path) is { } pap && AnimPaths.Family(pap.Key) == key && Race.Of(pap.Race) is { } race &&
                AnimPaths.PlaysOn(pap.Key))
                yield return (pap.Key, race.Female, local);
    }

    private static string SexName(bool female) => female ? "Female" : "Male";

    /// <summary>One emote for everyone, the role an option of a group: "I want to be: On Top / On Bottom", "1 / 2".</summary>
    private static List<PairAnimation> SameKey(ModData mod, List<Part> parts, string key)
    {
        foreach (var group in parts.Where(part => part.Group is { Kind: not GroupKind.Combining }).GroupBy(part => part.Group!))
        {
            var options = group.Select(part => part.Option.Name).Where(name => !IsOff(name)).Distinct().ToList();
            if (Versions(mod, group.Key, options, key) is { } versions)
                return versions;
            // "Back Actor: Female / Male" is one role with a version for each body.
            if (Said(group.Key.Name) is { } said && !IsPerson(said.Word) && options.TrueForAll(name => SexOnly().IsMatch(Plain(name))))
                continue;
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
