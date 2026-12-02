using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Management;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using GVRemoteControl.Data;
using GVRemoteControl.Helpers;
using GVRemoteControl.Models;

namespace GVRemoteControl.Services;

public sealed record ScanProgress(
    int Completed,
    int Total,
    int OnlineCount,
    string CurrentHostName);

public sealed record NetworkScanSummary(
    int TotalScanned,
    int OnlineCount,
    bool WasCancelled);

/// <summary>
/// Multi-threaded network scanner using Ping, DNS IPv4 resolution, SendARP (MAC),
/// TCP port probes (5900/5938/3389), WTS active session lookup, and Remote Registry fallback.
/// </summary>
public sealed class NetworkScannerService
{
    private const int PortVnc = 5900;
    private const int PortTeamViewer = 5938;
    private const int PortRdp = 3389;
    private static readonly TimeSpan RemoteQueryTimeout = TimeSpan.FromMilliseconds(2000);

    private readonly NetworkProbeService _probeService;
    private readonly ComputerRepository _repository;

    public NetworkScannerService(
        NetworkProbeService probeService,
        ComputerRepository repository)
    {
        _probeService = probeService;
        _repository = repository;
    }

    public async Task<NetworkScanSummary> ScanAllAsync(
        IReadOnlyList<ComputerItem> computers,
        AppSettings settings,
        IProgress<ScanProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (computers.Count == 0)
        {
            return new NetworkScanSummary(0, 0, false);
        }

        Dictionary<string, AdUserItem> userMap = await BuildAdUserMapAsync(cancellationToken);

        int completed = 0;
        int onlineCount = 0;
        bool wasCancelled = false;

        var options = new ParallelOptions
        {
            MaxDegreeOfParallelism = Math.Clamp(settings.ScanConcurrencyLimit, 1, 128),
            CancellationToken = cancellationToken
        };

        try
        {
            await Parallel.ForEachAsync(computers, options, async (computer, ct) =>
            {
                bool isOnline = await ScanComputerCoreAsync(computer, settings, userMap, ct);

                int done = Interlocked.Increment(ref completed);
                int currentOnline = isOnline
                    ? Interlocked.Increment(ref onlineCount)
                    : Volatile.Read(ref onlineCount);

                progress?.Report(new ScanProgress(done, computers.Count, currentOnline, computer.HostName));
            });
        }
        catch (OperationCanceledException)
        {
            wasCancelled = true;
        }

        return new NetworkScanSummary(completed, Volatile.Read(ref onlineCount), wasCancelled);
    }

    public async Task<bool> ScanSingleComputerAsync(
        ComputerItem computer,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        Dictionary<string, AdUserItem> userMap = await BuildAdUserMapAsync(cancellationToken);
        return await ScanComputerCoreAsync(computer, settings, userMap, cancellationToken);
    }

    private async Task<Dictionary<string, AdUserItem>> BuildAdUserMapAsync(CancellationToken cancellationToken)
    {
        List<AdUserItem> users = await _repository.GetAllAdUsersAsync(cancellationToken);
        var map = new Dictionary<string, AdUserItem>(StringComparer.OrdinalIgnoreCase);
        foreach (AdUserItem user in users)
        {
            string normalizedSam = LoginNormalizer.Normalize(user.SamAccountName);
            if (!string.IsNullOrWhiteSpace(normalizedSam))
            {
                map[normalizedSam] = user;
            }
        }
        return map;
    }

