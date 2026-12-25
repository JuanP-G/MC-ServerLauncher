using McServerLauncher.ViewModels;

namespace MediaRecorder;

/// <summary>The app's window as a scene needs it: copying works, and leaves this computer's clipboard alone.</summary>
internal sealed class StageWindow : IAppWindow
{
    public bool Exists => true;
    public bool IsHidden => false;
    public bool IsInactive => false;
    public Task<bool> CopyAsync(string text) => Task.FromResult(true);
    public Task<bool> CopyFileAsync(string path) => Task.FromResult(true);
}
