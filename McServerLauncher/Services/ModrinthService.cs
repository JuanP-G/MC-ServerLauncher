using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Models.Modrinth;
using McServerLauncher.Models.Store;

namespace McServerLauncher.Services;

/// <summary>
/// The app's whole conversation with Modrinth: searching the store, reading a project, resolving a
/// version for this server, identifying installed jars by hash, and downloading a file.
/// </summary>
/// <remarks>
/// <para>
/// Every query is already narrowed by the server's loader and game version, because a result the
/// server cannot run is worse than no result: it installs, and then the server does not come up.
/// The loader a type browses under comes from <see cref="ServerTypeCatalog"/>, so Purpur searching
/// Paper's plugins is a property of the table rather than a branch in here.
/// </para>
/// <para>
/// Reads go through <see cref="StoreCache"/> with a per-endpoint freshness window (see the
/// constants below), which is what makes opening a mod, going back and opening it again cost one
/// request — and what makes a project already seen open with no connection at all.
/// </para>
/// <para>
/// The hash endpoints answer two different questions off the same scan, and the difference matters:
/// <see cref="GetVersionsByHashAsync"/> says what each jar <em>is</em> (its project and its declared
/// dependencies), while <see cref="GetLatestVersionsByHashAsync"/> says what could replace it. The
/// update check needs the second; the missing-library check needs the first.
/// </para>
/// </remarks>
public class ModrinthService
{
    private static readonly HttpClient Http = AppHttp.Create(TimeSpan.FromMinutes(10));
    private const string ApiBaseUrl = "https://api.modrinth.com/v2";


    // --- How long each kind of answer stays usable ---
    // A project's description and links change rarely; its version list changes when the author
    // publishes; a team never really changes. Everything also survives on disk past these windows
    // as an offline fallback (see StoreCache).

    private static readonly TimeSpan ProjectTtl = TimeSpan.FromHours(6);
    private static readonly TimeSpan VersionsTtl = TimeSpan.FromHours(1);
    private static readonly TimeSpan TeamTtl = TimeSpan.FromHours(24);
    private static readonly TimeSpan SearchTtl = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Maps a server type to the Modrinth search target: the categories facet group, the project
    /// type (mod vs plugin) and the loaders array for version resolution. Paper searches plugins
    /// across the bukkit-family loaders; the mod loaders search their own category.
    /// </summary>
    private static (string CategoriesGroup, string ProjectType, string LoadersJson) TargetFor(ServerType type)
    {
        if (ServerTypeCatalog.IsPluginBased(type))
        {
            var loaders = new[] { "paper", "spigot", "bukkit", "purpur", "folia" };
            var cats = string.Join(",", loaders.Select(l => $"\"categories:{l}\""));
            var arr = string.Join(",", loaders.Select(l => $"\"{l}\""));
            return ($"[{cats}]", "plugin", $"[{arr}]");
        }
        var one = type.ToString().ToLowerInvariant();
        return ($"[\"categories:{one}\"]", "mod", $"[\"{one}\"]");
    }

    /// <summary>One facet group of one value, written as JSON so no value can end it early.</summary>
    private static string Facet(string value) => "[" + JsonSerializer.Serialize(value) + "]";

    /// <summary>
    /// The facet groups that pick which side of the game a project runs on, using Modrinth's
    /// <c>environment</c> facet.
    /// </summary>
    /// <remarks>
    /// This replaced a fixed <c>server_side:required|optional</c> filter, which hid every client-only
    /// mod — about a third of Fabric's for 26.2, Sodium and MaLiLib among them — and with them every
    /// project whose server side was merely not filled in. Both facets it used are deprecated in the
    /// API. Excluding the two client-only words, instead of listing the others, keeps the projects
    /// that say nothing ("unknown").
    /// </remarks>
    internal static IReadOnlyList<string> FacetGroups(ServerType loader, string mcVersion,
        StoreSideFilter side, IReadOnlyCollection<string>? extraFacetGroups = null)
    {
        var (categoriesGroup, projectType, _) = TargetFor(loader);
        var groups = new List<string>
        {
            categoriesGroup,
            Facet("versions:" + mcVersion),
            $"[\"project_type:{projectType}\"]"
        };
        // A plugin has no client to put it on, so a client-only result could only be a mistake.
        groups.AddRange(SideFacets(projectType == "plugin" ? StoreSideFilter.ServerSide : side));
        if (extraFacetGroups is { Count: > 0 }) groups.AddRange(extraFacetGroups);
        return groups;
    }

