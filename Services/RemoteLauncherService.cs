using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using GVRemoteControl.Data;
using GVRemoteControl.Models;

namespace GVRemoteControl.Services;

public sealed record ConnectionLaunchResult(bool Success, string Message);

/// <summary>
/// Launches remote administration sessions (TeamViewer with Hostname -> IP -> ID priority and VNC fallback,
/// TightVNC via temporary .vnc file, RDP, SMB Share, and Wake-on-LAN).
/// </summary>
public sealed class RemoteLauncherService
{
    public const string DefaultMethodValue = "Default";

    private const int TeamViewerPort = 5938;
    private const int VncPort = 5900;
    private const int ProbeTimeoutMs = 1000;

    private readonly DpapiCryptoService _cryptoService;
    private readonly ComputerRepository? _repository;

    public RemoteLauncherService(DpapiCryptoService cryptoService, ComputerRepository? repository = null)
    {
        _cryptoService = cryptoService;
        _repository = repository;
    }

    public static bool IsDefaultMethodPlaceholder(string? method)
    {
        if (string.IsNullOrWhiteSpace(method))
        {
            return true;
        }

        string trimmed = method.Trim();
        return string.Equals(trimmed, DefaultMethodValue, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "Auto", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "По умолчанию", StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "По умолчанию (из настроек)", StringComparison.OrdinalIgnoreCase);
    }

    public static string ResolveMethod(string? preferredMethod, string? globalDefaultMethod)
    {
        if (!IsDefaultMethodPlaceholder(preferredMethod))
        {
            return preferredMethod!.Trim();
        }

        if (!IsDefaultMethodPlaceholder(globalDefaultMethod))
        {
            return globalDefaultMethod!.Trim();
        }

        return "VNC";
    }

    public async Task<ConnectionLaunchResult> LaunchAsync(
        ComputerItem computer,
        string? method,
        AppSettings settings,
        IProgress<string>? statusProgress = null,
        CancellationToken cancellationToken = default)
    {
        string effectiveMethod = ResolveMethod(method, settings.DefaultConnectMethod);
        bool ownsConnectingFlag = !computer.IsConnecting;
        if (ownsConnectingFlag)
        {
            computer.IsConnecting = true;
        }

        ConnectionLaunchResult result;
        try
        {
            result = effectiveMethod switch
            {
                "TV" => await LaunchTeamViewerWithPriorityAsync(computer, settings, statusProgress, cancellationToken, forceVncFallback: false),
                "VNC" => await LaunchTightVncWithPriorityAsync(computer, settings, viewOnly: false, statusProgress, cancellationToken),
                "VNCViewOnly" => await LaunchTightVncWithPriorityAsync(computer, settings, viewOnly: true, statusProgress, cancellationToken),
                "RDP" => LaunchRdp(computer, statusProgress),
                "Share" => LaunchAdminShare(computer, statusProgress),
                "WakeOnLan" => await SendWakeOnLanAsync(computer, statusProgress, cancellationToken),
                _ => new ConnectionLaunchResult(false, $"Неизвестный способ подключения: {effectiveMethod}")
            };
        }
        finally
        {
            if (ownsConnectingFlag)
            {
                computer.IsConnecting = false;
            }
        }

        if (_repository is not null)
        {
            long computerId = computer.Id;
            string hostName = computer.HostName;
            string ipAddress = computer.IpAddress;
            string userLogin = computer.DisplayUserLogin;

            _ = Task.Run(async () =>
            {
                try
                {
                    await _repository.AddHistoryEntryAsync(new ScanAndConnectHistoryItem
                    {
                        ComputerId = computerId,
                        HostName = hostName,
                        IpAddress = ipAddress,
                        ActionType = "Connect",
                        Method = effectiveMethod,
                        UserLogin = userLogin,
                        Success = result.Success,
                        Details = result.Message
                    });
                }
                catch
                {
                    // Ignore background history logging errors so launches stay non-blocking.
                }
            });
        }

        return result;
    }