    private async Task<bool> ScanComputerCoreAsync(
        ComputerItem computer,
        AppSettings settings,
        IReadOnlyDictionary<string, AdUserItem> userMap,
        CancellationToken cancellationToken)
    {
        string resolvedIp = await ResolveIpv4Async(computer.HostName, settings.PingTimeoutMs, cancellationToken)
            ?? computer.IpAddress;

        string probeTarget = !string.IsNullOrWhiteSpace(resolvedIp)
            ? resolvedIp
            : computer.HostName;

        if (string.IsNullOrWhiteSpace(probeTarget))
        {
            return false;
        }

        Task<bool> pingTask = _probeService.PingAsync(probeTarget, settings.PingTimeoutMs, cancellationToken);
        Task<bool> vncTask = _probeService.CheckTcpPortAsync(probeTarget, PortVnc, settings.PortCheckTimeoutMs, cancellationToken);
        Task<bool> tvTask = _probeService.CheckTcpPortAsync(probeTarget, PortTeamViewer, settings.PortCheckTimeoutMs, cancellationToken);
        Task<bool> rdpTask = _probeService.CheckTcpPortAsync(probeTarget, PortRdp, settings.PortCheckTimeoutMs, cancellationToken);

        await Task.WhenAll(pingTask, vncTask, tvTask, rdpTask);

        bool pingOk = pingTask.Result;
        bool vncOpen = vncTask.Result;
        bool tvOpen = tvTask.Result;
        bool rdpOpen = rdpTask.Result;
        bool isOnline = pingOk || vncOpen || tvOpen || rdpOpen;

        string macAddress = computer.MacAddress;
        if (!string.IsNullOrWhiteSpace(resolvedIp))
        {
            string? arpMac = await TryResolveMacViaArpAsync(resolvedIp, cancellationToken);
            if (!string.IsNullOrWhiteSpace(arpMac))
            {
                macAddress = arpMac;
            }
        }

        string currentUserLogin = LoginNormalizer.Normalize(computer.CurrentUserLogin);
        string currentUserFullName = computer.CurrentUserFullName;
        string sessionStatus = isOnline ? "Offline" : "Offline";
        string teamViewerId = computer.TeamViewerId;
        string? activeSessionLogin = null;
        string sessionMethod = "WTS";

        if (isOnline)
        {
            string rpcTarget = !string.IsNullOrWhiteSpace(computer.HostName) ? computer.HostName : resolvedIp;

            (string? wtsUser, string wtsStatus) = await TryQueryWtsSessionAsync(rpcTarget, cancellationToken);
            string normalizedWtsUser = LoginNormalizer.Normalize(wtsUser);
            if (!string.IsNullOrWhiteSpace(normalizedWtsUser))
            {
                currentUserLogin = normalizedWtsUser;
                sessionStatus = wtsStatus;
                if (string.Equals(wtsStatus, "Active", StringComparison.OrdinalIgnoreCase))
                {
                    activeSessionLogin = normalizedWtsUser;
                    sessionMethod = "WTS";
                }
            }
            else
            {
                string? wmiUser = await TryQueryWmiActiveUserAsync(rpcTarget, cancellationToken);
                if (!string.IsNullOrWhiteSpace(wmiUser))
                {
                    currentUserLogin = wmiUser;
                    sessionStatus = "Active";
                    activeSessionLogin = wmiUser;
                    sessionMethod = "WMI";
                }
                else
                {
                    sessionStatus = string.IsNullOrWhiteSpace(wtsStatus) ? "Offline" : wtsStatus;
                    string? lastLoggedUser = await TryReadLastLoggedOnUserAsync(rpcTarget, cancellationToken);
                    if (!string.IsNullOrWhiteSpace(lastLoggedUser))
                    {
                        currentUserLogin = lastLoggedUser;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(currentUserLogin) &&
                userMap.TryGetValue(currentUserLogin, out AdUserItem? matchedUser))
            {
                currentUserFullName = matchedUser.DisplayName;
            }
            else if (!string.IsNullOrWhiteSpace(currentUserLogin) &&
                     !string.Equals(LoginNormalizer.Normalize(computer.CurrentUserLogin), currentUserLogin, StringComparison.OrdinalIgnoreCase))
            {
                currentUserFullName = currentUserLogin;
            }

            if (string.IsNullOrWhiteSpace(teamViewerId))
            {
                string? remoteTvId = await TryReadTeamViewerClientIdAsync(rpcTarget, cancellationToken);
                if (!string.IsNullOrWhiteSpace(remoteTvId))
                {
                    teamViewerId = remoteTvId;
                }
            }
        }

        // Persist detected active session into ScanAndConnectHistory.
        if (!string.IsNullOrWhiteSpace(activeSessionLogin))
        {
            await _repository.AddHistoryEntryAsync(new ScanAndConnectHistoryItem
            {
                ComputerId = computer.Id,
                HostName = computer.HostName,
                IpAddress = resolvedIp,
                ActionType = "SessionScan",
                Method = sessionMethod,
                UserLogin = activeSessionLogin,
                Success = true,
                Details = $"Активная сессия ({sessionMethod}): {activeSessionLogin}"
            }, cancellationToken);
        }

        string? assignedUserLogin = LoginNormalizer.NormalizeOrNull(computer.PinnedUserLogin);
        string? assignedUserFullName = computer.PinnedUserFullName;

        if (computer.IsUserPinned)
        {
            if (assignedUserLogin is not null &&
                userMap.TryGetValue(assignedUserLogin, out AdUserItem? pinnedUser))
            {
                assignedUserFullName = pinnedUser.DisplayName;
            }
        }
        else
        {
            string? frequentLogin = LoginNormalizer.NormalizeOrNull(
                await _repository.GetMostFrequentUserLoginAsync(computer.Id, cancellationToken))
                ?? activeSessionLogin;

            if (!string.IsNullOrWhiteSpace(frequentLogin))
            {
                assignedUserLogin = frequentLogin;
                assignedUserFullName = userMap.TryGetValue(frequentLogin, out AdUserItem? freqUser)
                    ? freqUser.DisplayName
                    : frequentLogin;
            }
        }

        string effectiveLogin = LoginNormalizer.Normalize(!string.IsNullOrWhiteSpace(assignedUserLogin)
            ? assignedUserLogin
            : currentUserLogin);
        bool isAdLocked = !string.IsNullOrWhiteSpace(effectiveLogin) &&
                          userMap.TryGetValue(effectiveLogin, out AdUserItem? effectiveUser) &&
                          effectiveUser.IsLockedOut;
        DateTime? lastSeen = isOnline ? DateTime.UtcNow : computer.LastSeenUtc;

        await ApplyScanUpdatesAsync(
            computer,
            resolvedIp,
            macAddress,
            isOnline,
            lastSeen,
            tvOpen,
            vncOpen,
            rdpOpen,
            currentUserLogin,
            currentUserFullName,
            assignedUserLogin,
            assignedUserFullName,
            sessionStatus,
            isAdLocked,
            teamViewerId,
            cancellationToken);

        await _repository.UpdateScanResultAsync(computer, cancellationToken);
        return isOnline;
    }

    private static async Task ApplyScanUpdatesAsync(
        ComputerItem computer,
        string ipAddress,
        string macAddress,
        bool isOnline,
        DateTime? lastSeenUtc,
        bool tvOpen,
        bool vncOpen,
        bool rdpOpen,
        string currentUserLogin,
        string currentUserFullName,
        string? assignedUserLogin,
        string? assignedUserFullName,
        string sessionStatus,
        bool isAdLocked,
        string teamViewerId,
        CancellationToken cancellationToken)
    {
        void Apply()
        {
            computer.IpAddress = ipAddress;
            computer.MacAddress = macAddress;
            computer.IsOnline = isOnline;
            computer.LastSeenUtc = lastSeenUtc;
            computer.TeamViewerPortOpen = tvOpen;
            computer.VncPortOpen = vncOpen;
            computer.RdpPortOpen = rdpOpen;
            computer.CurrentUserLogin = LoginNormalizer.Normalize(currentUserLogin);
            computer.CurrentUserFullName = currentUserFullName;
            computer.AssignedUserLogin = LoginNormalizer.NormalizeOrNull(assignedUserLogin);
            computer.PinnedUserFullName = assignedUserFullName;
            computer.UserSessionStatus = sessionStatus;
            computer.IsAdUserLockedOut = isAdLocked;
            computer.TeamViewerId = teamViewerId;
        }

        Dispatcher? dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            Apply();
            return;
        }

        await dispatcher.InvokeAsync(() =>
        {
            if (!cancellationToken.IsCancellationRequested)
            {
                Apply();
            }
        }, DispatcherPriority.Background);
    }

    private static async Task<string?> ResolveIpv4Async(
        string hostName,
        int timeoutMs,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(hostName))
        {
            return null;
        }

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(Math.Clamp(timeoutMs, 200, 3000));

            IPAddress[] addresses = await Dns.GetHostAddressesAsync(hostName.Trim(), timeoutCts.Token);
            IPAddress? ipv4 = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            return ipv4?.ToString();
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string?> TryResolveMacViaArpAsync(
        string ipAddressString,
        CancellationToken cancellationToken)
    {
        if (!IPAddress.TryParse(ipAddressString.Trim(), out IPAddress? ipAddress) ||
            ipAddress.AddressFamily != AddressFamily.InterNetwork)
        {
            return null;
        }

        try
        {
            return await Task.Run(() =>
            {
                byte[] addrBytes = ipAddress.GetAddressBytes();
                uint destIp = BitConverter.ToUInt32(addrBytes, 0);
                byte[] macAddr = new byte[6];
                uint macAddrLen = (uint)macAddr.Length;

                uint result = NativeMethods.SendARP(destIp, 0, macAddr, ref macAddrLen);
                if (result != 0 || macAddrLen != 6)
                {
                    return null;
                }

                return string.Join(":", macAddr.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));
            }, cancellationToken).WaitAsync(TimeSpan.FromMilliseconds(800), cancellationToken);
        }
        catch
        {
            return null;
        }
    }

