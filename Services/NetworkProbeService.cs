using System.Net.NetworkInformation;
using System.Net.Sockets;
using GVRemoteControl.Models;

namespace GVRemoteControl.Services;

public sealed record ComputerProbeResult(
    bool IsOnline,
    bool TeamViewerPortOpen,
    bool VncPortOpen,
    bool RdpPortOpen,
    DateTime? LastSeenUtc);

/// <summary>
/// Performs lightweight ICMP ping and TCP port availability checks (TV 5938, VNC 5900, RDP 3389).
/// </summary>
public sealed class NetworkProbeService
{
    public async Task<ComputerProbeResult> ProbeAsync(
        ComputerItem computer,
        int pingTimeoutMs,
        int portTimeoutMs,
        CancellationToken cancellationToken = default)
    {
        string target = !string.IsNullOrWhiteSpace(computer.IpAddress)
            ? computer.IpAddress
            : computer.HostName;

        if (string.IsNullOrWhiteSpace(target))
        {
            return new ComputerProbeResult(false, false, false, false, computer.LastSeenUtc);
        }

        bool pingOk = await PingAsync(target, pingTimeoutMs, cancellationToken);
        Task<bool> tvTask = CheckTcpPortAsync(target, 5938, portTimeoutMs, cancellationToken);
        Task<bool> vncTask = CheckTcpPortAsync(target, 5900, portTimeoutMs, cancellationToken);
        Task<bool> rdpTask = CheckTcpPortAsync(target, 3389, portTimeoutMs, cancellationToken);

        await Task.WhenAll(tvTask, vncTask, rdpTask);

        bool tvOpen = tvTask.Result;
        bool vncOpen = vncTask.Result;
        bool rdpOpen = rdpTask.Result;
        bool isOnline = pingOk || tvOpen || vncOpen || rdpOpen;

        return new ComputerProbeResult(
            isOnline,
            tvOpen,
            vncOpen,
            rdpOpen,
            isOnline ? DateTime.UtcNow : computer.LastSeenUtc);
    }

    public async Task<bool> PingAsync(string hostOrIp, int timeoutMs, CancellationToken cancellationToken)
    {
        try
        {
            using var ping = new Ping();
            cancellationToken.ThrowIfCancellationRequested();
            PingReply reply = await ping.SendPingAsync(hostOrIp, Math.Clamp(timeoutMs, 100, 3000));
            return reply.Status == IPStatus.Success;
        }
        catch
        {
            return false;
        }
    }

    public async Task<bool> CheckTcpPortAsync(
        string hostOrIp,
        int port,
        int timeoutMs,
        CancellationToken cancellationToken)
    {
        try
        {
            using var client = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(Math.Clamp(timeoutMs, 100, 3000));
            await client.ConnectAsync(hostOrIp, port, timeoutCts.Token);
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }
}
