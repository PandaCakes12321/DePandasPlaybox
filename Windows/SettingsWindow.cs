using System.Numerics;
using Dalamud.Bindings.ImGui;
using LinkUi;
using Plappy4ALL.Game;

namespace Plappy4ALL.Windows;

internal sealed class SettingsWindow : ToolWindow
{
    private readonly Configuration config;
    private readonly Action save, rescan;
    private readonly GlamourerLink glamourer;
    private readonly SlappyLink slappy;
    private readonly HeelsLink heels;
    private readonly ModLibrary mods;
    private List<(Guid Id, string Name)> designs = [];
    private string search = string.Empty;
    private string modSearch = string.Empty;
    private List<string> names = [];
    private (IReadOnlyList<string>, int, int, string) namesFrom = ([], -1, 0, string.Empty);

    public SettingsWindow(Configuration config, Action save, Action rescan, ModLibrary mods, GlamourerLink glamourer, SlappyLink slappy, HeelsLink heels) : base("Plappy4ALL settings###plappy4all-settings")
    {
        (this.config, this.save, this.rescan, this.mods, this.glamourer, this.slappy, this.heels) = (config, save, rescan, mods, glamourer, slappy, heels);
        Size = new Vector2(440, 440);
        SizeCondition = ImGuiCond.FirstUseEver;
    }

    public override void OnOpen() => designs = glamourer.Designs();