    private static async Task<(string? UserLogin, string SessionStatus)> TryQueryWtsSessionAsync(
        string serverName,
        CancellationToken cancellationToken)
    {
        try
        {
            return await Task.Run(() => QueryWtsSessionSync(serverName), cancellationToken)
                .WaitAsync(RemoteQueryTimeout, cancellationToken);
        }
        catch
        {
            return (null, "Offline");
        }
    }

    private static (string? UserLogin, string SessionStatus) QueryWtsSessionSync(string serverName)
    {
        nint serverHandle = nint.Zero;
        nint sessionsPtr = nint.Zero;
        try
        {
            serverHandle = NativeMethods.WTSOpenServer(serverName);
            if (serverHandle == nint.Zero)
            {
                return (null, "Offline");
            }

            if (!NativeMethods.WTSEnumerateSessions(serverHandle, 0, 1, out sessionsPtr, out int count))
            {
                return (null, "Offline");
            }

            int dataSize = Marshal.SizeOf<NativeMethods.WtsSessionInfo>();
            string? disconnectedUser = null;

            for (int i = 0; i < count; i++)
            {
                nint currentPtr = sessionsPtr + (i * dataSize);
                var session = Marshal.PtrToStructure<NativeMethods.WtsSessionInfo>(currentPtr);

                if (session.State == NativeMethods.WtsConnectStateClass.WTSActive)
                {
                    string? userName = QueryWtsUserName(serverHandle, session.SessionId);
                    if (!string.IsNullOrWhiteSpace(userName))
                    {
                        return (userName, "Active");
                    }
                }
                else if (session.State == NativeMethods.WtsConnectStateClass.WTSDisconnected &&
                         disconnectedUser is null)
                {
                    string? userName = QueryWtsUserName(serverHandle, session.SessionId);
                    if (!string.IsNullOrWhiteSpace(userName))
                    {
                        disconnectedUser = userName;
                    }
                }
            }

            return disconnectedUser is not null
                ? (disconnectedUser, "Disconnected")
                : (null, "Offline");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or Win32Exception or SecurityException)
        {
            return (null, "Offline");
        }
        finally
        {
            if (sessionsPtr != nint.Zero)
            {
                NativeMethods.WTSFreeMemory(sessionsPtr);
            }

            if (serverHandle != nint.Zero)
            {
                NativeMethods.WTSCloseServer(serverHandle);
            }
        }
    }

