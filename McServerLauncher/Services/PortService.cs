using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

namespace McServerLauncher.Services;

/// <summary>
/// Checks which ports are in use on the machine (by any application) and helps find the next free
/// one. TCP and UDP are asked separately because they are separate namespaces.
/// </summary>
public class PortService
{
    /// <summary>True if any system process is listening on that TCP port.</summary>
    public bool IsPortInUse(int port)
    {
        try
        {
            var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
            return listeners.Any(ep => ep.Port == port);
        }
        catch (Exception ex)
        {
            Safe.Note("Ports", "the TCP listeners could not be listed, not blocking the port", ex);
            // If it can't be queried, don't block to be safe.
            return false;
        }
    }

    /// <summary>
    /// First free port from <paramref name="start"/> that is not in use by the system nor in
    /// the <paramref name="alsoAvoid"/> set (e.g. ports of other registered servers). Returns
    /// null if every port up to 65535 is taken, so the caller can react instead of silently
    /// getting a busy port back. The system's listener table is snapshotted once for the whole
    /// scan (instead of re-queried per port).
    /// </summary>
    public int? FindFreePort(int start, ISet<int> alsoAvoid)
    {
        HashSet<int>? inUse = null;
        try
        {
            inUse = IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
                .Select(ep => ep.Port)
                .ToHashSet();
        }
        catch
        {
            // If the table can't be queried, fall back to only avoiding the known ports.
        }

        for (var port = start; port <= 65535; port++)
        {
            if (!alsoAvoid.Contains(port) && inUse?.Contains(port) != true)
                return port;
        }
        return null;
    }

    // --- UDP ---
    // A separate table, and asking the wrong one is not a near miss. Minecraft Java is TCP and
    // Bedrock is UDP, and a port can be busy on one while free on the other, so checking Bedrock's
    // port against the TCP table would hand out a port something else is already using — and the
    // clash would only show up as a Geyser that silently fails to bind.

    /// <summary>True if any system process is listening on that UDP port.</summary>
    public bool IsUdpPortInUse(int port)
    {
        try
        {
            var listeners = IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners();
            return listeners.Any(ep => ep.Port == port);
        }
        catch (Exception ex)
        {
            Safe.Note("Ports", "the UDP listeners could not be listed, not blocking the port", ex);
            // Same choice as the TCP one: if it can't be queried, don't block.
            return false;
        }
    }

    /// <summary>
    /// First free UDP port from <paramref name="start"/>, skipping <paramref name="alsoAvoid"/>.
    /// Null when everything up to 65535 is taken.
    /// </summary>
    public int? FindFreeUdpPort(int start, ISet<int> alsoAvoid) =>
        FindFreeUdpPort(start, alsoAvoid, out _);

    /// <summary>
    /// First free UDP port from <paramref name="start"/>, skipping <paramref name="alsoAvoid"/>.
    /// Null when everything up to 65535 is taken. <paramref name="systemPortsRead"/> says whether
    /// the system's UDP table could actually be read.
    /// </summary>
    /// <remarks>
    /// The flag exists because the two answers used to be indistinguishable. When the table cannot
    /// be queried every port looks free, so the search returns <paramref name="start"/> — the same
    /// value it returns when it has genuinely checked and the port is available. A caller handing
    /// that port to Geyser could not tell "19132 is free" from "I have no idea what is bound", and
    /// the difference only surfaced later as a Geyser that silently failed to bind.
    /// </remarks>
    public int? FindFreeUdpPort(int start, ISet<int> alsoAvoid, out bool systemPortsRead)
    {
        HashSet<int>? inUse = null;
        try
        {
            inUse = IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners()
                .Select(ep => ep.Port)
                .ToHashSet();
        }
        catch
        {
            // As above: fall back to only avoiding the ports we already know about — but say so
            // through systemPortsRead rather than passing the guess off as a checked answer.
        }

        systemPortsRead = inUse is not null;

        for (var port = start; port <= 65535; port++)
        {
            if (!alsoAvoid.Contains(port) && inUse?.Contains(port) != true)
                return port;
        }
        return null;
    }