    /// <summary>The facet groups for one choice of side. See <see cref="FacetGroups"/>.</summary>
    internal static IReadOnlyList<string> SideFacets(StoreSideFilter side) => side switch
    {
        StoreSideFilter.ServerSide => new[]
        {
            "[\"environment!=client_only\"]",
            "[\"environment!=singleplayer_only\"]"
        },
        StoreSideFilter.ClientOnly => new[]
        {
            "[\"environment:client_only\",\"environment:singleplayer_only\"]"
        },
        _ => Array.Empty<string>()
    };

    /// <summary>
    /// Searches Modrinth for content compatible with a server. <paramref name="extraFacetGroups"/>
    /// adds already-formatted facet groups (e.g. <c>["categories:optimization"]</c>) that are ANDed
    /// with the loader/version/type filter — this is what the category chips use.
    /// <paramref name="side"/> picks the projects by where they run; plugins are always server-side.
    /// </summary>
    public virtual async Task<SearchResponse?> SearchModsAsync(string query,
        ServerType loader, string mcVersion,
        string index = "relevance", int offset = 0, int limit = 20,
        IReadOnlyCollection<string>? extraFacetGroups = null, StoreSideFilter side = StoreSideFilter.All,
        CancellationToken ct = default)
    {
        var facets = $"[{string.Join(",", FacetGroups(loader, mcVersion, side, extraFacetGroups))}]";
        var url = $"{ApiBaseUrl}/search?query={Uri.EscapeDataString(query)}" +
                  $"&facets={Uri.EscapeDataString(facets)}" +
                  $"&index={Uri.EscapeDataString(index)}&offset={offset}&limit={limit}";

        // Only cache the unsearched, first-page browsing (and the related-mods queries, which use
        // an empty query too). A typed search should feel live rather than replay an old answer.
        if (string.IsNullOrWhiteSpace(query))
            return await StoreCache.Shared.GetOrFetchAsync($"search:{url}", SearchTtl,
                token => GetJsonAsync<SearchResponse>(url, token), ct);

        return await GetJsonAsync<SearchResponse>(url, ct);
    }

    /// <summary>
    /// Searches Modrinth for modpacks that have a server side. Only the loaders the app can install
    /// are asked for.
    /// </summary>
    /// <remarks>
    /// The <c>server_side</c> facet is deprecated, but it is the one that works for modpacks:
    /// <c>environment</c> ignores them, and the client-only ones are a large part of the catalogue.
    /// </remarks>
    public virtual async Task<SearchResponse?> SearchModpacksAsync(string query,
        int offset = 0, int limit = 20,
        string? loader = null, string? gameVersion = null, CancellationToken ct = default)
    {
        var loaders = loader is null
            ? "[\"categories:fabric\",\"categories:forge\",\"categories:neoforge\"]"
            : $"[\"categories:{loader}\"]";
        var facets = "[[\"project_type:modpack\"]," + loaders + "," +
                     "[\"server_side:required\",\"server_side:optional\"]" +
                     (RemoteVersion.IsSafe(gameVersion) ? "," + Facet("versions:" + gameVersion) : "") + "]";
        var url = $"{ApiBaseUrl}/search?query={Uri.EscapeDataString(query)}" +
                  $"&facets={Uri.EscapeDataString(facets)}&index=relevance&offset={offset}&limit={limit}";

        if (string.IsNullOrWhiteSpace(query))
            return await StoreCache.Shared.GetOrFetchAsync($"search:{url}", SearchTtl,
                token => GetJsonAsync<SearchResponse>(url, token), ct);

        return await GetJsonAsync<SearchResponse>(url, ct);
    }