    private static string? QueryWtsUserName(nint serverHandle, int sessionId)
    {
        if (!NativeMethods.WTSQuerySessionInformation(
                serverHandle,
                sessionId,
                NativeMethods.WtsInfoClass.WTSUserName,
                out nint buffer,
                out int bytesReturned))
        {
            return null;
        }

        try
        {
            if (buffer == nint.Zero || bytesReturned <= 2)
            {
                return null;
            }

            string? user = Marshal.PtrToStringUni(buffer);
            return string.IsNullOrWhiteSpace(user) ? null : user.Trim();
        }
        finally
        {
            if (buffer != nint.Zero)
            {
                NativeMethods.WTSFreeMemory(buffer);
            }
        }
    }

    private static async Task<string?> TryQueryWmiActiveUserAsync(
        string hostOrIp,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(hostOrIp))
        {
            return null;
        }

        try
        {
            return await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();

                var options = new ConnectionOptions
                {
                    Timeout = TimeSpan.FromSeconds(2)
                };

                var scope = new ManagementScope($@"\\{hostOrIp}\root\cimv2", options);
                scope.Connect();

                cancellationToken.ThrowIfCancellationRequested();

                var query = new ObjectQuery("SELECT UserName FROM Win32_ComputerSystem");
                var enumOptions = new System.Management.EnumerationOptions
                {
                    Timeout = TimeSpan.FromSeconds(2),
                    ReturnImmediately = true,
                    Rewindable = false
                };

                using var searcher = new ManagementObjectSearcher(scope, query, enumOptions);
                using ManagementObjectCollection results = searcher.Get();
                foreach (ManagementBaseObject obj in results)
                {
                    using (obj)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        string? rawUser = obj["UserName"]?.ToString();
                        string normalized = LoginNormalizer.Normalize(rawUser);
                        if (!string.IsNullOrWhiteSpace(normalized))
                        {
                            return normalized;
                        }
                    }
                }

