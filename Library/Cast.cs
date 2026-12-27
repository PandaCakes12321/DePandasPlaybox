namespace Plappy4ALL.Library;

/// <summary>Who takes part: a role nobody was picked for is left out. No game access: the offline tests compile this file.</summary>
internal static class Cast
{
    /// <summary>The roles that play, you first: whoever starts is the one the others line up with.</summary>
    public static List<int> Order(int roles, int you, Func<int, bool> taken) =>
        [.. Enumerable.Range(0, roles).Where(role => role == you || taken(role)).OrderBy(role => role != you)];

    /// <summary>The DPS between those who play, by their places in <paramref name="order"/>.</summary>
    public static List<DpsLink> Links(IEnumerable<DpsLink> links, int roles, List<int> order) =>
        [.. links.Where(link => link.Fits(roles) && order.Contains(link.Giver) && order.Contains(link.Receiver)).Take(DpsLink.Most)
            .Select(link => link with { Giver = order.IndexOf(link.Giver), Receiver = order.IndexOf(link.Receiver) })];
}