    /// <summary>Every published version of a modpack, newest first, whatever its loader.</summary>
    public virtual Task<List<VersionResult>?> GetModpackVersionsAsync(string projectId,
        CancellationToken ct = default)
    {
        var url = $"{ApiBaseUrl}/project/{Uri.EscapeDataString(projectId)}/version";
        return StoreCache.Shared.GetOrFetchAsync($"versions:{url}", VersionsTtl,
            token => GetJsonAsync<List<VersionResult>>(url, token), ct);
    }

    /// <summary>Full project: long description, gallery, links and licence.</summary>
    public Task<ProjectDetail?> GetProjectAsync(string idOrSlug, CancellationToken ct = default) =>
        StoreCache.Shared.GetOrFetchAsync($"project:{idOrSlug}", ProjectTtl,
            token => GetJsonAsync<ProjectDetail>($"{ApiBaseUrl}/project/{Uri.EscapeDataString(idOrSlug)}",
                token), ct);

    /// <summary>
    /// Every published version of a project, newest first. When <paramref name="mcVersion"/> is
    /// given the list is narrowed to what runs on this server's loader and Minecraft version — the
    /// same filter the installer uses, so what the details page offers is what actually installs.
    /// </summary>
    public Task<List<VersionResult>?> GetProjectVersionsAsync(string projectId, ServerType loader,
        string? mcVersion = null, CancellationToken ct = default)
    {
        var (_, _, loaders) = TargetFor(loader);
        var url = $"{ApiBaseUrl}/project/{Uri.EscapeDataString(projectId)}" +
            $"/version?loaders={Uri.EscapeDataString(loaders)}";
        if (!string.IsNullOrEmpty(mcVersion))
            url += $"&game_versions={Uri.EscapeDataString("[" + JsonSerializer.Serialize(mcVersion) + "]")}";

        return StoreCache.Shared.GetOrFetchAsync($"versions:{url}", VersionsTtl,
            token => GetJsonAsync<List<VersionResult>>(url, token), ct);
    }

    /// <summary>
    /// Several projects in a single request. Used for dependencies and related mods, so opening a
    /// mod with five dependencies costs one request rather than five.
    /// </summary>
    public virtual async Task<List<ProjectDetail>?> GetProjectsAsync(IEnumerable<string> ids,
        CancellationToken ct = default)
    {
        // Sorted + deduplicated so two callers asking for the same set share one cache entry.
        var list = ids.Where(i => !string.IsNullOrWhiteSpace(i))
                      .Distinct(StringComparer.Ordinal)
                      .OrderBy(i => i, StringComparer.Ordinal)
                      .ToList();
        if (list.Count == 0) return new List<ProjectDetail>();

        var idsJson = "[" + string.Join(",", list.Select(i => JsonSerializer.Serialize(i))) + "]";
        var url = $"{ApiBaseUrl}/projects?ids={Uri.EscapeDataString(idsJson)}";

        return await StoreCache.Shared.GetOrFetchAsync($"projects:{url}", ProjectTtl,
            token => GetJsonAsync<List<ProjectDetail>>(url, token), ct);
    }

    /// <summary>
    /// One exact version, by its Modrinth id. Used for dependencies that pin a version rather than
    /// naming a project, where "the newest compatible one" would be the wrong answer.
    /// </summary>
    public Task<VersionResult?> GetVersionAsync(string versionId, CancellationToken ct = default) =>
        StoreCache.Shared.GetOrFetchAsync($"version:{versionId}", VersionsTtl,
            token => GetJsonAsync<VersionResult>($"{ApiBaseUrl}/version/{Uri.EscapeDataString(versionId)}",
                token), ct);

