namespace Plappy4ALL.Windows;

/// <summary>One change; a highlight is one of the main changes of its release.</summary>
internal sealed record ChangelogEntry(string Text, bool Highlight);

internal sealed record ChangelogRelease(string Version, IReadOnlyList<ChangelogEntry> Entries);

/// <summary>
/// What changed in each release, newest first; <see cref="ChangelogWindow"/> shows it. No game access: the offline tests compile this file, and
/// check that the newest release is the csproj's version.
/// </summary>
internal static class Changelog
{
    public static IReadOnlyList<ChangelogRelease> Releases { get; } =
    [
        new("1.0.5",
        [
            Highlight("Partners Plappy4ALL adds to GPose can be dressed and edited in Glamourer: each is someone of their own, with all your mods to wear. Before, they lost their mods, or changed along with you."),
            Highlight("Each role has a DPS choice beside who plays it: Auto, Gives, Receives or No DPS. Who gives gets the nearest hole."),
            Highlight("Dom and Sub in an animation's name count: where the animation leaves it open, the Dom starts the DPS in the nearest hole. The roles show which one they are."),
            Entry("Testing and stable are one plugin again: right-click Plappy4ALL in the plugin installer to receive testing versions. Turn the separate testing one off first; its settings and library come along."),
        ]),
        new("1.0.4",
        [
            Highlight("A mod's sounds can be chosen: Edit roles has a Sounds list for each role, with Off, or any of the mod's sounds."),
            Highlight("Slappy & Grabby's DPS speed and climax change the animation while it plays, with a Slappy that supports it. Emotes that play once keep their speed."),
            Highlight("Actors other plugins spawned can be partners: pick one of Slappy & Grabby's or Brio's in the partner list, in GPose or, for Slappy's, outside it. It goes back to where it was afterwards."),
            Highlight("Not every role has to be filled any more: pick whoever is there, and the roles with nobody are left out."),
            Highlight("Slappy & Grabby's Stop button now ends an animation of Plappy4ALL's, whichever version of Slappy you have. /plappy works as well."),
            Highlight("Every Slappy & Grabby with animation sync now sees Plappy4ALL as installed. Its internal name changed for that, so it has to be installed once more and the old one turned off; settings and library come along. It can't be installed beside the original Plappy."),
        ]),
        new("1.0.2",
        [
            Highlight("Less stutter: big packs are read once instead of again for every preview and once a second, and previews, skeletons and the log are worked on beside the game rather than in its frames."),
            Highlight("Mods that aren't animation packs are left out: emote unlockers such as BypassEmote, movement packs, job skills and single idles. The settings show what was skipped and why, and a tick brings one back."),
            Entry("Looking through your mods again only reads what changed. The refresh button reads everything."),
            Entry("The effects and signs of a big pack no longer show up as partner animations."),
            Entry("/plap debug lists the people connected in Slappy & Grabby and whether their Plappy answers."),
        ]),
        new("1.0.1",
        [
            Highlight("Many more partner animations are found: Plappy4ALL now goes by your Penumbra folders too (2P, 3P and so on), not only by the mods' names. Set yours under Partner folders in the settings."),
            Highlight("Without a chair or bed, or without the emote unlocked, your character sits on the ground and the animation plays there, so people around you see it too."),
            Highlight("Partners who would face away from each other are turned around automatically. Change it with Facing under Edit roles."),
            Entry("Roles are guessed better: a pair split over two mods, or a male and a female version on one emote. If a mod has a role on several emotes, you can pick which one plays."),
            Entry("The partner list shows whoever can take part first, and says what the others need. Playing with others needs Slappy & Grabby 0.1.1874 or newer."),
            Entry("Fixed: Moving yourself with Simple Heels moved your partners too."),
            Entry("Fixed: Some emotes you have unlocked weren't found."),
        ]),
        new("1.0.0",
        [
            Highlight("The first version: a library of the partner animations in your Penumbra mods, with moving previews, favorites, categories and search."),
            Highlight("Play one with your partners: lined up, and started at the same moment for everyone. This needs Slappy & Grabby on both sides."),
            Highlight("Play one in GPose with partners Plappy4ALL adds there."),
            Entry("If your partner doesn't have the mod, the sync plugin you both use sends them the animation."),
            Entry("An animation can start Slappy & Grabby's DPS and end it when it ends. Plappy4ALL picks who gives and who receives, or you set it under Edit roles."),
            Entry("Move and turn your character with arrows and a ring, and keep the position with the animation. This needs Simple Heels."),
        ]),
    ];

    private static ChangelogEntry Entry(string text) => new(text, false);

    private static ChangelogEntry Highlight(string text) => new(text, true);
}
