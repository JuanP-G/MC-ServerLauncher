using System.Reflection;

namespace MediaRecorder;

/// <summary>
/// Reaches the members of the app that are not public. One place, so that when one is renamed the recorder
/// stops saying which, instead of with a null reference.
/// </summary>
internal static class Hidden
{
    private const BindingFlags Any =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

    /// <summary>The value of a field or a property; <paramref name="target"/> is null for a static one.</summary>
    public static T Get<T>(Type type, object? target, string name) =>
        (T)(type.GetField(name, Any) is { } field ? field.GetValue(target)
            : (type.GetProperty(name, Any) ?? throw Missing(type, name)).GetValue(target))!;

    public static void Set(object target, string name, object? value)
    {
        var type = target.GetType();
        if (type.GetField(name, Any) is { } field) field.SetValue(target, value);
        else (type.GetProperty(name, Any) ?? throw Missing(type, name)).SetValue(target, value);
    }

    /// <summary>Sets a static property.</summary>
    public static void Set(Type type, string name, object? value) =>
        (type.GetProperty(name, Any) ?? throw Missing(type, name)).SetValue(null, value);

    public static void Call(object target, string name, params object[] args) =>
        (target.GetType().GetMethod(name, Any) ?? throw Missing(target.GetType(), name)).Invoke(target, args);

    /// <summary>A new instance of a class of the app that is internal.</summary>
    public static object New(string fullName, params object?[] args)
    {
        var type = typeof(McServerLauncher.App).Assembly.GetType(fullName)
            ?? throw new MissingMemberException($"{fullName} is no longer in the app: update tools/media-recorder.");
        return Activator.CreateInstance(type, Any & ~BindingFlags.Static | BindingFlags.CreateInstance, null, args, null)!;
    }

    private static MissingMemberException Missing(Type type, string name) =>
        new($"{type.Name}.{name} is no longer in the app: update tools/media-recorder.");
}