    // --- Identify the PID listening on a port (to free it) ---

    // System DLL, looked up in System32 only: never beside the exe or on PATH, where one could be planted.
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int pdwSize, bool bOrder,
        int ulAf, int tableClass, int reserved);

    private const int AF_INET = 2;
    private const int AF_INET6 = 23;
    private const uint ErrorInsufficientBuffer = 122;
    private const int TCP_TABLE_OWNER_PID_LISTENER = 3;

    /// <summary>PID of the process listening (LISTEN) on that TCP port, or null.</summary>
    /// <remarks>
    /// Null also means "could not tell" (the table could not be read, <c>ss</c> is missing): it is
    /// only ever used to describe a port already known to be busy, never to decide a port is free.
    /// </remarks>
    public int? GetListeningPid(int port)
    {
        if (OperatingSystem.IsWindows()) return GetListeningPidWindows(port);
        if (OperatingSystem.IsLinux()) return GetListeningPidLinux(port);
        return null;
    }

    /// <summary>Linux: parse 'ss -ltnp' to find the PID listening on the port.</summary>
    private static int? GetListeningPidLinux(int port)
    {
        try
        {
            var output = ProcessRunner.Run("ss", new[] { "-ltnpH" }, TimeSpan.FromSeconds(4)).Output;

            foreach (var line in output.Split('\n'))
            {
                // The listening line contains the local address ":<port>" and users:(("name",pid=NNN,fd=N)).
                if (!Regex.IsMatch(line, $@":{port}\b")) continue;
                var m = Regex.Match(line, @"pid=(\d+)");
                if (m.Success && int.TryParse(m.Groups[1].Value, out var pid))
                    return pid;
            }
        }
        catch
        {
            // ss not available or no permission: we just can't identify the PID.
        }
        return null;
    }

    // The IPv4 table, then the IPv6 one: a server that listens on [::] (and so, dual-stack, on both)
    // is only in the second, and the port dialog could not say who held it.
    // Row layouts: MIB_TCPROW_OWNER_PID (24 bytes: port at 8, pid at 20) and MIB_TCP6ROW_OWNER_PID
    // (56 bytes: 16-byte address, scope, port at 20, remote address and scope, state, pid at 52).
    [SupportedOSPlatform("windows")]
    private static int? GetListeningPidWindows(int port)
        => ListeningPidIn(AF_INET, port, rowSize: 24, portOffset: 8, pidOffset: 20)
           ?? ListeningPidIn(AF_INET6, port, rowSize: 56, portOffset: 20, pidOffset: 52);

    [SupportedOSPlatform("windows")]
    private static int? ListeningPidIn(int family, int port, int rowSize, int portOffset, int pidOffset)
    {
        // The first call only asks how big the table is; "buffer too small" is its normal answer.
        // Any other failure means the table cannot be read at all.
        var size = 0;
        var probe = GetExtendedTcpTable(IntPtr.Zero, ref size, true, family, TCP_TABLE_OWNER_PID_LISTENER, 0);
        if (probe != ErrorInsufficientBuffer || size <= 0) return null;

        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buffer, ref size, true, family, TCP_TABLE_OWNER_PID_LISTENER, 0) != 0)
                return null;

            var count = Marshal.ReadInt32(buffer);
            for (var i = 0; i < count; i++)
            {
                var row = IntPtr.Add(buffer, 4 + i * rowSize);
                var raw = (uint)Marshal.ReadInt32(row, portOffset);
                var localPort = (int)(((raw & 0xFF) << 8) | ((raw & 0xFF00) >> 8));
                if (localPort == port)
                    return Marshal.ReadInt32(row, pidOffset);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
        return null;
    }
}
