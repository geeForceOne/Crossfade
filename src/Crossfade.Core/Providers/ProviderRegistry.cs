namespace Crossfade.Core.Providers;

// The music services Crossfade knows. A new service is one IMusicProvider registered here.
public sealed class ProviderRegistry(IEnumerable<IMusicProvider> providers)
{
    public IReadOnlyList<IMusicProvider> All { get; } = providers.ToList();

    public IMusicProvider Get(string key) =>
        All.FirstOrDefault(p => p.Key == key) ?? throw new InvalidOperationException($"Unknown music service '{key}'.");

    public IMusicProvider? Find(string? key) => All.FirstOrDefault(p => p.Key == key);

    public string NameOf(string key) => Find(key)?.Name ?? key;
}