    protected override void DrawContent()
    {
        Ui.SectionHeader("Playing");
        Check("Use your real emotes and poses", config.RealEmotes, on => config.RealEmotes = on,
            "Your character does the emote or pose for real when you have it, so everyone around sees it. Off, it only plays for people with Plappy4ALL.");
        Check("Repeat emotes that play once", config.Repeat, on => config.Repeat = on,
            "An animation on an emote that doesn't loop ends with it. On, it starts over until somebody stops it. Whoever starts an animation decides for everyone. In GPose it always starts over.");
        Check("Line up with Simple Heels", config.LineUp, on => config.LineUp = on,
            "When you join someone, your Simple Heels temporary offset moves you onto their spot, and your sync plugin shows it to everyone. Off, only those taking part see you there.");
        if (config.LineUp && !heels.Ready)
            Ui.Hint("Simple Heels isn't running.");
        Check("Pick the DPS automatically", config.AutoDps, on => config.AutoDps = on,
            "Plappy4ALL sees in an animation who gives, who receives and where, and has Slappy & Grabby start that DPS with it. Slappy asks your partner by its own DPS permission. Off, only what you set with Edit roles starts.");
        Ui.HintWrapped(slappy.Ready
            ? "Who may play animations with you is set in Slappy & Grabby: Animation sync, for everyone and for each pair."
            : "Playing with others needs Slappy & Grabby with animation sync. Its permissions decide who may ask you.");

        ImGui.Spacing();
        Ui.SectionHeader("Finding animations");
        var folders = config.PartnerFolders;
        if (Ui.LabeledInput("Partner folders", "##partner-folders", ref folders, 200, "Go by the mods' names",
                "Mods in these folders of Penumbra's mod list are partner animations, whatever they are called. # is the number of people: #P is 2P, 3P and so on, and 1P is for one. Commas go between several. Mods anywhere else go by their names."))
            config.PartnerFolders = folders;
        if (ImGui.IsItemDeactivatedAfterEdit())
        {
            save();
            rescan();
        }
        DrawScanSelection();

        ImGui.Spacing();
        Ui.SectionHeader("Previews");
        Check("Always move the wireframes", config.MoveWires, on => config.MoveWires = on, "Off, a wireframe moves while the mouse is on it.");
        var at = config.PictureAt * 100;
        Ui.Label("Picture taken at", "How far into the animation a GPose picture is taken.");
        if (Ui.Slider("##picture-at", ref at, 0, 100, "0 %"))
            config.PictureAt = at / 100;
        SaveAfterEdit();
        var wait = config.PictureWait;
        Ui.Label("Settle time", "Seconds hair and clothes get to settle before a picture.");
        if (Ui.Slider("##picture-wait", ref wait, .2f, 5, "0.0 s"))
            config.PictureWait = wait;
        SaveAfterEdit();

        ImGui.Spacing();
        Ui.SectionHeader("Partner in GPose");
        var source = (int)config.Partner;
        if (Ui.LabeledCombo("Copied from", "##partner", ref source, ["You", "Your target"], "Whose body and mods the added partner has."))
        {
            config.Partner = (PartnerSource)source;
            save();
        }
        Ui.Label("Glamourer design", "A design the added partner wears over that.");
        ImGui.SetNextItemWidth(-1);
        var design = designs.Find(each => each.Id == config.Design).Name;
        if (ImGui.BeginCombo("##design", config.Design == Guid.Empty ? "None" : design ?? "A design that is gone"))
        {
            Ui.SearchBox("##design-search", ref search, "Search designs");
            if (ImGui.Selectable("None", config.Design == Guid.Empty))
                SetDesign(Guid.Empty);
            foreach (var each in designs)
                if (each.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) && ImGui.Selectable($"{each.Name}##{each.Id}", each.Id == config.Design))
                    SetDesign(each.Id);
            ImGui.EndCombo();
        }
    }

    private void DrawScanSelection()
    {
        var selectedOnly = config.ScanSelectedOnly;
        if (Ui.Checkbox("Scan selected mods only", ref selectedOnly))
        {
            config.ScanSelectedOnly = selectedOnly;
            save();
            rescan();
        }
        Ui.Tooltip("Choose which Penumbra mods appear in the animation library.");
        var skip = config.SkipOtherMods;
        if (Ui.Checkbox("Skip mods that aren't animation packs", ref skip))
        {
            config.SkipOtherMods = skip;
            Changed();
        }
        Ui.Tooltip("Leaves out emote unlockers such as BypassEmote, movement packs, job skill mods and single idles. Mods in a partner folder, and mods you starred, sorted or edited something of, always stay. Tick a skipped mod below to keep it.");
        Ui.SearchBox("##scan-mod-search", ref modSearch, "Search animation mods");
        if (selectedOnly && ImGui.Button("Select all"))
        {
            config.ScanMods = [.. mods.Available];
            Changed();
        }
        if (selectedOnly)
        {
            ImGui.SameLine();
            if (ImGui.Button("Clear selection"))
            {
                config.ScanMods.Clear();
                Changed();
            }
        }
        var skipped = mods.Skipped;
        ImGui.TextUnformatted($"{config.ExcludedScanMods.Count} mods excluded, {skipped.Count} skipped");
        Ui.Hint("Right-click a mod to exclude or restore it.");
        if (ImGui.BeginChild("##scan-mod-list", new Vector2(0, 180), true))
        {
            // Sorted again only when something in it changed, not every frame.
            var from = (mods.Available, config.KnownScanMods.Count, config.ScanCatalogVersion, modSearch);
            if (namesFrom != from)
                (namesFrom, names) = (from, [.. mods.Available.Concat(config.ScanCatalogVersion >= 1 ? config.KnownScanMods : []).Distinct(StringComparer.OrdinalIgnoreCase)
                    .Where(name => name.Contains(modSearch, StringComparison.CurrentCultureIgnoreCase)).Order(StringComparer.CurrentCultureIgnoreCase)]);
            foreach (var name in names)
            {
                var excluded = config.IsScanExcluded(name);
                var reason = excluded ? "excluded" : skipped.GetValueOrDefault(name);
                var selected = reason == null && (!selectedOnly || config.ScanMods.Contains(name, StringComparer.OrdinalIgnoreCase));
                if (ImGui.Checkbox($"{name}{(reason == null ? "" : excluded ? " (excluded)" : $" (skipped: {reason})")}###scan-{name}", ref selected))
                {
                    SetIncluded(name, selected);
                    Changed();
                }
                if (ImGui.BeginPopupContextItem("##scan-exclusion"))
                {
                    if (ImGui.MenuItem(excluded ? "Restore to scan" : "Exclude from scan"))
                    {
                        SetIncluded(name, excluded);
                        Changed();
                    }
                    ImGui.EndPopup();
                }
            }
        }
        ImGui.EndChild();

        void Changed()
        {
            save();
            rescan();
        }

        void SetIncluded(string name, bool included)
        {
            config.SetScanExcluded(name, !included);
            if (included && mods.Skipped.ContainsKey(name) && !config.KeptScanMods.Contains(name, StringComparer.OrdinalIgnoreCase))
                config.KeptScanMods.Add(name);
            if (selectedOnly && included && !config.ScanMods.Contains(name, StringComparer.OrdinalIgnoreCase))
                config.ScanMods.Add(name);
        }
    }

    private void SetDesign(Guid design)
    {
        config.Design = design;
        save();
    }

    private void Check(string label, bool value, Action<bool> set, string help)
    {
        if (Ui.Checkbox(label, ref value))
        {
            set(value);
            save();
        }
        Ui.Tooltip(help);
    }

    private void SaveAfterEdit()
    {
        if (ImGui.IsItemDeactivatedAfterEdit())
            save();
    }

    public override void OnClose() => save();
}
