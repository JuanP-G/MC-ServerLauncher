using System.IO.Compression;
using static McServerLauncher.Services.ContentManifest;

namespace McServerLauncher.Services;

/// <summary>What a <c>mods.toml</c> says (Forge and NeoForge), for <see cref="ContentManifest"/>.</summary>
internal static class ModsTomlReader
{
    public static Manifest? Read(ZipArchive zip, string fileName)
    {
        var entry = zip.GetEntry("META-INF/neoforge.mods.toml") ?? zip.GetEntry("META-INF/mods.toml");
        if (entry is null) return null;

        using var reader = new StreamReader(ZipEntryReader.Open(entry));
        var scan = new ModsTomlScan();
        foreach (var raw in reader.ReadToEnd().Split('\n')) scan.Feed(raw.Trim());
        scan.Finish();

        return Build(fileName, scan.Provides, scan.Requires) with
        {
            Side = scan.Side,
            Id = Clean(scan.OwnId),
            Name = Clean(scan.DisplayName),
            References = CleanList(scan.References)
        };
    }

    /// <summary>
    /// A tiny state machine over the two table headers of a mods.toml that matter, fed one trimmed
    /// line at a time. Everything else is skipped, including values spanning lines, which none of
    /// the keys read here ever do.
    /// </summary>
    private sealed class ModsTomlScan
    {
        public readonly List<string> Provides = new();
        public readonly List<string> Requires = new();
        public readonly List<string> References = new();
        public ContentSide Side = ContentSide.Unspecified;

        /// <summary>The first [[mods]] entry is the jar itself; any further ones are mods it also carries.</summary>
        public string? OwnId;
        public string? DisplayName;

        private bool _inMods;
        private bool _inDependency;
        private string? _dependencyId;
        private bool _dependencyRequired = true;   // both formats default a dependency to mandatory
        private bool _dependencyRefused;           // NeoForge's "incompatible" and "discouraged"
        private bool _dependencyClientOnly;        // needed by the player's game, not by a server
        private bool _platformForClient;           // the game or the loader is asked for on the client
        private bool _platformForOthers;           // ... or anywhere else

        /// <summary>Reads one line: a table header moves the state, a key inside a table is taken.</summary>
        public void Feed(string line)
        {
            if (line.Length == 0 || line.StartsWith('#')) return;

            if (line.StartsWith('['))
            {
                FlushDependency();
                _inMods = line.StartsWith("[[mods]]", StringComparison.OrdinalIgnoreCase);
                _inDependency = line.StartsWith("[[dependencies.", StringComparison.OrdinalIgnoreCase);
                return;
            }

            if (_inMods) ReadModKey(line);
            if (_inDependency) ReadDependencyKey(line);
            if (!_inMods && !_inDependency && TomlBool(line, "clientSideOnly") == true)
                Side = ContentSide.Client;
        }

        /// <summary>Closes the dependency still open when the file ends.</summary>
        /// <remarks>
        /// Many client mods say what they are only here: the game and the loader they depend on are
        /// asked for on the client side and nowhere else.
        /// </remarks>
        public void Finish()
        {
            FlushDependency();
            if (Side == ContentSide.Unspecified && _platformForClient && !_platformForOthers)
                Side = ContentSide.Client;
        }

        private void ReadModKey(string line)
        {
            if (TomlKey(line, "modId") is { } own)
            {
                Provides.Add(own);
                OwnId ??= own;
            }

            if (DisplayName is null && TomlKey(line, "displayName") is { } shown) DisplayName = shown;

            // Only inside [[mods]]. "side" appears in [[dependencies.x]] as well, where it means
            // which side that dependency is needed on — read there, a mod that merely requires a
            // server-side library would be filed as server-side itself.
            //
            // displayTest is not read, on purpose. It controls the version handshake, not where the
            // mod loads; it correlates with being server-side without ever asserting it, and acting
            // on a correlation is the one mistake this function cannot afford to make.
            if (TomlKey(line, "side") is { } declared)
                Side = declared.ToUpperInvariant() switch
                {
                    "CLIENT" => ContentSide.Client,
                    "SERVER" => ContentSide.Server,
                    "BOTH" => ContentSide.Both,
                    _ => ContentSide.Unspecified
                };
        }

        private void ReadDependencyKey(string line)
        {
            if (TomlKey(line, "modId") is { } needed) _dependencyId = needed;
            if (TomlKey(line, "side") is { } side)
                _dependencyClientOnly = side.Equals("CLIENT", StringComparison.OrdinalIgnoreCase);

            // NeoForge writes type = "required"; older Forge writes mandatory = true. Both appear
            // in the wild, and a jar built for either has to be read correctly by the same code.
            if (TomlKey(line, "type") is { } type)
            {
                _dependencyRequired = type.Equals("required", StringComparison.OrdinalIgnoreCase);
                _dependencyRefused = type.Equals("incompatible", StringComparison.OrdinalIgnoreCase)
                                     || type.Equals("discouraged", StringComparison.OrdinalIgnoreCase);
            }
            else if (TomlBool(line, "mandatory") is { } mandatory)
                _dependencyRequired = mandatory;
        }

        private void FlushDependency()
        {
            if (_dependencyId is { Length: > 0 } && _dependencyRequired && !_dependencyClientOnly)
                Requires.Add(_dependencyId);
            if (_dependencyId is { Length: > 0 } && !_dependencyRefused) References.Add(_dependencyId);
            if (_dependencyId?.ToLowerInvariant() is "minecraft" or "forge" or "neoforge")
            {
                if (_dependencyClientOnly) _platformForClient = true;
                else _platformForOthers = true;
            }
            _dependencyId = null;
            _dependencyRequired = true;
            _dependencyRefused = false;
            _dependencyClientOnly = false;
        }
    }

    /// <summary>A quoted TOML string value for a key, or null.</summary>
    private static string? TomlKey(string line, string key)
    {
        var value = TomlRawValue(line, key);
        if (value is null) return null;

        value = value.Trim().Trim('"', '\'');
        return value.Length > 0 ? value : null;
    }

    /// <summary>A TOML boolean value for a key, or null.</summary>
    private static bool? TomlBool(string line, string key) =>
        bool.TryParse(TomlRawValue(line, key)?.Trim(), out var parsed) ? parsed : null;

    private static string? TomlRawValue(string line, string key)
    {
        var eq = line.IndexOf('=');
        if (eq < 0) return null;
        if (!line[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) return null;

        // Trailing comments are legal TOML and common in generated mods.toml files.
        var value = line[(eq + 1)..];
        var hash = value.IndexOf('#');
        return hash >= 0 ? value[..hash] : value;
    }
}
