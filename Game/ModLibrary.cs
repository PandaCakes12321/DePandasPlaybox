using System.Collections.Concurrent;
using System.Security.Cryptography;
using Dalamud.Plugin.Services;
using Plappy4ALL.Library;

namespace Plappy4ALL.Game;

/// <summary>
/// The animation mods in Penumbra's folder, read off the framework thread, and their PAPs by content, which is how a partner's copy of a file
/// is found: the same mod may have another folder, name or options there. Only reads.
/// </summary>
internal sealed class ModLibrary(Configuration config, PenumbraLink penumbra, IFramework framework, IPluginLog log, DiagnosticFile diagnostics) : IDisposable
{
    // A burst of changes (an import, a mass delete) is one scan.
    private const int Settle = 1500;
    // Penumbra looks through all its mods for each one it is asked about: this many a frame.
    private const int Batch = 100;

    private readonly CancellationTokenSource stop = new();
    private Dictionary<string, ModData> mods = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, HashSet<string>> skeletons = [];
    private volatile Dictionary<long, List<string>>? sizes;
    private Dictionary<string, PeopleHint> hints = new(StringComparer.OrdinalIgnoreCase);
    private Task? scan, index, check;
    private long wanted;
    private int generation;
    private bool scanned;
    private volatile string[] available = [];
    private volatile string[] installed = [];
    private volatile IReadOnlyDictionary<string, string> skipped = new Dictionary<string, string>();
    // By folder, for as long as its meta.json is the same. Only the scan touches these, and there is one at a time.
    private readonly Dictionary<string, (long Length, long Written, bool Animated, string? Reason, ModData? Mod)> catalog = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (ModData Mod, PeopleHint? Hint, List<PairAnimation> Animations)> guessed = new(StringComparer.OrdinalIgnoreCase);
    private volatile bool afresh;
    // Hashes of files, by what tells a file from its last version.
    private static readonly ConcurrentDictionary<(string File, long Length, long Written), string> Hashes = new();

    public IReadOnlyList<string> Available => available;
    public IReadOnlyList<string> Installed => installed;

    /// <summary>The mods with emotes that aren't animation packs, by folder, with what they are instead (<see cref="PackFilter"/>).</summary>
    public IReadOnlyDictionary<string, string> Skipped => skipped;

    public bool Scanning => scan is { IsCompleted: false };

    /// <summary>Why the last scan found nothing, or null.</summary>
    public string? Problem { get; private set; }

    public string? Root { get; private set; }

    /// <summary>A scan's animations, on the framework thread; null when they are the same as before.</summary>
    public event Action<List<PairAnimation>?>? Scanned;

    /// <summary>The mod folders the user has something set on: never skipped. Asked for on the framework thread.</summary>
    public Func<IReadOnlySet<string>>? InUse { get; set; }

    /// <summary>The mod folder changed (any thread): scan once it has settled.</summary>
    public void Changed() => Interlocked.Exchange(ref wanted, Environment.TickCount64 + Settle);

    /// <summary>Reads every mod again, also those that look the same: a file inside one may have been swapped.</summary>
    public void Refresh()
    {
        afresh = true;
        Interlocked.Exchange(ref wanted, Environment.TickCount64);
    }

    /// <summary>Scans again when a mod was moved into or out of a partner folder: Penumbra doesn't tell.</summary>
    public void Recheck()
    {
        var (known, before, folders) = (mods, hints, config.PartnerFolders);
        if (!penumbra.Ready || Scanning || check is { IsCompleted: false } || known.Count == 0)
            return;
        check = Task.Run(async () =>
        {
            var now = await Hints(known.Keys, folders).ConfigureAwait(false);
            if (penumbra.Ready && ReferenceEquals(known, mods) && known.Keys.Any(mod => now.GetValueOrDefault(mod) != before.GetValueOrDefault(mod)))
                Changed();
        }, stop.Token);
    }

    public ModData? Mod(string folder) => mods.GetValueOrDefault(folder);

    /// <summary>The files any mod has for a race's skeleton (its game path), whether the mod is on or not.</summary>
    public IReadOnlyCollection<string> Skeletons(string path) => skeletons.GetValueOrDefault(path) ?? [];

