using Plappy4ALL.Library;

namespace Plappy4ALL.Game;

/// <summary>
/// Makes a spawned partner someone of their own. Penumbra, Glamourer and Customize+ take a copy for whoever it was copied from, so files or a
/// design for the partner alone would go on that person as well. On its own, by the name it was spawned with, it gets their look back: the
/// files they are drawn with, their Glamourer state and their Customize+ profile, all only for as long as it exists. Framework thread only.
/// </summary>
internal sealed class PartnerLook(Configuration config, PenumbraLink penumbra, ModLibrary mods, GlamourerLink glamourer, SizesLink sizes)
{
    private readonly List<(string? Name, Guid? Profile)> made = [];
    private Task<Dictionary<string, string>>? wardrobe;

    /// <summary>Whether a partner needs this in any case: they wear something else than who they were copied from, or the user may dress them.</summary>
    public bool Always { get; private set; }

    /// <summary>Whether everything it needs has been read.</summary>
    public bool Ready => wardrobe is not { IsCompleted: false };

    /// <summary>Begins to read what a partner may wear of your mods, off this thread.</summary>
    /// <param name="dress">Whether the user may change how they look. Without the rest of your mods, whatever they put on would be the game's own.</param>
    public void Begin(bool dress)
    {
        Always = dress || config.Design != Guid.Empty;
        wardrobe = Always && penumbra.CollectionOf(0) is { } yours ? mods.Wardrobe(penumbra.Enabled(yours)) : null;
    }

    /// <summary>The partner's own collection, on them with their look; the caller draws them again. Null when that didn't work.</summary>
    /// <param name="borrowed">Another plugin's actor: it keeps its own look, without the design for partners made here.</param>
    public Guid? Make(int index, string name, bool borrowed = false)
    {
        var state = glamourer.State(index);
        var profile = sizes.Read(index);
        if (penumbra.CopyOf(index, name, true, !borrowed && wardrobe is { IsCompletedSuccessfully: true } read ? read.Result : null) is not { } collection)
            return null;
        if (state != null)
            glamourer.Put(index, state);
        if (config.Design != Guid.Empty && !borrowed)
            glamourer.Apply(index, config.Design);
        made.Add((borrowed ? null : name, profile == null ? null : sizes.Put(index, profile)));
        return collection;
    }

    /// <summary>Glamourer and Customize+ forget the partners.</summary>
    public void Drop()
    {
        foreach (var (name, profile) in made)
        {
            if (name != null)
                glamourer.Forget(name);
            if (profile is { } put)
                sizes.Delete(put);
        }
        made.Clear();
        wardrobe = null;
        Always = false;
    }
}
