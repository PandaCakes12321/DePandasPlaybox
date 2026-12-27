using System.Text.Json;

namespace Plappy4ALL.Library;

internal enum GroupKind
{
    Single,
    Multi,
    Combining,
}

/// <summary>A playable body PAP of an option: where the game loads it, the emote it belongs to, whether it plays on, and the file in the mod.</summary>
internal readonly record struct ModClip(PapPath Pap, string Family, bool PlaysOn, string Local);

/// <summary>One option of a mod (or its default files): game path to the file inside the mod's folder.</summary>
internal sealed record ModOption(string Name, int Priority, IReadOnlyDictionary<string, string> Files)
{
    /// <summary>
    /// The body PAPs among <see cref="Files"/>, read from their paths once. A pack has tens of thousands of paths, and they are asked for while
    /// the game draws.
    /// </summary>
    public IReadOnlyList<ModClip> Clips { get; } = [.. Files.Select(file => (Pap: AnimPaths.Parse(file.Key), Local: file.Value)).Where(file => file.Pap != null)
        .Select(file => new ModClip(file.Pap!.Value, AnimPaths.Family(file.Pap.Value.Key), AnimPaths.PlaysOn(file.Pap.Value.Key), file.Local))];

    /// <summary>Whether it only gives sounds: "Sound Toggle - On", "Moan (Content)".</summary>
    public bool IsSound => sound ??= Clips.Count == 0 && Files.Keys.Any(path => path.EndsWith(".scd", StringComparison.Ordinal));
    private bool? sound;
}

/// <summary>An option group. For a combining group <see cref="Containers"/> are its 2^n combinations, indexed by the picked options' bits.</summary>
internal sealed record ModGroup(string Name, GroupKind Kind, int Priority, ulong Default, IReadOnlyList<ModOption> Options, IReadOnlyList<ModOption> Containers)
{
    /// <summary>The options the mod's author picked by default.</summary>
    public List<string> DefaultPicks() => Kind == GroupKind.Single
        ? Options.Count == 0 ? [] : [Options[(int)Math.Min(Default, (ulong)Options.Count - 1)].Name]
        : [.. Options.Where((_, i) => i < 64 && (Default >> i & 1) != 0).Select(option => option.Name)];

    /// <summary>The files the picked options give, the strongest first.</summary>
    public IEnumerable<ModOption> Active(IReadOnlyCollection<string> picks)
    {
        if (Kind == GroupKind.Combining)
        {
            var bits = 0;
            for (var i = 0; i < Options.Count && i < 30; i++)
                if (picks.Contains(Options[i].Name))
                    bits |= 1 << i;
            return bits < Containers.Count ? [Containers[bits]] : [];
        }
        var picked = Options.Where(option => picks.Contains(option.Name));
        return Kind == GroupKind.Single ? picked.Take(1) : picked.OrderByDescending(option => option.Priority);
    }
}

/// <summary>
/// The files of a Penumbra mod, read from its meta.json (file version 4: everything in one file). Nothing is written. No game access: the
/// offline tests compile this file.
/// </summary>
internal sealed record ModData(string Folder, string Name, string Author, ModOption Default, IReadOnlyList<ModGroup> Groups)
{
    private static readonly JsonDocumentOptions Lenient = new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    /// <summary>Every set of files in the mod: its options, the combinations of its combining groups, and what is always on.</summary>
    public IEnumerable<ModOption> AllOptions() => Groups.SelectMany(group => group.Options.Concat(group.Containers)).Append(Default);

    public bool HasAnimations() => AllOptions().Any(option => option.Clips.Count > 0);

    /// <summary>The mod in <paramref name="directory"/>; null for one in a layout older than Penumbra 1.7's.</summary>
    public static ModData? Load(string directory)
    {
        using var stream = File.OpenRead(Path.Combine(directory, "meta.json"));
        using var document = JsonDocument.Parse(stream, Lenient);
        return Read(Path.GetFileName(Path.TrimEndingDirectorySeparator(directory)), document.RootElement);
    }

    public static ModData? Read(string folder, JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || Number(root, "FileVersion") != 4)
            return null;
        var groups = new List<ModGroup>();
        if (root.TryGetProperty("Groups", out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var node in list.EnumerateArray())
                if (Group(node) is { } group)
                    groups.Add(group);
        var files = root.TryGetProperty("DefaultData", out var data) ? Files(data) : new Dictionary<string, string>();
        return new ModData(folder, Text(root, "Name") is { Length: > 0 } name ? name : folder, Text(root, "Author"), new ModOption("Default", 0, files), groups);
    }

    private static ModGroup? Group(JsonElement node)
    {
        GroupKind? kind = Text(node, "Type") switch
        {
            "Single" or "" => GroupKind.Single,
            "Multi" => GroupKind.Multi,
            "Combining" => GroupKind.Combining,
            _ => null,
        };
        if (kind is not { } known)
            return null;
        var settings = node.TryGetProperty("DefaultSettings", out var picks) && picks.ValueKind == JsonValueKind.Number && picks.TryGetUInt64(out var value) ? value : 0;
        return new ModGroup(Text(node, "Name"), known, Number(node, "Priority"), settings, Options(node, "Options"),
            known == GroupKind.Combining ? Options(node, "Containers") : []);
    }

    private static List<ModOption> Options(JsonElement node, string property)
    {
        var options = new List<ModOption>();
        if (node.TryGetProperty(property, out var list) && list.ValueKind == JsonValueKind.Array)
            foreach (var option in list.EnumerateArray())
                options.Add(new ModOption(Text(option, "Name"), Number(option, "Priority"), Files(option)));
        return options;
    }

    private static Dictionary<string, string> Files(JsonElement node)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        if (node.ValueKind == JsonValueKind.Object && node.TryGetProperty("Files", out var list) && list.ValueKind == JsonValueKind.Object)
            foreach (var file in list.EnumerateObject())
                if (file.Value.ValueKind == JsonValueKind.String && file.Value.GetString() is { Length: > 0 } local)
                    files[AnimPaths.Normalize(file.Name)] = local;
        return files;
    }

    private static string Text(JsonElement node, string property) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : string.Empty;

    private static int Number(JsonElement node, string property) =>
        node.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : 0;
}
