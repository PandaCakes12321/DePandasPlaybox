using Dalamud.Configuration;

namespace Plappy4ALL;

/// <summary>Whose body the partner Plappy4ALL spawns in GPose is copied from.</summary>
public enum PartnerSource
{
    You,
    Target,
}

[Serializable]
public sealed class Configuration : IPluginConfiguration
{
    public const float MinTile = 110, MaxTile = 260;

    public int Version { get; set; } = 1;

    public float Tile { get; set; } = 150;
    public float Sidebar { get; set; } = 170;
    public float Details { get; set; } = 300;

    /// <summary>Move the wireframes all the time, rather than only under the mouse.</summary>
    public bool MoveWires { get; set; }

    /// <summary>Do the emote or pose for real when you have it, so people without Plappy4ALL see it too.</summary>
    public bool RealEmotes { get; set; } = true;

    /// <summary>Start an emote that plays once over and over, rather than end with it. Whoever starts it decides for everyone.</summary>
    public bool Repeat { get; set; }

    /// <summary>Move onto the host's spot with Simple Heels, so everyone sees you there.</summary>
    public bool LineUp { get; set; } = true;

    /// <summary>Pick the DPS that goes with an animation from its clips, unless it was set by hand.</summary>
    public bool AutoDps { get; set; } = true;

    /// <summary>The folders in Penumbra's mod list with partner animations, commas between them, a # where the number of people is.</summary>
    public string PartnerFolders { get; set; } = Library.PeopleHint.Default;

    /// <summary>Restrict animation discovery to the selected Penumbra mod folders.</summary>
    public bool ScanSelectedOnly { get; set; }

    public List<string> ScanMods { get; set; } = [];

    /// <summary>Mods excluded from scanning until the user restores them.</summary>
    public List<string> ExcludedScanMods { get; set; } = [];

    /// <summary>Leave out mods with emotes that aren't animation packs: emote unlockers, movement packs, job skills, single idles.</summary>
    public bool SkipOtherMods { get; set; } = true;

    /// <summary>Mods to scan although they don't look like animation packs.</summary>
    public List<string> KeptScanMods { get; set; } = [];

    /// <summary>Known mod folders, retained so excluded mods remain visible after restarting.</summary>
    public List<string> KnownScanMods { get; set; } = [];

    public int ScanCatalogVersion { get; set; }

    public bool IsScanExcluded(string folder) => ExcludedScanMods.Contains(folder, StringComparer.OrdinalIgnoreCase);

    public void SetScanExcluded(string folder, bool excluded)
    {
        ExcludedScanMods.RemoveAll(name => string.Equals(name, folder, StringComparison.OrdinalIgnoreCase));
        if (excluded)
            ExcludedScanMods.Add(folder);
    }

    public void RenameScanMod(string from, string to)
    {
        foreach (var list in new[] { ScanMods, ExcludedScanMods, KeptScanMods, KnownScanMods })
            for (var i = 0; i < list.Count; i++)
                if (string.Equals(list[i], from, StringComparison.OrdinalIgnoreCase))
                    list[i] = to;
    }

    public PartnerSource Partner { get; set; }

    /// <summary>The Glamourer design a spawned partner wears; empty for the look they were copied with.</summary>
    public Guid Design { get; set; }

    /// <summary>Where in the clip a picture is taken, from 0 to 1.</summary>
    public float PictureAt { get; set; } = .35f;

    /// <summary>Seconds hair and clothes get to settle before a picture.</summary>
    public float PictureWait { get; set; } = .8f;
}
