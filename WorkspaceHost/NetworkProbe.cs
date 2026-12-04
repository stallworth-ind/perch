using System.ComponentModel;
using System.Net;
using System.Runtime.InteropServices;

namespace WorkspaceHost;

internal sealed record NetworkConnection(uint Pid, string Local, string Remote, string State);

// Windows owner-PID TCP tables: read-only, no driver, proxy, or elevation.
internal static class NetworkProbe
{
    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedTcpTable(nint table, ref int size,
        [MarshalAs(UnmanagedType.Bool)] bool sorted, int family, int tableClass, uint reserved);

    internal static IReadOnlyList<NetworkConnection> Read()
    {
        var result = new List<NetworkConnection>();
        ReadFamily(2, 24, result);
        ReadFamily(23, 56, result);
        return result;
    }

    internal static void VerifyLoopback()
    {
        foreach (var address in new[] { IPAddress.Loopback, IPAddress.IPv6Loopback })
        {
            using var listener = new System.Net.Sockets.TcpListener(address, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            using var client = new System.Net.Sockets.TcpClient(address.AddressFamily);
            client.Connect(address, port);
            using var server = listener.AcceptTcpClient();
            var rows = Read();
            string remote = (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? "[" + address + "]" : address.ToString()) + ":" + port;
            if (!rows.Any(r => r.Pid == (uint)Environment.ProcessId && r.Remote == remote && r.State == "ESTABLISHED"))
                throw new Exception("TCP probe omitted loopback owner, address, port, or state: " + remote);
        }
    }

    private static void ReadFamily(int family, int stride, List<NetworkConnection> result)
    {
        int size = 0;
        uint error = GetExtendedTcpTable(0, ref size, false, family, 5, 0);
        if (error != 122 && error != 0) throw new Win32Exception((int)error);
        for (int attempt = 0; attempt < 4; attempt++)
        {
            nint buffer = Marshal.AllocHGlobal(size);
            try
            {
                error = GetExtendedTcpTable(buffer, ref size, false, family, 5, 0);
                if (error == 122) continue;
                if (error != 0) throw new Win32Exception((int)error);
                int count = Marshal.ReadInt32(buffer);
                if (count < 0 || count > (size - 4) / stride) throw new InvalidOperationException("Invalid TCP table size.");
                for (int i = 0; i < count; i++)
                {
                    nint row = buffer + 4 + i * stride;
                    uint state = unchecked((uint)Marshal.ReadInt32(row, family == 2 ? 0 : 48));
                    if (state == 2) continue; // Listening sockets are not outgoing traffic.
                    string Address(int offset, int scopeOffset)
                    {
                        var bytes = new byte[family == 2 ? 4 : 16];
                        Marshal.Copy(row + offset, bytes, 0, bytes.Length);
                        return family == 2 ? new IPAddress(bytes).ToString() :
                            "[" + new IPAddress(bytes, unchecked((uint)Marshal.ReadInt32(row, scopeOffset))) + "]";
                    }
                    int Port(int offset) => Marshal.ReadByte(row, offset) * 256 + Marshal.ReadByte(row, offset + 1);
                    string local = Address(family == 2 ? 4 : 0, 16) + ":" + Port(family == 2 ? 8 : 20);
                    string remote = Address(family == 2 ? 12 : 24, 40) + ":" + Port(family == 2 ? 16 : 44);
                    string label = state switch { 1 => "CLOSED", 3 => "SYN_SENT", 4 => "SYN_RECEIVED", 5 => "ESTABLISHED", 6 => "FIN_WAIT_1", 7 => "FIN_WAIT_2", 8 => "CLOSE_WAIT", 9 => "CLOSING", 10 => "LAST_ACK", 11 => "TIME_WAIT", 12 => "DELETE_TCB", _ => state.ToString() };
                    result.Add(new(unchecked((uint)Marshal.ReadInt32(row, family == 2 ? 20 : 52)), local, remote, label));
                }
                return;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        throw new InvalidOperationException("TCP table changed repeatedly; retrying next sample.");
    }
}
