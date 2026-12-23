using Avalonia.Data.Converters;
using McServerLauncher.ViewModels;

namespace McServerLauncher.Converters;

/// <summary>The verdict's colour, from its state.</summary>
public static class StepStateConverters
{
    public static readonly FuncValueConverter<StepState, bool> IsFair = new(s => s == StepState.Fair);
    public static readonly FuncValueConverter<StepState, bool> IsBad = new(s => s == StepState.Bad);
}