    public void Tick()
    {
        var at = Interlocked.Read(ref wanted);
        if (at == 0 || Environment.TickCount64 < at || Scanning)
            return;
        Interlocked.Exchange(ref wanted, 0);
        Root = penumbra.Root;
        if (Root is not { } root || !Directory.Exists(root))
        {
            Problem = "Penumbra isn't running.";
            return;
        }
        Problem = null;
        var (mine, folders) = (++generation, config.PartnerFolders);
        var selected = config.ScanSelectedOnly ? config.ScanMods.ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
        var excluded = config.ExcludedScanMods.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var kept = !config.SkipOtherMods ? null : config.KeptScanMods.Concat(InUse?.Invoke() ?? new HashSet<string>()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        scan = Task.Run(async () =>
        {
            try { await Scan(root, folders, mine, selected, excluded, kept).ConfigureAwait(false); }
            catch (Exception e) when (!stop.IsCancellationRequested)
            {
                diagnostics.Write("Animation scan failed.", e);
                log.Error(e, "Could not look through the mods.");
                Problem = "Your mods couldn't be looked through. The Dalamud log (/xllog) says why.";
            }
        }, stop.Token);
    }

    /// <summary>Gets <see cref="Find"/> ready off the framework thread: the first look at every file's size takes seconds in a big library.</summary>
    public void Index()
    {
        var (root, known) = (Root, mods);
        if (sizes != null || index is { IsCompleted: false } || root == null || known.Count == 0)
            return;
        index = Task.Run(() =>
        {
            var found = Sizes(root, known);
            if (ReferenceEquals(known, mods))
                sizes = found;
        }, stop.Token);
    }

    /// <summary>
    /// The copy in this library of a file someone else named by its SHA1 and size, with the mod's sounds and effects for it; null without one.
    /// Runs off the framework thread.
    /// </summary>
    public Task<(string File, IReadOnlyDictionary<string, string> Extra)?> Find(string hash, long size)
    {
        Index();
        var (root, known, indexing) = (Root, mods, index);
        return Task.Run<(string, IReadOnlyDictionary<string, string>)?>(async () =>
        {
            if (root == null)
                return null;
            if (indexing != null)
                await indexing.ConfigureAwait(false);
            var bySize = sizes;
            if (bySize == null)
            {
                bySize = Sizes(root, known);
                // Not kept when the mods were scanned again meanwhile.
                if (ReferenceEquals(known, mods))
                    sizes = bySize;
            }
            foreach (var file in bySize.GetValueOrDefault(size) ?? [])
            {
                if (Hash(file) != hash)
                    continue;
                var folder = Path.GetRelativePath(root, file).Split('\\', '/')[0];
                return (file, known.TryGetValue(folder, out var mod) ? OptionPick.Extras(mod, Path.Combine(root, folder), file) : new Dictionary<string, string>());
            }
            return null;
        }, stop.Token);
    }

    /// <summary>What the mods in <paramref name="on"/> change about looks: every mod, not only those with animations. Runs off the framework thread.</summary>
    public Task<Dictionary<string, string>> Wardrobe(IReadOnlyDictionary<string, (int Priority, Dictionary<string, List<string>> Options)> on)
    {
        var root = Root;
        return Task.Run(() => root == null ? [] : Library.Wardrobe.Files(on.Select(pair =>
        {
            stop.Token.ThrowIfCancellationRequested();
            var folder = Path.Combine(root, pair.Key);
            try { return ModData.Load(folder) is { } mod ? new WornMod(mod, folder, pair.Value.Priority, pair.Value.Options) : null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
            {
                log.Debug($"Skipped {pair.Key}: {e.Message}");
                return null;
            }
        }).OfType<WornMod>()), stop.Token);
    }

    /// <summary>A file's SHA1 as the sync plugins name theirs; null when it can't be read.</summary>
    public static string? Hash(string file)
    {
        try
        {
            // Starting an animation asks for the hash of a file whose preview was read already.
            var info = new FileInfo(file);
            var stamp = (file, info.Length, info.LastWriteTimeUtc.Ticks);
            if (Hashes.TryGetValue(stamp, out var known))
                return known;
            using var stream = File.OpenRead(file);
            return Hashes[stamp] = Convert.ToHexString(SHA1.HashData(stream));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// What Penumbra's mod list says about these mods, for those in a partner folder. The lookups end on the framework thread, and so does this:
    /// only a tick's delay puts the next batch in another frame, and the caller has to leave that thread itself.
    /// </summary>
    private async Task<Dictionary<string, PeopleHint>> Hints(IEnumerable<string> folders, string names)
    {
        var hints = new Dictionary<string, PeopleHint>(StringComparer.OrdinalIgnoreCase);
        foreach (var some in folders.Chunk(Batch))
            foreach (var (folder, place) in await framework.RunOnTick(() => penumbra.Places(some), delayTicks: 1, cancellationToken: stop.Token).WaitAsync(stop.Token).ConfigureAwait(false))
                if (PeopleHint.Of(place, names) is { } hint)
                    hints[folder] = hint;
        return hints;
    }

    /// <summary>What a PAP moves, for telling whether two are the same; null when it can't be read.</summary>
    private static string? Motion(string file)
    {
        try { return Havok.Motion(File.ReadAllBytes(file)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) { return null; }
    }

    /// <param name="kept">The mods to take whatever they look like; null to take every mod.</param>
    private async Task Scan(string root, string folders, int mine, HashSet<string>? selected, HashSet<string> excluded, HashSet<string>? kept)
    {
        if (afresh)
        {
            afresh = false;
            catalog.Clear();
            guessed.Clear();
            Hashes.Clear();
        }
        var read = new Dictionary<string, ModData>(StringComparer.OrdinalIgnoreCase);
        var found = new List<PairAnimation>();
        var bones = Race.All.ToDictionary(race => AnimPaths.Skeleton(race.Code), _ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        var modFolders = Directory.EnumerateDirectories(root).Where(folder => File.Exists(Path.Combine(folder, "meta.json"))).ToArray();
        installed = [.. modFolders.Select(folder => Path.GetFileName(folder))];
        var animations = new List<string>();
        var reasons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var gone in catalog.Keys.Except(modFolders, StringComparer.OrdinalIgnoreCase).ToList())
        {
            catalog.Remove(gone);
            guessed.Remove(Path.GetFileName(gone));
        }
        foreach (var folder in modFolders)
        {
            stop.Token.ThrowIfCancellationRequested();
            var folderName = Path.GetFileName(folder);
            var included = !excluded.Contains(folderName) && (selected == null || selected.Contains(folderName));
            try
            {
                var metadata = new FileInfo(Path.Combine(folder, "meta.json"));
                if (!catalog.TryGetValue(folder, out var known) || known.Length != metadata.Length || known.Written != metadata.LastWriteTimeUtc.Ticks ||
                    known is { Animated: true, Mod: null } && included)
                {
                    var loaded = ModData.Load(folder);
                    var animated = loaded?.HasAnimations() == true;
                    // Only what the library shows is kept: the others' files are many, and nobody asks for them.
                    known = catalog[folder] = (metadata.Length, metadata.LastWriteTimeUtc.Ticks, animated, animated ? PackFilter.Reason(loaded!) : null, animated && included ? loaded : null);
                }
                else if (!included && known.Mod != null)
                    known = catalog[folder] = known with { Mod = null };
                if (!known.Animated)
                    continue;
                animations.Add(folderName);
                if (known.Reason != null)
                    reasons[folderName] = known.Reason;
                if (!included || known.Mod is not { } mod)
                    continue;
                foreach (var option in mod.AllOptions())
                    foreach (var (path, files) in bones)
                        if (option.Files.TryGetValue(path, out var file))
                            files.Add(Path.Combine(folder, file));
                read[mod.Folder] = mod;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
            {
                log.Debug($"Skipped {Path.GetFileName(folder)}: {e.Message}");
            }
        }
        available = [.. animations.Order(StringComparer.OrdinalIgnoreCase)];
        var places = await Hints(read.Keys, folders).ConfigureAwait(false);
        // Where the user sorted a mod among the partner animations, or did something with it, that counts more than what it looks like.
        foreach (var folder in reasons.Keys.Where(folder => kept == null || kept.Contains(folder) || places.GetValueOrDefault(folder)?.Paired == true).ToList())
            reasons.Remove(folder);
        foreach (var folder in reasons.Keys)
            read.Remove(folder);
        skipped = reasons;
        // Off the framework thread again: this reads files for seconds.
        await Task.Run(() =>
        {
            foreach (var mod in read.Values)
            {
                stop.Token.ThrowIfCancellationRequested();
                var hint = places.GetValueOrDefault(mod.Folder);
                if (!guessed.TryGetValue(mod.Folder, out var last) || !ReferenceEquals(last.Mod, mod) || last.Hint != hint)
                {
                    try { last = (mod, hint, RoleGuess.Find(mod, hint, file => Motion(Path.Combine(root, mod.Folder, file)))); }
                    catch (Exception e)
                    {
                        log.Warning(e, $"Skipped {mod.Folder}.");
                        continue;
                    }
                    guessed[mod.Folder] = last;
                }
                // Copies: putting two mods together changes them.
                found.AddRange(last.Animations.Select(animation => animation.Clone()));
            }
            RoleGuess.Match(found);
        }, stop.Token).ConfigureAwait(false);
        await framework.RunOnFrameworkThread(() =>
        {
            if (mine != generation || stop.IsCancellationRequested)
                return;
            // A mod came or went that has nothing to do with animations: the previews and the file index stay.
            var same = scanned && read.Count == mods.Count && read.All(pair => ReferenceEquals(mods.GetValueOrDefault(pair.Key), pair.Value)) &&
                       read.Keys.All(folder => places.GetValueOrDefault(folder) == hints.GetValueOrDefault(folder));
            if (!same)
                (mods, hints, skeletons, sizes, scanned) = (read, places, bones, null, true);
            log.Information($"Found {found.Count} animations in {read.Count} mods{(same ? ", as before" : string.Empty)}. Skipped {reasons.Count} mods that aren't animation packs.");
            Scanned?.Invoke(same ? null : found);
        }).WaitAsync(stop.Token).ConfigureAwait(false);
    }

    private static Dictionary<long, List<string>> Sizes(string root, Dictionary<string, ModData> mods)
    {
        var sizes = new Dictionary<long, List<string>>();
        foreach (var mod in mods.Values)
            foreach (var file in mod.Groups.SelectMany(group => group.Kind == GroupKind.Combining ? group.Containers : group.Options).Append(mod.Default)
                         .SelectMany(option => option.Clips.Select(clip => clip.Local)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var info = new FileInfo(Path.Combine(root, mod.Folder, file));
                if (!info.Exists)
                    continue;
                if (!sizes.TryGetValue(info.Length, out var list))
                    sizes[info.Length] = list = [];
                list.Add(info.FullName);
            }
        return sizes;
    }

    public void Dispose() => stop.Cancel();
}
