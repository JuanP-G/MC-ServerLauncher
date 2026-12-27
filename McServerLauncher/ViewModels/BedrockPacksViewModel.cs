using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McServerLauncher.Localization;
using McServerLauncher.Models;
using McServerLauncher.Services;

namespace McServerLauncher.ViewModels;

/// <summary>One pack, as its row shows it.</summary>
public sealed partial class BedrockPackItem : ObservableObject
{
    private readonly Action<BedrockPackItem, bool> _setActive;
    private bool _active;

    internal BedrockPackItem(BedrockPack pack, string note, bool isMissingSomething, bool canChoose, bool canDelete,
        Action<BedrockPackItem, bool> setActive)
    {
        Pack = pack;
        Note = note;
        IsMissingSomething = isMissingSomething;
        CanToggle = canChoose && (pack.Active || !isMissingSomething);
        CanDelete = canDelete && !pack.IsWorlds;
        _active = pack.Active;
        _setActive = setActive;
    }

    internal BedrockPack Pack { get; }
    public string Name => Pack.Name;
    public string Version => Pack.Version;

    /// <summary>What it needs or who uses it.</summary>
    public string Note { get; }

    public bool IsMissingSomething { get; }
    public bool CanToggle { get; }
    public bool CanDelete { get; }

    /// <summary>Whether the world uses it. Setting it is asking for the change.</summary>
    public bool Active
    {
        get => _active;
        set
        {
            if (_active == value) return;
            _active = value;
            OnPropertyChanged();
            _setActive(this, value);
        }
    }
}

/// <summary>The packs of a Bedrock server: the tab where they are brought, chosen and put in order.</summary>
public sealed partial class BedrockPacksViewModel : ObservableObject
{
    private const string ForceKey = "texturepack-required";

    private readonly ServerPropertiesService _properties = new();
    private readonly ServerConfig _config;
    private readonly Func<bool> _isRunning;
    private readonly Func<string> _world;

    /// <summary>How the last thing went, or null.</summary>
    [ObservableProperty]
    private string? _status;

