using System.Text.RegularExpressions;

namespace Plappy4ALL.Library;

/// <summary>
/// Tells the mods that hold emote files without being animation packs: copies made to use locked emotes, walking styles, job skills, and idles
/// that only replace the game's own. In doubt a mod is a pack: one that is shown too much is a click away from being excluded, one that is
/// missing is hard to find. No game access: the offline tests compile this file.
/// </summary>
internal static partial class PackFilter
{
    // The BypassEmote plugin writes a mod per character: "_BypassEmote_First_Last_4c8853bc", "Bypass Emote [First Last @ World]".
    [GeneratedRegex(@"^_?bypass\s?emote[_\s]|\b(emotes?[\s_-]*(bypass|unlock)(er|ed|s)?|(bypass|unlock)(er|ed|s)?[\s_-]*(all[\s_-]*)?emotes?)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Unlocker();

    // Skills, weapon skills and spells, in a job's own animation folder or the shared one.
    [GeneratedRegex(@"^chara/human/c\d{4}/animation/a\d{4}/bt_[^/]+/(ability|ws|magic|limitbreak)/")]
    private static partial Regex Combat();

    [GeneratedRegex(@"^chara/human/c\d{4}/animation/a\d{4}/bt_common/resident/(?!idle\.pap$)")]
    private static partial Regex Movement();

    [GeneratedRegex(@"\b(vfx|signboards?|expressions?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex AddOn();

    /// <summary>Whether a group of a big pack, by its name, only adds something to an emote.</summary>
    public static bool IsAddOn(string group) => AddOn().IsMatch(group);

    /// <summary>What the mod is instead of an animation pack, for the settings; null for a pack.</summary>
    public static string? Reason(ModData mod)
    {
        // Its copies of paired emotes would pass for partner animations.
        if (Unlocker().IsMatch(mod.Folder) || Unlocker().IsMatch(mod.Name))
            return "emote unlocker";
        if (RoleGuess.ReadsPaired(mod))
            return null;
        var clips = mod.AllOptions().SelectMany(option => option.Clips).ToList();
        if (clips.Count == 0)
            return null;
        var (combat, movement) = (0, 0);
        foreach (var path in mod.AllOptions().SelectMany(option => option.Files.Keys))
            if (Combat().IsMatch(path))
                combat++;
            else if (Movement().IsMatch(path))
                movement++;
        if (combat > clips.Count)
            return "job skills";
        // From here on only standing: a sit, a doze or an emote may be one side of a partner animation.
        if (clips.Exists(clip => AnimPaths.PoseOf(clip.Pap.Key).Posture != Posture.Stand))
            return null;
        if (movement > 0 && clips.TrueForAll(clip => clip.Family == "resident/idle"))
            return "movement pack";
        // One idle with nothing to choose. With options, or several idles, it may be made for two.
        return clips.DistinctBy(clip => clip.Family).Count() == 1 && mod.Groups.All(group => group.Options.Concat(group.Containers).All(option => option.Clips.Count == 0))
            ? "idle replacement" : null;
    }
}