    private async Task<ConnectionLaunchResult> LaunchTeamViewerWithPriorityAsync(
        ComputerItem computer,
        AppSettings settings,
        IProgress<string>? statusProgress,
        CancellationToken cancellationToken,
        bool forceVncFallback)
    {
        bool shouldFallbackToVnc = forceVncFallback || settings.EnableTvToVncFallback;
        string tvPath = settings.TeamViewerPath;
        if (string.IsNullOrWhiteSpace(tvPath) || !File.Exists(tvPath))
        {
            if (shouldFallbackToVnc)
            {
                statusProgress?.Report($"TeamViewer не найден ({tvPath}). Переключение на TightVNC...");
                return await LaunchTightVncWithPriorityAsync(
                    computer,
                    settings,
                    viewOnly: false,
                    statusProgress,
                    cancellationToken);
            }

            return new ConnectionLaunchResult(
                false,
                $"Клиент TeamViewer не найден ({tvPath}). Проверьте путь в настройках.");
        }

        string encryptedPwd = !string.IsNullOrWhiteSpace(computer.EncryptedTvPassword)
            ? computer.EncryptedTvPassword
            : settings.DefaultTvPasswordEncrypted;
        string password = _cryptoService.Decrypt(encryptedPwd);
        TimeSpan waitTimeout = TimeSpan.FromSeconds(
            AppSettings.NormalizeTeamViewerWaitSeconds(settings.TeamViewerWaitSeconds));

        string? resolvedHostnameIp = null;
        bool hostnameAttemptedAndFailedWindow = false;

        // 1. Попытка по имени ПК (Hostname)
        if (!string.IsNullOrWhiteSpace(computer.HostName))
        {
            statusProgress?.Report($"Подключение к {computer.HostName} по имени (TeamViewer)...");
            resolvedHostnameIp = await TryResolveHostAddressAsync(computer.HostName, ProbeTimeoutMs, cancellationToken);

            if (!string.IsNullOrWhiteSpace(resolvedHostnameIp) &&
                await CheckTcpPortAsync(resolvedHostnameIp, TeamViewerPort, ProbeTimeoutMs, cancellationToken))
            {
                if (await TryLaunchTeamViewerAndWaitAsync(tvPath, computer.HostName, password, waitTimeout, cancellationToken))
                {
                    return new ConnectionLaunchResult(
                        true,
                        $"TeamViewer запущен для {computer.HostName} по имени.");
                }

                hostnameAttemptedAndFailedWindow = true;
            }
        }

        // 2. Попытка по IP-адресу (IpAddress), если шаг 1 не сработал или адрес отличается от резолва Hostname
        if (!string.IsNullOrWhiteSpace(computer.IpAddress))
        {
            bool sameIpAlreadyFailed = hostnameAttemptedAndFailedWindow &&
                string.Equals(resolvedHostnameIp, computer.IpAddress.Trim(), StringComparison.OrdinalIgnoreCase);

            if (!sameIpAlreadyFailed)
            {
                string prefix = string.IsNullOrWhiteSpace(computer.HostName)
                    ? $"Подключение по IP ({computer.IpAddress}) (TeamViewer)..."
                    : $"Имя {computer.HostName} не отвечает, пробую по IP ({computer.IpAddress})...";
                statusProgress?.Report(prefix);

                if (await CheckTcpPortAsync(computer.IpAddress.Trim(), TeamViewerPort, ProbeTimeoutMs, cancellationToken))
                {
                    if (await TryLaunchTeamViewerAndWaitAsync(tvPath, computer.IpAddress.Trim(), password, waitTimeout, cancellationToken))
                    {
                        return new ConnectionLaunchResult(
                            true,
                            $"TeamViewer запущен для {computer.HostName} по IP ({computer.IpAddress}).");
                    }
                }
            }
        }

        // 3. Попытка по TeamViewer ID (только если разрешено в настройках)
        string tvId = new string(computer.TeamViewerId.Where(char.IsDigit).ToArray());
        if (settings.AllowTeamViewerIdConnection && !string.IsNullOrWhiteSpace(tvId))
        {
            statusProgress?.Report($"Локальный адрес не отвечает, пробую по TeamViewer ID ({computer.TeamViewerId})...");

            if (await TryLaunchTeamViewerAndWaitAsync(tvPath, tvId, password, waitTimeout, cancellationToken))
            {
                return new ConnectionLaunchResult(
                    true,
                    $"TeamViewer запущен для {computer.HostName} по TeamViewer ID ({computer.TeamViewerId}).");
            }
        }

        // 4. Автоматический откат на TightVNC
        if (shouldFallbackToVnc)
        {
            statusProgress?.Report("Переключение на TightVNC...");
            return await LaunchTightVncWithPriorityAsync(
                computer,
                settings,
                viewOnly: false,
                statusProgress,
                cancellationToken);
        }

        string idHint = settings.AllowTeamViewerIdConnection
            ? "и TeamViewer ID "
            : "(подключение по TeamViewer ID отключено в настройках)";
        return new ConnectionLaunchResult(
            false,
            $"Не удалось подключиться по TeamViewer к {computer.HostName} по имени/IP {idHint}.".Trim());
    }