    [ObservableProperty]
    private string? _problem;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanImport))]
    private bool _isBusy;

    /// <summary>Whether something changed that the running server has not read.</summary>
    [ObservableProperty]
    private bool _needsRestart;

    /// <summary>Whether the world is there to be told which packs to use.</summary>
    [ObservableProperty]
    private bool _hasWorld = true;

    internal BedrockPacksViewModel(ServerConfig config, Func<bool> isRunning, Func<string> world)
    {
        _config = config;
        _isRunning = isRunning;
        _world = world;
    }

    public ObservableCollection<BedrockPackItem> Behavior { get; } = [];
    public ObservableCollection<BedrockPackItem> Resource { get; } = [];
    public bool HasBehavior => Behavior.Count > 0;
    public bool HasResource => Resource.Count > 0;
    public bool IsEmpty => !HasBehavior && !HasResource;
    public bool CanImport => !IsBusy;

    /// <summary>Whether whoever does not download the resource packs stays out.</summary>
    public bool ForceResource
    {
        get => ServerPropertiesService.GetBool(_properties.Read(_config.PropertiesPath), ForceKey, fallback: false);
        set
        {
            if (value == ForceResource) return;
            Do(() => _properties.Update(_config.PropertiesPath,
                new Dictionary<string, string> { [ForceKey] = value ? "true" : "false" }));
        }
    }

    /// <summary>Reads the packs again.</summary>
    public void Refresh()
    {
        var folder = _config.FolderPath;
        var world = _world();
        HasWorld = BedrockPacks.CanChoose(folder, world);
        var ids = BedrockPacks.Ids(folder, world);
        Fill(Behavior, BedrockPackKind.Behavior);
        Fill(Resource, BedrockPackKind.Resource);
        OnPropertyChanged(nameof(HasBehavior));
        OnPropertyChanged(nameof(HasResource));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(ForceResource));

        void Fill(ObservableCollection<BedrockPackItem> items, BedrockPackKind kind)
        {
            items.Clear();
            foreach (var pack in BedrockPacks.List(folder, world, kind))
            {
                var missing = BedrockPacks.IsMissingSomething(pack, ids);
                items.Add(new BedrockPackItem(pack,
                    missing ? Localizer.Get("Packs_MissingNeed")
                    : pack.IsWorlds ? Localizer.Get("Packs_FromWorld")
                    : pack.Needs.Count > 0 ? Localizer.Get("Packs_HasNeeds")
                    : string.Empty,
                    missing, HasWorld, !_isRunning(), SetActive));
            }
        }
    }

    /// <summary>The server started or stopped: what it had not read, it has now.</summary>
    internal void ServerChanged(bool started)
    {
        if (started) NeedsRestart = false;
        Refresh();
    }

    private void SetActive(BedrockPackItem item, bool active) =>
        Do(() => BedrockPacks.SetActive(_config.FolderPath, _world(), item.Pack, active));

    [RelayCommand]
    private void MoveUp(BedrockPackItem item) => Do(() => BedrockPacks.Move(_config.FolderPath, _world(), item.Pack, -1));

    [RelayCommand]
    private void MoveDown(BedrockPackItem item) => Do(() => BedrockPacks.Move(_config.FolderPath, _world(), item.Pack, 1));

    [RelayCommand]
    private async Task Delete(BedrockPackItem item)
    {
        if (!await Shell.Dialogs.ConfirmAsync(Localizer.Format("Packs_ConfirmDeleteFmt", item.Name), Localizer.Get("Packs")))
            return;
        Do(() =>
        {
            if (_isRunning()) throw new UserFacingException(Localizer.Get("Packs_StopToReplace"));
            BedrockPacks.Delete(_config.FolderPath, _world(), item.Pack);
        });
    }

    /// <summary>Brings what is in some files, packs or worlds, and has the world use the packs.</summary>
    public async Task ImportAsync(IReadOnlyList<string> files)
    {
        if (IsBusy) return;
        IsBusy = true;
        Problem = null;
        Status = Localizer.Get("Worlds_Working");
        var done = new List<string>();
        var problems = new List<string>();
        foreach (var file in files)
        {
            try
            {
                done.Add(await ImportAsync(file));
            }
            catch (Exception ex)
            {
                problems.Add(Path.GetFileName(file) + ": " + ErrorMessages.Describe(ex));
            }
        }
        IsBusy = false;
        Status = done.Count > 0 ? string.Join(Environment.NewLine, done) : null;
        Problem = problems.Count > 0 ? string.Join(Environment.NewLine, problems) : null;
        Refresh();
    }

    private async Task<string> ImportAsync(string file)
    {
        var folder = _config.FolderPath;
        if (Path.GetExtension(file).Equals(BedrockWorlds.Extension, StringComparison.OrdinalIgnoreCase))
        {
            var name = await Task.Run(() => BedrockWorlds.Import(folder, file));
            return Localizer.Format("Packs_WorldBroughtFmt", name);
        }

        var stopped = !_isRunning();
        var packs = await Task.Run(() => BedrockPacks.Import(folder, file, stopped));
        var world = _world();
        var names = string.Join(", ", packs.Select(p => p.Name).Distinct());
        // Bringing it is asking for it. One that needs something that is not here waits for it.
        if (!BedrockPacks.CanChoose(folder, world)) return Localizer.Format("Packs_BroughtNoWorldFmt", names);
        var ids = BedrockPacks.Ids(folder, world);
        var ready = packs.Where(p => !BedrockPacks.IsMissingSomething(p, ids)).ToList();
        foreach (var pack in ready) BedrockPacks.SetActive(folder, world, pack, active: true);
        if (ready.Count > 0) NeedsRestart = _isRunning();
        return Localizer.Format(ready.Count == packs.Count ? "Packs_BroughtFmt" : "Packs_BroughtMissingFmt", names);
    }

    private void Do(Action change)
    {
        Problem = null;
        Status = null;
        try
        {
            change();
            NeedsRestart |= _isRunning();
        }
        catch (Exception ex)
        {
            Problem = ErrorMessages.Describe(ex);
        }
        Refresh();
    }
}