    /// <summary>
    /// The hashes as Modrinth expects them: lowercase hex, without repeats.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Modrinth matches hashes literally, and every hash this app computes arrives in upper case —
    /// <c>Convert.ToHexString</c> has no other setting. Sent as they were, both hash
    /// endpoints answer <c>{}</c> with a perfectly healthy 200, so the app read "no updates" and
    /// "nothing missing" and said exactly that, for every server, for as long as the feature has
    /// existed. A bug that reports good news is one nobody reports back.
    /// </para>
    /// <para>
    /// Written once, here at the edge where the requirement lives, rather than at each call site —
    /// there were two, and the third would have been written the same way as the first two.
    /// </para>
    /// </remarks>
    internal static List<string> ApiHashes(IEnumerable<string> sha1Hashes) =>
        sha1Hashes.Where(h => !string.IsNullOrEmpty(h))
            .Select(h => h.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// Which Modrinth version each installed jar actually is, keyed by the SHA-1 that was passed in.
    /// </summary>
    /// <remarks>
    /// Unlike <see cref="GetLatestVersionsByHashAsync"/> this asks what a jar <em>is</em>, not what
    /// could replace it — so the answer carries the project id and the dependency list of the file
    /// on disk. That is what makes it possible to tell a server that is missing a library mod from
    /// one that is complete. Jars Modrinth does not know are simply absent from the result.
    /// </remarks>
    public virtual async Task<Dictionary<string, VersionResult>> GetVersionsByHashAsync(
        IEnumerable<string> sha1Hashes, CancellationToken ct = default)
    {
        var hashes = ApiHashes(sha1Hashes);
        var result = new Dictionary<string, VersionResult>(StringComparer.OrdinalIgnoreCase);
        if (hashes.Count == 0) return result;

        var body = new JsonObject
        {
            ["hashes"] = new JsonArray(hashes.Select(h => (JsonNode)JsonValue.Create(h)!).ToArray()),
            ["algorithm"] = "sha1"
        };

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{ApiBaseUrl}/version_files");
            req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

            using var response = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            var map = await AppHttp.ReadJsonCappedAsync<Dictionary<string,
                VersionResult>>(response.Content, AppHttp.MaxApiBytes, ct);
            if (map != null)
                foreach (var kv in map)
                    result[kv.Key] = kv.Value;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Offline or API error: an empty map means "nothing known", which every caller handles.
        }
        return result;
    }

    /// <summary>The project's team, which is where the author names live.</summary>
    public Task<List<TeamMember>?> GetTeamMembersAsync(string teamId, CancellationToken ct = default) =>
        StoreCache.Shared.GetOrFetchAsync($"team:{teamId}", TeamTtl,
            token => GetJsonAsync<List<TeamMember>>(
                $"{ApiBaseUrl}/team/{Uri.EscapeDataString(teamId)}/members", token), ct);

    public virtual async Task<VersionResult?> GetLatestProjectVersionAsync(string projectId,
        ServerType loader,
        string mcVersion, CancellationToken ct = default)
    {
        // The API returns them sorted by newest first.
        var versions = await GetProjectVersionsAsync(projectId, loader, mcVersion, ct);
        return Preferred(versions);
    }

    /// <summary>
    /// The one to install from a list that comes newest first: the newest release, else the newest
    /// beta, else whatever there is. An alpha published after the release used to win.
    /// </summary>
    internal static VersionResult? Preferred(IReadOnlyList<VersionResult>? versions) =>
        versions?.FirstOrDefault(v => Is(v, "release"))
        ?? versions?.FirstOrDefault(v => Is(v, "beta"))
        ?? versions?.FirstOrDefault();

    private static bool Is(VersionResult version, string type) =>
        string.Equals(version.VersionType ?? "release", type, StringComparison.OrdinalIgnoreCase);

