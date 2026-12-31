namespace Core.Game.Rendering;

/// <summary>
/// The sources a layer draws from in the order they came, each with its connection while a map is shown.
/// </summary>
/// <param name="connect">connects a source to the layer</param>
internal sealed class SourceLinks<TSource, TLayer>(Func<TSource, TLayer, IDisposable> connect) where TSource : class
{
    sealed class Link(TSource source)
    {
        public readonly TSource Source = source;
        public IDisposable? Connection;

        public void Cut()
        {
            Connection?.Dispose();
            Connection = null;
        }
    }

    readonly List<Link> links = new();

    /// <summary>
    /// The sources in their order.
    /// </summary>
    public IReadOnlyList<TSource> Sources => links.ConvertAll(l => l.Source);

    /// <summary>
    /// Adds a source, connected at once while the layer shows a map (<paramref name="shown"/>); disposing the result takes it away.
    /// </summary>
    public IDisposable Add(TSource source, TLayer layer, bool shown)
    {
        ArgumentNullException.ThrowIfNull(source);
        var link = new Link(source);
        links.Add(link);
        if (shown) link.Connection = connect(source, layer);
        return new Undo(() =>
        {
            link.Cut();
            links.Remove(link);
        });
    }

    /// <summary>
    /// Connects every source that is not connected. A source may add another while it connects: the list is walked by index.
    /// </summary>
    public void Connect(TLayer layer)
    {
        for (int i = 0; i < links.Count; i++) links[i].Connection ??= connect(links[i].Source, layer);
    }

    /// <summary>
    /// Disconnects every source and keeps it for the next map.
    /// </summary>
    public void Disconnect()
    {
        foreach (var link in links) link.Cut();
    }
}
