namespace McServerLauncher.Services;

/// <summary>
/// The memory ceilings of the servers running or getting ready to, so the next one to start knows
/// what is left.
/// </summary>
/// <remarks>
/// <para>
/// It adds up ceilings, not memory in use: a ceiling is what a server is allowed to grow to, and the
/// budget is about not letting every server grow to the whole machine at once. A server in Manual
/// mode reserves its own <c>MaxRamGb</c> and is never lowered; only Automatic ones adapt to what
/// is left.
/// </para>
/// <para>
/// App-wide state, like <see cref="NotificationPreferences.Global"/>: one machine, one budget.
/// </para>
/// </remarks>
public static class MemoryBudget
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, long> Reserved = new(StringComparer.Ordinal);

    /// <summary>What the other servers have set aside, in MB.</summary>
    /// <remarks>
    /// To show, not to start with: by the time the answer is used another server may have taken that
    /// memory. A start goes through <see cref="PlanAndReserve"/>.
    /// </remarks>
    public static long ReservedByOthersMb(string serverId)
    {
        lock (Gate)
            return Reserved.Where(r => r.Key != serverId).Sum(r => r.Value);
    }

    /// <summary>
    /// Decides a server's memory from what the others have set aside, and sets its ceiling aside, as
    /// one step. Replaces an earlier reservation of the same server.
    /// </summary>
    /// <remarks>
    /// One step because two are not enough even when each one locks: a second server that starts
    /// between the look and the note sees the same free memory, and both are given all of it.
    /// </remarks>
    /// <param name="serverId">The server that is starting.</param>
    /// <param name="plan">
    /// Works out the plan from the MB the others have set aside. It runs while every other start
    /// waits, so only arithmetic goes in it: nothing that reads the disk or starts a JVM.
    /// </param>
    /// <returns>The plan, whose ceiling is held until <see cref="Release"/>.</returns>
    public static MemoryPlan PlanAndReserve(string serverId, Func<long, MemoryPlan> plan)
    {
        lock (Gate)
        {
            var decided = plan(ReservedByOthersMb(serverId));
            Reserved[serverId] = decided.CeilingMb;
            return decided;
        }
    }

    /// <summary>
    /// Gives back the ceiling of a server that stopped, or whose start was abandoned. Harmless if it
    /// had none.
    /// </summary>
    public static void Release(string serverId)
    {
        lock (Gate) Reserved.Remove(serverId);
    }

    /// <summary>What one server has set aside, in MB, or null. For tests, which share the budget.</summary>
    internal static long? ReservedMb(string serverId)
    {
        lock (Gate) return Reserved.TryGetValue(serverId, out var mb) ? mb : null;
    }

    /// <summary>Forgets every reservation. For tests.</summary>
    internal static void Clear()
    {
        lock (Gate) Reserved.Clear();
    }
}