    private async Task<ConnectionLaunchResult> LaunchTightVncWithPriorityAsync(
        ComputerItem computer,
        AppSettings settings,
        bool viewOnly,
        IProgress<string>? statusProgress,
        CancellationToken cancellationToken)
    {
        string vncPath = settings.VncViewerPath;
        if (string.IsNullOrWhiteSpace(vncPath) || !File.Exists(vncPath))
        {
            return new ConnectionLaunchResult(
                false,
                $"VNC-клиент не найден ({vncPath}). Укажите путь к tvnviewer.exe в настройках.");
        }

        string encryptedPwd = !string.IsNullOrWhiteSpace(computer.EncryptedVncPassword)
            ? computer.EncryptedVncPassword
            : settings.DefaultVncPasswordEncrypted;
        string password = _cryptoService.Decrypt(encryptedPwd);

        string? selectedTarget = null;
        string? resolvedHostnameIp = null;

        // 1. Сначала по Hostname
        if (!string.IsNullOrWhiteSpace(computer.HostName))
        {
            statusProgress?.Report($"Подключение TightVNC к {computer.HostName} по имени...");
            resolvedHostnameIp = await TryResolveHostAddressAsync(computer.HostName, ProbeTimeoutMs, cancellationToken);
            if (!string.IsNullOrWhiteSpace(resolvedHostnameIp) &&
                await CheckTcpPortAsync(resolvedHostnameIp, VncPort, ProbeTimeoutMs, cancellationToken))
            {
                selectedTarget = computer.HostName.Trim();
            }
        }

        // 2. При ошибке — по IpAddress
        if (selectedTarget is null && !string.IsNullOrWhiteSpace(computer.IpAddress))
        {
            string ip = computer.IpAddress.Trim();
            bool sameIpAlreadyFailed = string.Equals(resolvedHostnameIp, ip, StringComparison.OrdinalIgnoreCase);

            statusProgress?.Report($"Имя {computer.HostName} не отвечает для TightVNC, пробую по IP ({ip})...");
            if (!sameIpAlreadyFailed &&
                await CheckTcpPortAsync(ip, VncPort, ProbeTimeoutMs, cancellationToken))
            {
                selectedTarget = ip;
            }
        }

        if (selectedTarget is null)
        {
            return new ConnectionLaunchResult(
                false,
                $"TightVNC (порт {VncPort}) недоступен для {computer.HostName} ни по имени, ни по IP.");
        }

        await ConnectVncAsync(vncPath, selectedTarget, password, viewOnly, cancellationToken);

        string modeLabel = viewOnly ? "TightVNC (Только просмотр)" : "TightVNC";
        return new ConnectionLaunchResult(
            true,
            $"Запущен {modeLabel} для {computer.HostName} ({selectedTarget}).");
    }

    private static async Task ConnectVncAsync(
        string vncPath,
        string targetHost,
        string password,
        bool viewOnly,
        CancellationToken cancellationToken)
    {
        // Security rule: never pass VNC passwords via CLI arguments; write a temporary .vnc options file
        // and delete it after launch.
        string tempFilePath = Path.Combine(
            Path.GetTempPath(),
            $"rat_{Guid.NewGuid():N}.vnc");

        var lines = new List<string>
        {
            "[connection]",
            $"host={targetHost}",
            $"port={VncPort}"
        };

        if (!string.IsNullOrEmpty(password))
        {
            lines.Add($"password={EncryptVncPassword(password)}");
        }

        lines.Add("[options]");
        lines.Add("scale=auto");
        lines.Add($"viewonly={(viewOnly ? 1 : 0)}");

        string content = string.Join("\r\n", lines) + "\r\n";
        await File.WriteAllTextAsync(tempFilePath, content, new UTF8Encoding(false), cancellationToken);

        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = vncPath,
                UseShellExecute = false
            };
            startInfo.ArgumentList.Add($"-optionsfile={tempFilePath}");