                return null;
            }, cancellationToken).WaitAsync(TimeSpan.FromSeconds(2), cancellationToken);
        }
        catch (Exception ex) when (ex is COMException or ManagementException or UnauthorizedAccessException or OperationCanceledException or TimeoutException)
        {
            return null;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string?> TryReadLastLoggedOnUserAsync(
        string hostOrIp,
        CancellationToken cancellationToken)
    {
        try
        {
            return await Task.Run(() =>
            {
                using RegistryKey hklm = RegistryKey.OpenRemoteBaseKey(RegistryHive.LocalMachine, hostOrIp);
                using RegistryKey? key = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI");
                string? raw = key?.GetValue("LastLoggedOnUser")?.ToString();
                return LoginNormalizer.NormalizeOrNull(raw);
            }, cancellationToken).WaitAsync(RemoteQueryTimeout, cancellationToken);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException or Win32Exception or OperationCanceledException)
        {
            return null;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string?> TryReadTeamViewerClientIdAsync(
        string hostOrIp,
        CancellationToken cancellationToken)
    {
        try
        {
            return await Task.Run(() =>
            {
                using RegistryKey hklm = RegistryKey.OpenRemoteBaseKey(RegistryHive.LocalMachine, hostOrIp);
                foreach (string subKeyPath in new[] { @"SOFTWARE\TeamViewer", @"SOFTWARE\WOW6432Node\TeamViewer" })
                {
                    using RegistryKey? key = hklm.OpenSubKey(subKeyPath);
                    object? rawValue = key?.GetValue("ClientID");
                    if (rawValue is null)
                    {
                        continue;
                    }

                    string digits = rawValue switch
                    {
                        int i when i > 0 => i.ToString(CultureInfo.InvariantCulture),
                        long l when l > 0 => l.ToString(CultureInfo.InvariantCulture),
                        _ => new string(rawValue.ToString()?.Where(char.IsDigit).ToArray() ?? [])
                    };

                    if (!string.IsNullOrWhiteSpace(digits))
                    {
                        return digits;
                    }
                }

                return null;
            }, cancellationToken).WaitAsync(RemoteQueryTimeout, cancellationToken);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or SecurityException or IOException or Win32Exception or OperationCanceledException)
        {
            return null;
        }
        catch
        {
            return null;
        }
    }

    private static class NativeMethods
    {
        internal enum WtsConnectStateClass
        {
            WTSActive = 0,
            WTSConnected = 1,
            WTSConnectQuery = 2,
            WTSShadow = 3,
            WTSDisconnected = 4,
            WTSIdle = 5,
            WTSListen = 6,
            WTSReset = 7,
            WTSDown = 8,
            WTSInit = 9
        }

        internal enum WtsInfoClass
        {
            WTSUserName = 5
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        internal struct WtsSessionInfo
        {
            public int SessionId;
            public string WinStationName;
            public WtsConnectStateClass State;
        }

        [DllImport("iphlpapi.dll", ExactSpelling = true)]
        internal static extern uint SendARP(uint destIp, uint srcIp, [Out] byte[] macAddr, ref uint phyAddrLen);

        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        internal static extern nint WTSOpenServer(string pServerName);

        [DllImport("wtsapi32.dll")]
        internal static extern void WTSCloseServer(nint hServer);

        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool WTSEnumerateSessions(
            nint hServer,
            int reserved,
            int version,
            out nint ppSessionInfo,
            out int pCount);

        [DllImport("wtsapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool WTSQuerySessionInformation(
            nint hServer,
            int sessionId,
            WtsInfoClass wtsInfoClass,
            out nint ppBuffer,
            out int pBytesReturned);

        [DllImport("wtsapi32.dll")]
        internal static extern void WTSFreeMemory(nint pMemory);
    }
}
