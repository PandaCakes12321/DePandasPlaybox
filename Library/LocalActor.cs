namespace Plappy4ALL.Library;

/// <summary>
/// A character only this client has, put there by another plugin (Slappy &amp; Grabby, Brio), that can take a role. It is that plugin's: it is
/// borrowed for the animation and never deleted. No game access: the offline tests compile this file.
/// </summary>
internal sealed record LocalActor(int Index, nint Address, string Name)
{
    /// <summary>What it is picked by, beside Slappy's ids of people. Another one in its place isn't it.</summary>
    public string Id => $"actor|{Address:X}";

    /// <summary>
    /// Those to choose from, each with a name of its own. GPose has copies of the real people <paramref name="around"/> as well: those are left out.
    /// </summary>
    public static List<LocalActor> Offer(IEnumerable<LocalActor> found, string you, IReadOnlySet<string> around)
    {
        var offered = new List<LocalActor>();
        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var actor in found)
        {
            var own = actor.Name.Trim();
            if (own.Length > 0 && own != you && around.Contains(own))
                continue;
            var name = own.Length == 0 ? "Actor" : own == you ? "Copy of you" : own;
            var number = seen[name] = seen.GetValueOrDefault(name) + 1;
            offered.Add(actor with { Name = number == 1 ? name : $"{name} ({number})" });
        }
        return offered;
    }
}