    /// <summary>Shared GET + JSON deserialisation. Returns null on any failure, including offline.</summary>
    private static async Task<T?> GetJsonAsync<T>(string url, CancellationToken ct) where T : class
    {
        try
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            return await AppHttp.ReadJsonCappedAsync<T>(response.Content, AppHttp.MaxApiBytes, ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Given the SHA-1 of each installed jar, asks Modrinth (in a single request) for the latest
    /// version of each corresponding project that is compatible with this server's loader and Minecraft
    /// version. Returns a map keyed by the SAME input hash the caller passed. Hashes that Modrinth
    /// doesn't recognise (jars from CurseForge or built by hand) are simply absent from the result.
    /// </summary>
    /// <returns>
    /// The map, or <b>null when Modrinth could not be asked</b>. Deliberately not an empty map: that
    /// is what "every mod is on its newest version" looks like, and a failure that reads as good
    /// news is one nobody ever reports. The upper-case hashes fixed in 1.12.3 hid for exactly that
    /// reason, and "no connection" was taking the same way out.
    /// </returns>
    public virtual async Task<Dictionary<string, VersionResult>?> GetLatestVersionsByHashAsync(
        IEnumerable<string> sha1Hashes, ServerType loader, string mcVersion, CancellationToken ct = default)
    {
        var hashes = ApiHashes(sha1Hashes);
        var result = new Dictionary<string, VersionResult>(StringComparer.OrdinalIgnoreCase);
        if (hashes.Count == 0) return result;

        var (_, _, loadersJson) = TargetFor(loader);
        var body = new JsonObject
        {
            ["hashes"] = new JsonArray(hashes.Select(h => (JsonNode)JsonValue.Create(h)!).ToArray()),
            ["algorithm"] = "sha1",
            ["loaders"] = JsonNode.Parse(loadersJson),
            ["game_versions"] = new JsonArray(JsonValue.Create(mcVersion)!)
        };

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{ApiBaseUrl}/version_files/update");
            req.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

            using var response = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();

            var map = await AppHttp.ReadJsonCappedAsync<Dictionary<string,
                VersionResult>>(response.Content, AppHttp.MaxApiBytes, ct);
            if (map != null)
                foreach (var kv in map)
                    result[kv.Key] = kv.Value;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            // Offline or an API error. Said as such — see the return value — instead of being passed
            // off as "nothing to update", which is what this used to do.
            return null;
        }
        return result;
    }

    /// <summary>
    /// Downloads a mod/plugin file from Modrinth. Mods are third-party jars chosen by the user, so
    /// the download is verified against the hash Modrinth publishes for it; a mismatch deletes the
    /// file and throws instead of installing it. Sha512 is preferred (stronger); Sha1 is used only if
    /// Modrinth didn't provide a Sha512 for this file.
    /// </summary>
    /// <remarks>
    /// Neither hash means no install. Modrinth always publishes one, so its absence is an answer
    /// the app does not understand rather than a normal case — and the rule written down for mods
    /// (see <see cref="VerifiedJarDownload"/>) was "no checksum, no install", while this went ahead
    /// and installed the jar unverified.
    /// </remarks>
    public virtual async Task DownloadModAsync(string downloadUrl, string destinationPath,
        string? expectedSha512 = null,
        string? expectedSha1 = null, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(expectedSha512) && string.IsNullOrEmpty(expectedSha1))
            throw new UserFacingException(Localizer.Format(
                "Msg_ModNoChecksumFmt", AtomicDownload.DisplayName(destinationPath)));

        // The link is one Modrinth's API returned, and a redirect could still move it: both the
        // address asked for and the one that answered must be Modrinth's.
        AppHttp.RequireAllowedUrl(downloadUrl, TrustedHosts.Modrinth);
        using var response = await Http.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        AppHttp.RequireAllowedFinalUrl(response, TrustedHosts.Modrinth);

        // Atomic: reinstalling or updating a mod that is already there must not destroy the working
        // jar if the download fails halfway.
        await AtomicDownload.ToFileAsync(response.Content, destinationPath,
            verifyAsync: async (part, token) =>
            {
                if (!string.IsNullOrEmpty(expectedSha512))
                    await DownloadVerifier.VerifyAsync(part, expectedSha512, HashAlgorithmName.SHA512, token);
                else if (!string.IsNullOrEmpty(expectedSha1))
                    await DownloadVerifier.VerifyAsync(part, expectedSha1, HashAlgorithmName.SHA1, token);
            },
            progress: progress,
            ct: ct);
    }
}
