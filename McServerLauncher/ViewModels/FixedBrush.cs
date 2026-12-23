using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace McServerLauncher.ViewModels;

/// <summary>A brush for a colour known when the app is written, not one the user can change.</summary>
internal static class FixedBrush
{
    /// <summary>One that never changes, so every view and thread can share it.</summary>
    internal static IBrush Of(string hex) => new ImmutableSolidColorBrush(Color.Parse(hex));
}
