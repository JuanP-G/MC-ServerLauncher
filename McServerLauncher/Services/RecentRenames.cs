using static McServerLauncher.Services.PlayitApiService;

namespace McServerLauncher.Services;

/// <summary>
/// The tunnel names Playit has just accepted. Its next replies can still carry the old one, and the
/// table would go back to it until somebody refreshed.
/// </summary>
public sealed class RecentRenames
{
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(2);
    private readonly Dictionary<string, (string Old, string New, DateTime At)> _byId = new();

    public void Add(string tunnelId, string oldName, string newName, DateTime now) =>
        _byId[tunnelId] = (oldName, newName, now);

    /// <summary>
    /// The tunnels with the new name where the reply still says the old one. Any other name is news
    /// (renamed again on the website, or Playit caught up) and is left as it comes.
    /// </summary>
    public List<PlayitTunnel> Apply(IEnumerable<PlayitTunnel> tunnels, DateTime now) =>
        tunnels.Select(t =>
        {
            if (!_byId.TryGetValue(t.Id, out var r)) return t;
            if (t.Name == r.Old && now - r.At < Patience) return t with { Name = r.New };
            _byId.Remove(t.Id);
            return t;
        }).ToList();
}
