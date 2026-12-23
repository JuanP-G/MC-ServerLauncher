using Avalonia.Threading;

namespace McServerLauncher.ViewModels;

/// <summary>Where the properties a view shows may be changed.</summary>
internal static class UiThread
{
    /// <summary>Runs it now when already there, so its caller sees the result; otherwise queues it.</summary>
    internal static void Run(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
            action();
        else
            Dispatcher.UIThread.Post(action);
    }
}