            using Process? process = Process.Start(startInfo);
        }
        catch
        {
            TryDeleteFile(tempFilePath);
            throw;
        }

        _ = DeleteTempFileAfterDelayAsync(tempFilePath);
    }

    private static string EncryptVncPassword(string password)
    {
        // Pre-bit-reversed fixed VNC DES key.
        byte[] keyBytes = [0xE8, 0x4A, 0xD6, 0x60, 0xC4, 0x72, 0x1A, 0xE0];

        byte[] plainBytes = new byte[8];
        byte[] passwordBytes = Encoding.ASCII.GetBytes(password);
        Array.Copy(passwordBytes, plainBytes, Math.Min(passwordBytes.Length, 8));

        using DES des = DES.Create();
        des.Mode = CipherMode.ECB;
        des.Padding = PaddingMode.None;
        des.Key = keyBytes;
        des.IV = new byte[8];

        using ICryptoTransform encryptor = des.CreateEncryptor();
        byte[] encryptedBytes = encryptor.TransformFinalBlock(plainBytes, 0, plainBytes.Length);
        return Convert.ToHexString(encryptedBytes).ToLowerInvariant();
    }

    private static ConnectionLaunchResult LaunchRdp(ComputerItem computer, IProgress<string>? statusProgress)
    {
        string targetHost = !string.IsNullOrWhiteSpace(computer.HostName)
            ? computer.HostName
            : computer.IpAddress;

        if (string.IsNullOrWhiteSpace(targetHost))
        {
            return new ConnectionLaunchResult(false, "Не указан адрес хоста для RDP.");
        }

        statusProgress?.Report($"Подключение по RDP к {targetHost}...");
        var startInfo = new ProcessStartInfo
        {
            FileName = "mstsc.exe",
            UseShellExecute = true
        };
        startInfo.ArgumentList.Add($"/v:{targetHost}");
        Process.Start(startInfo);

        return new ConnectionLaunchResult(true, $"Запущен RDP к {targetHost}.");
    }

    private static ConnectionLaunchResult LaunchAdminShare(ComputerItem computer, IProgress<string>? statusProgress)
    {
        string uncHost = !string.IsNullOrWhiteSpace(computer.HostName)
            ? computer.HostName
            : computer.IpAddress;

        if (string.IsNullOrWhiteSpace(uncHost))
        {
            return new ConnectionLaunchResult(false, "Не указано имя ПК для открытия шары.");
        }

        string sharePath = $@"\\{uncHost}\c$";
        statusProgress?.Report($"Открытие шары {sharePath}...");
        Process.Start(new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = sharePath,
            UseShellExecute = true
        });

        return new ConnectionLaunchResult(true, $"Открыта административная шара {sharePath}.");
    }

    private static async Task<ConnectionLaunchResult> SendWakeOnLanAsync(
        ComputerItem computer,
        IProgress<string>? statusProgress,
        CancellationToken cancellationToken)
    {
        if (!TryParseMacAddress(computer.MacAddress, out byte[] macBytes))
        {
            return new ConnectionLaunchResult(
                false,
                $"Некорректный MAC-адрес для {computer.HostName}: '{computer.MacAddress}'.");
        }

        statusProgress?.Report($"Отправка Wake-on-LAN на {computer.HostName} ({computer.MacAddress})...");

        byte[] packet = new byte[6 + (16 * 6)];
        Array.Fill(packet, (byte)0xFF, 0, 6);
        for (int i = 0; i < 16; i++)
        {
            Buffer.BlockCopy(macBytes, 0, packet, 6 + (i * 6), 6);
        }

        using var udp = new UdpClient { EnableBroadcast = true };
        await udp.SendAsync(packet, packet.Length, new IPEndPoint(IPAddress.Broadcast, 9));
        cancellationToken.ThrowIfCancellationRequested();

        return new ConnectionLaunchResult(
            true,
            $"Wake-on-LAN пакет отправлен на {computer.HostName} ({computer.MacAddress}).");
    }

    private static async Task<bool> TryLaunchTeamViewerAndWaitAsync(
        string tvPath,
        string target,
        string password,
        TimeSpan waitTimeout,
        CancellationToken cancellationToken)
    {
        HashSet<nint> existingWindows = GetVisibleTeamViewerWindowHandles();

        var startInfo = new ProcessStartInfo
        {
            FileName = tvPath,
            UseShellExecute = false
        };
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add(target);
        if (!string.IsNullOrEmpty(password))
        {
            startInfo.ArgumentList.Add("--Password");
            startInfo.ArgumentList.Add(password);
        }

        using Process? process = Process.Start(startInfo);
        if (process is null)
        {
            return false;
        }

        var stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < waitTimeout)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (HasNewTeamViewerSessionWindow(existingWindows))
            {
                return true;
            }

            if (process.HasExited && process.ExitCode != 0)
            {
                return false;
            }

            await Task.Delay(250, cancellationToken);
        }

        return HasNewTeamViewerSessionWindow(existingWindows);
    }

    private static async Task<string?> TryResolveHostAddressAsync(
        string hostName,
        int timeoutMs,
        CancellationToken cancellationToken)
    {
        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeoutMs);

            IPAddress[] addresses = await Dns.GetHostAddressesAsync(hostName.Trim(), timeoutCts.Token);
            IPAddress? preferred = addresses.FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork)
                ?? addresses.FirstOrDefault();
            return preferred?.ToString();
        }
        catch
        {
            return null;
        }
    }

    private static async Task<bool> CheckTcpPortAsync(
        string hostOrIp,
        int port,
        int timeoutMs,
        CancellationToken cancellationToken)
    {
        try
        {
            using var client = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeoutMs);
            await client.ConnectAsync(hostOrIp, port, timeoutCts.Token);
            return client.Connected;
        }
        catch
        {
            return false;
        }
    }

    private static HashSet<nint> GetVisibleTeamViewerWindowHandles()
    {
        HashSet<int> tvProcessIds = GetTeamViewerProcessIds();
        var handles = new HashSet<nint>();
        if (tvProcessIds.Count == 0)
        {
            return handles;
        }

        NativeMethods.EnumWindows((hwnd, lParam) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd))
            {
                return true;
            }

            _ = NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (tvProcessIds.Contains((int)pid))
            {
                handles.Add(hwnd);
            }

            return true;
        }, nint.Zero);

        return handles;
    }

    private static bool HasNewTeamViewerSessionWindow(HashSet<nint> baselineHandles)
    {
        HashSet<int> tvProcessIds = GetTeamViewerProcessIds();
        if (tvProcessIds.Count == 0)
        {
            return false;
        }

        bool found = false;
        NativeMethods.EnumWindows((hwnd, lParam) =>
        {
            if (baselineHandles.Contains(hwnd) || !NativeMethods.IsWindowVisible(hwnd))
            {
                return true;
            }

            _ = NativeMethods.GetWindowThreadProcessId(hwnd, out uint pid);
            if (!tvProcessIds.Contains((int)pid))
            {
                return true;
            }

            string title = GetWindowTitle(hwnd);
            if (string.IsNullOrWhiteSpace(title) ||
                string.Equals(title, "TeamViewer", StringComparison.OrdinalIgnoreCase) ||
                title.Contains("Error", StringComparison.OrdinalIgnoreCase) ||
                title.Contains("Ошибка", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            found = true;
            return false;
        }, nint.Zero);

        return found;
    }

    private static HashSet<int> GetTeamViewerProcessIds()
    {
        var ids = new HashSet<int>();
        foreach (Process proc in Process.GetProcesses())
        {
            try
            {
                if (proc.ProcessName.StartsWith("TeamViewer", StringComparison.OrdinalIgnoreCase))
                {
                    ids.Add(proc.Id);
                }
            }
            catch
            {
                // Ignore inaccessible processes.
            }
            finally
            {
                proc.Dispose();
            }
        }
        return ids;
    }

    private static string GetWindowTitle(nint hwnd)
    {
        int length = NativeMethods.GetWindowTextLength(hwnd);
        if (length <= 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder(length + 1);
        _ = NativeMethods.GetWindowText(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    private static bool TryParseMacAddress(string? mac, out byte[] bytes)
    {
        bytes = Array.Empty<byte>();
        if (string.IsNullOrWhiteSpace(mac))
        {
            return false;
        }

        string hex = new string(mac.Where(Uri.IsHexDigit).ToArray());
        if (hex.Length != 12)
        {
            return false;
        }

        bytes = new byte[6];
        for (int i = 0; i < 6; i++)
        {
            if (!byte.TryParse(hex.AsSpan(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out bytes[i]))
            {
                return false;
            }
        }

        return true;
    }

    private static async Task DeleteTempFileAfterDelayAsync(string path)
    {
        await Task.Delay(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        TryDeleteFile(path);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore cleanup failure for transient temp file.
        }
    }

    private static class NativeMethods
    {
        internal delegate bool EnumWindowsProc(nint hwnd, nint lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, nint lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static extern bool IsWindowVisible(nint hwnd);

        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int GetWindowTextLength(nint hwnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        internal static extern int GetWindowText(nint hwnd, StringBuilder lpString, int nMaxCount);
    }
}
