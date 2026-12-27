using System.Text.RegularExpressions;

namespace Plappy4ALL.Library;

/// <summary>The files one person needs for their role.</summary>
/// <param name="Key">The timeline that plays on, with its part: <c>emote/s_pose01_loop</c>.</param>
/// <param name="Paps">The role's own PAPs (the loop, and its start when the mod has one) by timeline key, as full paths on disk.</param>
/// <param name="Extra">Sounds, effects and props the mod's timelines use: game path to full path on disk.</param>
/// <param name="Picked">The option the PAP came from, for the details.</param>
internal sealed record RoleFiles(string Key, IReadOnlyDictionary<string, string> Paps, IReadOnlyDictionary<string, string> Extra, string Picked)
{
    public string Main => Paps[Key];
}

/// <summary>
/// Picks a mod's options for whoever plays a role: the ones the user fixed, else the one whose name fits their body and their partner's
/// ("Miqo F with Big M"), else what the user's collection has on, else the author's default. No game access: the offline tests compile this file.
/// </summary>
internal static partial class OptionPick
{
    [GeneratedRegex(@"[a-z]+|\d+")]
    private static partial Regex Word();

    // The part of a name after these is about the partner: "Miqo F with Big M", "Tall F x Big M".
    [GeneratedRegex(@"\b(with|x|vs|and|hugging)\b(.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex Partner();

    /// <summary>
    /// The files for <paramref name="role"/> on a body of <paramref name="race"/>; null when the mod has none that body can play.
    /// </summary>
    /// <param name="root">The mod's folder on disk.</param>
    /// <param name="partner">The other person's race, or null when it isn't known.</param>
    /// <param name="current">The options on in the user's collection, by group; null when the mod isn't on there.</param>
    public static RoleFiles? Files(ModData mod, string root, AnimRole role, Race race, Race? partner, IReadOnlyDictionary<string, List<string>>? current)
    {
        var keys = role.Keys();
        var picks = mod.Groups.ToDictionary(group => group, group => Fixed(role, group) ?? Current(current, group) ?? group.DefaultPicks());
        ModOption? best = null;
        ModGroup? bestGroup = null;
        var bestScore = float.NegativeInfinity;
        foreach (var group in mod.Groups)
        {
            var containers = group.Kind == GroupKind.Combining ? group.Containers : group.Options;
            var active = group.Active(picks[group]).ToList();
            foreach (var option in containers)
            {
                if (!HasLoop(option))
                    continue;
                // A combination has no name to go by: only the one picked counts.
                if (group.Kind == GroupKind.Combining && !active.Contains(option))
                    continue;
                var score = Score($"{group.Name} {option.Name}", race, partner);
                if (Fixed(role, group) is { } pinned)
                    score += pinned.Contains(option.Name) ? 1000 : -1000;
                else if (RoleGuess.IsOff(option.Name))
                    score -= 3;
                if (active.Contains(option))
                    score += .5f;
                if (score > bestScore)
                    (best, bestGroup, bestScore) = (option, group, score);
            }
        }

        var sources = new List<ModOption>();
        if (best != null)
            sources.Add(best);
        sources.Add(mod.Default);
        var ordered = mod.Groups.Select((group, i) => (Group: group, Index: i)).OrderByDescending(row => row.Group.Priority).ThenByDescending(row => row.Index).ToList();
        // The clip that leads in may be in an option of its own. One with a loop too is another version of the role, and its lead-in goes with that.
        var leads = ordered.SelectMany(row => (row.Group == bestGroup ? new[] { best! } : []).Concat(row.Group.Active(picks[row.Group]).Where(option => !HasLoop(option)))).Append(mod.Default).ToList();
        var paps = Paps(sources, leads, keys, race, role.Female);
        if (paps == null)
            return null;

        var extra = new Dictionary<string, string>(StringComparer.Ordinal);
        // Sounds often are options of the same group as the animation, which has only that one picked: they are gone through on their own.
        var byHand = ordered.Where(row => role.Sounds.ContainsKey(row.Group.Name)).Select(row => row.Group).ToList();
        var strongest = byHand.SelectMany(group => group.Active(role.Sounds[group.Name]).Where(option => option.IsSound))
            .Concat(best == null ? [] : new[] { best })
            .Concat(ordered.Where(row => row.Group != bestGroup).SelectMany(row => row.Group.Active(picks[row.Group]).Where(option => !option.IsSound || !byHand.Contains(row.Group))))
            .Concat(ordered.Where(row => row.Group.Kind == GroupKind.Multi && !byHand.Contains(row.Group) && Fixed(role, row.Group) is not { Count: 0 })
                .SelectMany(row => row.Group.Active(Current(current, row.Group) ?? row.Group.DefaultPicks()).Where(option => option.IsSound)))
            .Append(mod.Default);
        foreach (var option in strongest)
            foreach (var (path, local) in option.Files)
                if (IsExtra(path))
                    extra.TryAdd(path, Full(root, local));
        // One that is off may still be on in the collection: the game's own file goes over it, or none where the game has none.
        foreach (var path in byHand.SelectMany(group => group.Options).Where(option => option.IsSound).SelectMany(option => option.Files.Keys))
            if (path.EndsWith(".scd", StringComparison.Ordinal))
                extra.TryAdd(path, path);
        return new RoleFiles(paps.Value.Key, paps.Value.Files.ToDictionary(pair => pair.Key, pair => Full(root, pair.Value)), extra,
            best == null ? string.Empty : $"{bestGroup!.Name}: {best.Name}");

        bool HasLoop(ModOption option)
        {
            foreach (var clip in option.Clips)
                if (clip.PlaysOn && keys.Contains(clip.Family))
                    return true;
            return false;
        }
    }

    /// <summary>The sounds, effects and props that go with one PAP of a mod: those of the option that has it, then the ones always on.</summary>
    /// <param name="file">The PAP's full path.</param>
    public static Dictionary<string, string> Extras(ModData mod, string root, string file)
    {
        var extra = new Dictionary<string, string>(StringComparer.Ordinal);
        var owner = mod.Groups.SelectMany(group => group.Kind == GroupKind.Combining ? group.Containers : group.Options)
            .FirstOrDefault(option => option.Files.Any(entry => string.Equals(Full(root, entry.Value), file, StringComparison.OrdinalIgnoreCase)));
        foreach (var option in owner == null ? [mod.Default] : new[] { owner, mod.Default })
            foreach (var (path, local) in option.Files)
                if (IsExtra(path))
                    extra.TryAdd(path, Full(root, local));
        return extra;
    }

    /// <summary>The groups that choose this role's clip, for the editor's pickers.</summary>
    public static List<ModGroup> GroupsOf(ModData mod, string key) =>
        [.. mod.Groups.Where(group => (group.Kind == GroupKind.Combining ? group.Containers : group.Options).Any(option => Plays(option, key)))];

    /// <summary>The groups with sounds to choose for this role: the ones its clip is in, and those that are about nothing but sounds.</summary>
    public static List<ModGroup> SoundsOf(ModData mod, string key) => [.. mod.Groups.Where(group => group.Kind != GroupKind.Combining && group.Options.Any(option => option.IsSound) &&
        (group.Options.All(option => option.Clips.Count == 0) || group.Options.Any(option => Plays(option, key))))];

    /// <summary>How well an option's name fits the person and their partner; 0 when it names neither.</summary>
    public static float Score(string name, Race race, Race? partner)
    {
        var text = name.ToLowerInvariant();
        var theirs = string.Empty;
        if (Partner().Match(text) is { Success: true } split)
        {
            theirs = split.Groups[2].Value;
            text = text[..split.Index];
        }
        return Fit(text, race) + (partner == null || theirs.Length == 0 ? 0 : Fit(theirs, partner) * .5f);
    }

    // The words that tell a body: sex, then size.
    private static readonly string[] Female = ["f", "female", "fem", "woman", "girl", "females", "ff"], Male = ["m", "male", "masc", "man", "boy", "males", "mm"],
        Standard = ["standard", "normal", "average"], Tall = ["tall", "talls"], Big = ["big", "large", "huge"], Small = ["small", "short", "tiny", "smol"];

    /// <summary>Whether a word of a name only says whose body it is for.</summary>
    public static bool IsBody(string word) => word.ToLowerInvariant() is var lower &&
        (Female.Contains(lower) || Male.Contains(lower) || Standard.Contains(lower) || Tall.Contains(lower) || Big.Contains(lower) || Small.Contains(lower) || Race.All.Any(race => race.Words.Contains(lower)));

    private static float Fit(string text, Race race)
    {
        var words = Word().Matches(text).Select(match => match.Value).ToHashSet();
        var score = 0f;
        var races = Race.All.Where(each => each.Words.Any(word => word.Length > 2 && words.Contains(word)) || each.Words.Contains("au") && words.Contains("au") && words.Contains("ra")).ToList();
        if (races.Count > 0)
            score += races.Any(each => each.Words == race.Words || each.Words.SequenceEqual(race.Words)) ? 6 : -6;
        var female = words.Overlaps(Female);
        var male = words.Overlaps(Male);
        if (female != male)
            score += female == race.Female ? 1 : -4;
        var sizes = new HashSet<BodySize>();
        if (words.Overlaps(Standard))
            sizes.Add(BodySize.Standard);
        if (words.Overlaps(Tall))
            sizes.Add(BodySize.Tall);
        if (words.Overlaps(Big))
            sizes.Add(BodySize.Big);
        if (words.Overlaps(Small))
            sizes.Add(BodySize.Small);
        if (sizes.Count > 0 && races.Count == 0)
            score += sizes.Contains(race.Size) ? 3 : -2;
        return score;
    }

    private static List<string>? Fixed(AnimRole role, ModGroup group) => role.Options.GetValueOrDefault(group.Name);

    private static List<string>? Current(IReadOnlyDictionary<string, List<string>>? current, ModGroup group) => current?.GetValueOrDefault(group.Name);

    private static bool Plays(ModOption option, string key) =>
        option.Clips.Any(clip => clip.Family == key);

    /// <summary>
    /// The role's PAPs in <paramref name="sources"/>, strongest first, as made for the body nearest to <paramref name="race"/>: its own, else
    /// one of its sex and size, else of its sex, else any. The clip's header names the body it was made on, so the game converts the rest.
    /// Among several timelines, the one with the nearest clip.
    /// </summary>
    /// <param name="leads">Where the clip that leads into it may be, strongest first.</param>
    /// <param name="female">Whose clips to pick from, whatever the body; null for all.</param>
    private static (string Key, Dictionary<string, string> Files)? Paps(List<ModOption> sources, List<ModOption> leads, List<string> keys, Race race, bool? female)
    {
        foreach (var source in sources)
        {
            var all = Clips(source).FindAll(file => file.PlaysOn);
            var (key, found) = keys.Select(key => (Key: key, Files: all.FindAll(file => file.Family == key))).Where(each => each.Files.Count > 0)
                .OrderByDescending(each => each.Files.Max(file => Closeness(file.Pap.Race))).FirstOrDefault();
            if (found == null)
                continue;
            // The standing version of an emote before its sitting one.
            var loop = found.Select(file => file.Pap.Key).Distinct()
                .OrderByDescending(each => AnimPaths.BaseKey(each) == key).ThenByDescending(each => each.EndsWith("_loop", StringComparison.Ordinal)).ThenBy(each => each, StringComparer.Ordinal)
                .First();
            var files = new Dictionary<string, string>(StringComparer.Ordinal) { [loop] = Nearest(found, loop)! };
            var start = AnimPaths.BaseKey(loop) + "_start";
            if (leads.Select(option => Nearest(Clips(option), start)).FirstOrDefault(file => file != null) is { } lead)
                files[start] = lead;
            return (loop, files);
        }
        return null;

        List<ModClip> Clips(ModOption option) => [.. option.Clips.Where(file => female == null || Race.Of(file.Pap.Race)?.Female == female)];

        string? Nearest(List<ModClip> found, string wanted) => found.Where(file => file.Pap.Key == wanted)
            .OrderByDescending(file => Closeness(file.Pap.Race)).ThenBy(file => file.Pap.Race, StringComparer.Ordinal).Select(file => file.Local).FirstOrDefault();

        int Closeness(string code) => code == race.Code ? 4
            : Race.Of(code) is not { } other ? 0
            : (other.Female == race.Female ? 2 : 0) + (other.Size == race.Size ? 1 : 0);
    }

    /// <summary>
    /// What an animation's timelines may use besides the body clip. Gear, bodies, faces and skeletons stay out: those would change the look,
    /// not the animation.
    /// </summary>
    private static bool IsExtra(string path) => Path.GetExtension(path) switch
    {
        ".tmb" or ".scd" or ".avfx" or ".atex" => true,
        ".mdl" or ".mtrl" or ".tex" => path.StartsWith("vfx/", StringComparison.Ordinal) || path.StartsWith("chara/weapon/", StringComparison.Ordinal) ||
            path.StartsWith("bgcommon/", StringComparison.Ordinal),
        _ => false,
    };

    private static string Full(string root, string local) => Path.GetFullPath(Path.Combine(root, local.Replace('/', '\\')));
}
