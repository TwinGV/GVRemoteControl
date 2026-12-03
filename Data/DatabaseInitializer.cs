using System.IO;
using Microsoft.Data.Sqlite;
using GVRemoteControl.Services;

namespace GVRemoteControl.Data;

/// <summary>
/// Creates the local SQLite database schema and seeds initial sample data on first launch.
/// </summary>
public sealed class DatabaseInitializer
{
    private readonly DpapiCryptoService _cryptoService;

    public string DatabasePath { get; private set; }
    public string ConnectionString { get; private set; }
    public bool IsNetworkDatabase { get; private set; }
    public bool UsedFallbackToLocal { get; private set; }
    public string? FallbackWarningMessage { get; private set; }

    public DatabaseInitializer(
        DpapiCryptoService cryptoService,
        LocalConfigService? localConfigService = null,
        string? customDatabasePath = null)
    {
        _cryptoService = cryptoService;

        string defaultDbPath = LocalConfigService.GetDefaultDatabasePath();
        string? requestedPath = !string.IsNullOrWhiteSpace(customDatabasePath)
            ? customDatabasePath
            : localConfigService?.Current.CustomDatabasePath;

        if (!string.IsNullOrWhiteSpace(requestedPath))
        {
            if (TryPrepareDatabasePath(requestedPath, out string preparedPath, out string? errorMessage))
            {
                DatabasePath = preparedPath;
            }
            else
            {
                DatabasePath = defaultDbPath;
                UsedFallbackToLocal = true;
                FallbackWarningMessage =
                    $"Не удалось открыть путь к БД «{requestedPath.Trim()}» ({errorMessage}). Выполнен откат на локальную БД.";
                EnsureLocalDirectory(defaultDbPath);
            }
        }
        else
        {
            DatabasePath = defaultDbPath;
            EnsureLocalDirectory(defaultDbPath);
        }

        IsNetworkDatabase = IsNetworkPath(DatabasePath);

        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            DefaultTimeout = IsNetworkDatabase ? 10 : 5
        }.ToString();
    }

    public static bool IsNetworkPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string trimmed = path.Trim();
        if (trimmed.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return true;
        }

        try
        {
            string? root = Path.GetPathRoot(trimmed);
            if (string.IsNullOrWhiteSpace(root))
            {
                return false;
            }

            if (root.StartsWith(@"\\", StringComparison.Ordinal))
            {
                return true;
            }

            return new DriveInfo(root).DriveType == DriveType.Network;
        }
        catch
        {
            return false;
        }
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        SqliteConnection? connection = null;
        try
        {
            connection = new SqliteConnection(ConnectionString);
            await connection.OpenAsync(cancellationToken);

            await ApplyConnectionPragmasAsync(connection, IsNetworkDatabase, setJournalMode: true, cancellationToken);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            if (connection is not null)
            {
                await connection.DisposeAsync();
                connection = null;
            }

            string defaultDbPath = LocalConfigService.GetDefaultDatabasePath();
            if (string.Equals(DatabasePath, defaultDbPath, StringComparison.OrdinalIgnoreCase))
            {
                throw;
            }

            FallbackWarningMessage =
                $"Не удалось подключиться к БД «{DatabasePath}» ({ex.Message}). Выполнен откат на локальную БД.";
            UsedFallbackToLocal = true;
            DatabasePath = defaultDbPath;
            IsNetworkDatabase = IsNetworkPath(defaultDbPath);
            EnsureLocalDirectory(defaultDbPath);
            ConnectionString = new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                ForeignKeys = true,
                DefaultTimeout = IsNetworkDatabase ? 10 : 5
            }.ToString();

            connection = new SqliteConnection(ConnectionString);
            await connection.OpenAsync(cancellationToken);
            await ApplyConnectionPragmasAsync(connection, IsNetworkDatabase, setJournalMode: true, cancellationToken);
        }

        await using (connection)
        {
            const string createSchemaSql = """
            CREATE TABLE IF NOT EXISTS Computers (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                HostName TEXT NOT NULL UNIQUE,
                IpAddress TEXT NOT NULL DEFAULT '',
                MacAddress TEXT NOT NULL DEFAULT '',
                Department TEXT NOT NULL DEFAULT '',
                OuPath TEXT NOT NULL DEFAULT '',
                IsOnline INTEGER NOT NULL DEFAULT 0,
                LastSeenUtc TEXT NULL,
                IsFavorite INTEGER NOT NULL DEFAULT 0,
                CurrentUserLogin TEXT NOT NULL DEFAULT '',
                CurrentUserFullName TEXT NOT NULL DEFAULT '',
                PinnedUserLogin TEXT NULL,
                PinnedUserFullName TEXT NULL,
                IsUserPinned INTEGER NOT NULL DEFAULT 0,
                UserSessionStatus TEXT NOT NULL DEFAULT 'Offline',
                IsAdUserLockedOut INTEGER NOT NULL DEFAULT 0,
                TeamViewerId TEXT NOT NULL DEFAULT '',
                TeamViewerPortOpen INTEGER NOT NULL DEFAULT 0,
                VncPortOpen INTEGER NOT NULL DEFAULT 0,
                RdpPortOpen INTEGER NOT NULL DEFAULT 0,
                EncryptedTvPassword TEXT NOT NULL DEFAULT '',
                EncryptedVncPassword TEXT NOT NULL DEFAULT '',
                Note TEXT NOT NULL DEFAULT '',
                PreferredMethod TEXT NOT NULL DEFAULT 'Default',
                CreatedAtUtc TEXT NOT NULL,
                UpdatedAtUtc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS AdUsers (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                SamAccountName TEXT NOT NULL UNIQUE,
                DisplayName TEXT NOT NULL DEFAULT '',
                Department TEXT NOT NULL DEFAULT '',
                Company TEXT NOT NULL DEFAULT '',
                Title TEXT NOT NULL DEFAULT '',
                Email TEXT NOT NULL DEFAULT '',
                TelephoneNumber TEXT NOT NULL DEFAULT '',
                OrganizationalUnit TEXT NOT NULL DEFAULT '',
                IsEnabled INTEGER NOT NULL DEFAULT 1,
                IsLockedOut INTEGER NOT NULL DEFAULT 0,
                IsPasswordExpired INTEGER NOT NULL DEFAULT 0,
                LastLogonComputer TEXT NOT NULL DEFAULT '',
                SyncedAtUtc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS ScanAndConnectHistory (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                ComputerId INTEGER NULL,
                HostName TEXT NOT NULL DEFAULT '',
                IpAddress TEXT NOT NULL DEFAULT '',
                ActionType TEXT NOT NULL,
                Method TEXT NOT NULL DEFAULT '',
                UserLogin TEXT NOT NULL DEFAULT '',
                Success INTEGER NOT NULL DEFAULT 1,
                Details TEXT NOT NULL DEFAULT '',
                CreatedAtUtc TEXT NOT NULL,
                FOREIGN KEY (ComputerId) REFERENCES Computers(Id) ON DELETE SET NULL
            );

            CREATE TABLE IF NOT EXISTS AppSettings (
                Id INTEGER PRIMARY KEY CHECK (Id = 1),
                Theme TEXT NOT NULL DEFAULT 'Dark',
                DefaultTvPasswordEncrypted TEXT NOT NULL DEFAULT '',
                DefaultVncPasswordEncrypted TEXT NOT NULL DEFAULT '',
                VncViewerPath TEXT NOT NULL DEFAULT '',
                TeamViewerPath TEXT NOT NULL DEFAULT '',
                SubnetCidr TEXT NOT NULL DEFAULT '192.168.10.0/24',
                AdDomain TEXT NOT NULL DEFAULT '',
                AdSearchBaseDn TEXT NOT NULL DEFAULT '',
                PingTimeoutMs INTEGER NOT NULL DEFAULT 400,
                PortCheckTimeoutMs INTEGER NOT NULL DEFAULT 350,
                ScanConcurrencyLimit INTEGER NOT NULL DEFAULT 32,
                AutoScanIntervalSeconds INTEGER NOT NULL DEFAULT 300,
                DefaultConnectMethod TEXT NOT NULL DEFAULT 'VNC',
                AllowTeamViewerIdConnection INTEGER NOT NULL DEFAULT 0,
                EnableTvToVncFallback INTEGER NOT NULL DEFAULT 1,
                TeamViewerWaitSeconds INTEGER NOT NULL DEFAULT 10,
                MinimizeToTrayOnClose INTEGER NOT NULL DEFAULT 1,
                UpdatedAtUtc TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_Computers_HostName ON Computers(HostName);
            CREATE INDEX IF NOT EXISTS IX_Computers_Department ON Computers(Department);
            CREATE INDEX IF NOT EXISTS IX_AdUsers_SamAccountName ON AdUsers(SamAccountName);
            CREATE INDEX IF NOT EXISTS IX_History_CreatedAtUtc ON ScanAndConnectHistory(CreatedAtUtc DESC);
            """;

        await ExecuteNonQueryAsync(connection, createSchemaSql, cancellationToken);
        await EnsureMissingColumnsAsync(connection, cancellationToken);
        await EnsureDefaultSettingsAsync(connection, cancellationToken);
        await SeedInitialDataIfEmptyAsync(connection, cancellationToken);
        }
    }

    public async Task CheckpointAsync(CancellationToken cancellationToken = default)
    {
        if (IsNetworkDatabase || !File.Exists(DatabasePath))
        {
            return;
        }

        try
        {
            await using var connection = new SqliteConnection(ConnectionString);
            await connection.OpenAsync(cancellationToken);
            await ExecuteNonQueryAsync(connection, "PRAGMA wal_checkpoint(TRUNCATE);", cancellationToken);
        }
        catch
        {
            // Ignore checkpoint errors before copy.
        }
    }

    internal static async Task ApplyConnectionPragmasAsync(
        SqliteConnection connection,
        bool isNetworkDatabase,
        bool setJournalMode,
        CancellationToken cancellationToken)
    {
        if (isNetworkDatabase)
        {
            if (setJournalMode)
            {
                await ExecuteNonQueryAsync(connection, "PRAGMA journal_mode = DELETE;", cancellationToken);
            }
            await ExecuteNonQueryAsync(connection, "PRAGMA synchronous = NORMAL;", cancellationToken);
            await ExecuteNonQueryAsync(connection, "PRAGMA busy_timeout = 10000;", cancellationToken);
        }
        else
        {
            if (setJournalMode)
            {
                await ExecuteNonQueryAsync(connection, "PRAGMA journal_mode = WAL;", cancellationToken);
            }
            await ExecuteNonQueryAsync(connection, "PRAGMA busy_timeout = 5000;", cancellationToken);
        }

        await ExecuteNonQueryAsync(connection, "PRAGMA foreign_keys = ON;", cancellationToken);
    }

    private static async Task EnsureMissingColumnsAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        await EnsureColumnAsync(connection, "Computers", "IsUserPinned",
            "ALTER TABLE Computers ADD COLUMN IsUserPinned INTEGER NOT NULL DEFAULT 0;",
            async () => await ExecuteNonQueryAsync(
                connection,
                "UPDATE Computers SET IsUserPinned = 1 WHERE PinnedUserLogin IS NOT NULL AND TRIM(PinnedUserLogin) <> '';",
                cancellationToken),
            cancellationToken);

        await EnsureColumnAsync(connection, "AdUsers", "TelephoneNumber",
            "ALTER TABLE AdUsers ADD COLUMN TelephoneNumber TEXT NOT NULL DEFAULT '';",
            null,
            cancellationToken);
        await EnsureColumnAsync(connection, "AdUsers", "Company",
            "ALTER TABLE AdUsers ADD COLUMN Company TEXT NOT NULL DEFAULT '';",
            null,
            cancellationToken);
        await EnsureColumnAsync(connection, "AdUsers", "IsPasswordExpired",
            "ALTER TABLE AdUsers ADD COLUMN IsPasswordExpired INTEGER NOT NULL DEFAULT 0;",
            null,
            cancellationToken);

        await EnsureColumnAsync(connection, "ScanAndConnectHistory", "UserLogin",
            "ALTER TABLE ScanAndConnectHistory ADD COLUMN UserLogin TEXT NOT NULL DEFAULT '';",
            null,
            cancellationToken);

        await EnsureColumnAsync(connection, "AppSettings", "AllowTeamViewerIdConnection",
            "ALTER TABLE AppSettings ADD COLUMN AllowTeamViewerIdConnection INTEGER NOT NULL DEFAULT 0;",
            null,
            cancellationToken);
        await EnsureColumnAsync(connection, "AppSettings", "EnableTvToVncFallback",
            "ALTER TABLE AppSettings ADD COLUMN EnableTvToVncFallback INTEGER NOT NULL DEFAULT 1;",
            null,
            cancellationToken);
        await EnsureColumnAsync(connection, "AppSettings", "TeamViewerWaitSeconds",
            "ALTER TABLE AppSettings ADD COLUMN TeamViewerWaitSeconds INTEGER NOT NULL DEFAULT 10;",
            null,
            cancellationToken);
        await EnsureColumnAsync(connection, "AppSettings", "MinimizeToTrayOnClose",
            "ALTER TABLE AppSettings ADD COLUMN MinimizeToTrayOnClose INTEGER NOT NULL DEFAULT 1;",
            null,
            cancellationToken);
        await EnsureColumnAsync(connection, "AppSettings", "ScanConcurrencyLimit",
            "ALTER TABLE AppSettings ADD COLUMN ScanConcurrencyLimit INTEGER NOT NULL DEFAULT 32;",
            null,
            cancellationToken);
        await EnsureColumnAsync(connection, "AppSettings", "AutoScanIntervalSeconds",
            "ALTER TABLE AppSettings ADD COLUMN AutoScanIntervalSeconds INTEGER NOT NULL DEFAULT 300;",
            null,
            cancellationToken);
    }

    private static async Task EnsureColumnAsync(
        SqliteConnection connection,
        string tableName,
        string columnName,
        string alterSql,
        Func<Task>? postAddAction,
        CancellationToken cancellationToken)
    {
        var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var pragmaCmd = connection.CreateCommand())
        {
            pragmaCmd.CommandText = $"PRAGMA table_info({tableName});";
            await using var reader = await pragmaCmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                existingColumns.Add(reader.GetString(1));
            }
        }

        if (!existingColumns.Contains(columnName))
        {
            await ExecuteNonQueryAsync(connection, alterSql, cancellationToken);
            if (postAddAction is not null)
            {
                await postAddAction();
            }
        }
    }

    private static async Task EnsureDefaultSettingsAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        const string sql = """
            INSERT OR IGNORE INTO AppSettings (
                Id, Theme, DefaultTvPasswordEncrypted, DefaultVncPasswordEncrypted,
                VncViewerPath, TeamViewerPath, SubnetCidr, AdDomain, AdSearchBaseDn,
                PingTimeoutMs, PortCheckTimeoutMs, ScanConcurrencyLimit, AutoScanIntervalSeconds,
                DefaultConnectMethod, AllowTeamViewerIdConnection, EnableTvToVncFallback, TeamViewerWaitSeconds, MinimizeToTrayOnClose, UpdatedAtUtc
            ) VALUES (
                1, @Theme, '', '',
                @VncViewerPath, @TeamViewerPath, @SubnetCidr, @AdDomain, @AdSearchBaseDn,
                400, 350, 32, 300,
                'VNC', 0, 1, 10, 1, @UpdatedAtUtc
            );
            """;

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@Theme", "Dark");
        cmd.Parameters.AddWithValue("@VncViewerPath", @"C:\Program Files\TightVNC\tvnviewer.exe");
        cmd.Parameters.AddWithValue("@TeamViewerPath", @"C:\Program Files\TeamViewer\TeamViewer.exe");
        cmd.Parameters.AddWithValue("@SubnetCidr", "192.168.10.0/24");
        cmd.Parameters.AddWithValue("@AdDomain", string.Empty);
        cmd.Parameters.AddWithValue("@AdSearchBaseDn", string.Empty);
        cmd.Parameters.AddWithValue("@UpdatedAtUtc", DateTime.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task SeedInitialDataIfEmptyAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        long computerCount = await ExecuteScalarCountAsync(connection, "SELECT COUNT(*) FROM Computers;", cancellationToken);
        long userCount = await ExecuteScalarCountAsync(connection, "SELECT COUNT(*) FROM AdUsers;", cancellationToken);

        if (computerCount > 0 || userCount > 0)
        {
            return;
        }

        string now = DateTime.UtcNow.ToString("O");
        string recentSeen = DateTime.UtcNow.AddMinutes(-2).ToString("O");
        string offlineSeen = DateTime.UtcNow.AddHours(-18).ToString("O");

        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            var seedUsers = new[]
            {
                ("e.smirnova", "Смирнова Елена Сергеевна", "Бухгалтерия", "Главный бухгалтер", "e.smirnova@corp.local", "OU=Бухгалтерия,OU=Users,DC=corp,DC=local", 1, 0, "WS-FIN-01"),
                ("a.petrov", "Петров Алексей Дмитриевич", "ИТ-отдел", "Старший системный администратор", "a.petrov@corp.local", "OU=ИТ-отдел,OU=Users,DC=corp,DC=local", 1, 0, "WS-DEV-14"),
                ("m.kuznetsova", "Кузнецова Мария Игоревна", "Отдел продаж", "Менеджер по работе с клиентами", "m.kuznetsova@corp.local", "OU=Отдел продаж,OU=Users,DC=corp,DC=local", 1, 1, "WS-SALES-07"),
                ("o.volkova", "Волкова Ольга Викторовна", "Отдел кадров", "HR-специалист", "o.volkova@corp.local", "OU=Отдел кадров,OU=Users,DC=corp,DC=local", 1, 0, "NB-HR-03"),
                ("d.morozov", "Морозов Дмитрий Николаевич", "Склад и логистика", "Старший кладовщик", "d.morozov@corp.local", "OU=Склад,OU=Users,DC=corp,DC=local", 1, 0, "WS-WARE-02")
            };

            const string insertUserSql = """
                INSERT INTO AdUsers (
                    SamAccountName, DisplayName, Department, Title, Email,
                    OrganizationalUnit, IsEnabled, IsLockedOut, LastLogonComputer, SyncedAtUtc
                ) VALUES (
                    @SamAccountName, @DisplayName, @Department, @Title, @Email,
                    @OrganizationalUnit, @IsEnabled, @IsLockedOut, @LastLogonComputer, @SyncedAtUtc
                );
                """;

            foreach (var u in seedUsers)
            {
                await using var userCmd = connection.CreateCommand();
                userCmd.Transaction = transaction;
                userCmd.CommandText = insertUserSql;
                userCmd.Parameters.AddWithValue("@SamAccountName", u.Item1);
                userCmd.Parameters.AddWithValue("@DisplayName", u.Item2);
                userCmd.Parameters.AddWithValue("@Department", u.Item3);
                userCmd.Parameters.AddWithValue("@Title", u.Item4);
                userCmd.Parameters.AddWithValue("@Email", u.Item5);
                userCmd.Parameters.AddWithValue("@OrganizationalUnit", u.Item6);
                userCmd.Parameters.AddWithValue("@IsEnabled", u.Item7);
                userCmd.Parameters.AddWithValue("@IsLockedOut", u.Item8);
                userCmd.Parameters.AddWithValue("@LastLogonComputer", u.Item9);
                userCmd.Parameters.AddWithValue("@SyncedAtUtc", now);
                await userCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            string sampleEncryptedVnc = _cryptoService.Encrypt("DemoVnc!2026");

            var seedComputers = new[]
            {
                new
                {
                    HostName = "WS-FIN-01",
                    Ip = "192.168.10.15",
                    Mac = "00:1A:2B:3C:4D:15",
                    Dept = "Бухгалтерия",
                    Ou = "OU=Бухгалтерия,OU=Workstations,DC=corp,DC=local",
                    Online = 1,
                    LastSeen = recentSeen,
                    Fav = 1,
                    Login = "e.smirnova",
                    FullName = "Смирнова Елена Сергеевна",
                    PinnedLogin = (string?)"e.smirnova",
                    PinnedName = (string?)"Смирнова Елена Сергеевна",
                    Session = "Active",
                    LockedOut = 0,
                    TvId = "1 245 890 312",
                    TvOpen = 1,
                    VncOpen = 1,
                    RdpOpen = 1,
                    TvPwd = "",
                    VncPwd = sampleEncryptedVnc,
                    Note = "Главный бухгалтер, 1С:Предприятие и банк-клиент",
                    Method = "Default"
                },
                new
                {
                    HostName = "WS-DEV-14",
                    Ip = "192.168.10.42",
                    Mac = "00:1A:2B:3C:4D:42",
                    Dept = "ИТ-отдел",
                    Ou = "OU=ИТ-отдел,OU=Workstations,DC=corp,DC=local",
                    Online = 1,
                    LastSeen = recentSeen,
                    Fav = 1,
                    Login = "a.petrov",
                    FullName = "Петров Алексей Дмитриевич",
                    PinnedLogin = (string?)null,
                    PinnedName = (string?)null,
                    Session = "Active",
                    LockedOut = 0,
                    TvId = "982 441 705",
                    TvOpen = 0,
                    VncOpen = 1,
                    RdpOpen = 1,
                    TvPwd = "",
                    VncPwd = "",
                    Note = "Рабочая станция ИТ, два монитора, локальные ВМ",
                    Method = "Default"
                },
                new
                {
                    HostName = "WS-SALES-07",
                    Ip = "192.168.10.77",
                    Mac = "00:1A:2B:3C:4D:77",
                    Dept = "Отдел продаж",
                    Ou = "OU=Отдел продаж,OU=Workstations,DC=corp,DC=local",
                    Online = 1,
                    LastSeen = recentSeen,
                    Fav = 0,
                    Login = "m.kuznetsova",
                    FullName = "Кузнецова Мария Игоревна",
                    PinnedLogin = (string?)null,
                    PinnedName = (string?)null,
                    Session = "Locked",
                    LockedOut = 1,
                    TvId = "547 109 884",
                    TvOpen = 1,
                    VncOpen = 1,
                    RdpOpen = 0,
                    TvPwd = "",
                    VncPwd = "",
                    Note = "Часто блокируется учётная запись AD после смены пароля",
                    Method = "Default"
                },
                new
                {
                    HostName = "NB-HR-03",
                    Ip = "192.168.10.103",
                    Mac = "D4:3D:7E:91:22:03",
                    Dept = "Отдел кадров",
                    Ou = "OU=Отдел кадров,OU=Laptops,DC=corp,DC=local",
                    Online = 1,
                    LastSeen = recentSeen,
                    Fav = 0,
                    Login = "o.volkova",
                    FullName = "Волкова Ольга Викторовна",
                    PinnedLogin = (string?)"o.volkova",
                    PinnedName = (string?)"Волкова Ольга Викторовна",
                    Session = "Disconnected",
                    LockedOut = 0,
                    TvId = "771 390 220",
                    TvOpen = 1,
                    VncOpen = 0,
                    RdpOpen = 0,
                    TvPwd = "",
                    VncPwd = "",
                    Note = "Ноутбук HR, подключается по Wi-Fi в переговорной",
                    Method = "Default"
                },
                new
                {
                    HostName = "WS-WARE-02",
                    Ip = "192.168.10.128",
                    Mac = "B8:27:EB:44:10:02",
                    Dept = "Склад и логистика",
                    Ou = "OU=Склад,OU=Workstations,DC=corp,DC=local",
                    Online = 0,
                    LastSeen = offlineSeen,
                    Fav = 0,
                    Login = "d.morozov",
                    FullName = "Морозов Дмитрий Николаевич",
                    PinnedLogin = (string?)null,
                    PinnedName = (string?)null,
                    Session = "Offline",
                    LockedOut = 0,
                    TvId = "319 664 510",
                    TvOpen = 0,
                    VncOpen = 0,
                    RdpOpen = 0,
                    TvPwd = "",
                    VncPwd = "",
                    Note = "Терминал отгрузки на складе №2, включается по Wake-on-LAN",
                    Method = "Default"
                }
            };

            const string insertComputerSql = """
                INSERT INTO Computers (
                    HostName, IpAddress, MacAddress, Department, OuPath,
                    IsOnline, LastSeenUtc, IsFavorite,
                    CurrentUserLogin, CurrentUserFullName, PinnedUserLogin, PinnedUserFullName, IsUserPinned,
                    UserSessionStatus, IsAdUserLockedOut, TeamViewerId,
                    TeamViewerPortOpen, VncPortOpen, RdpPortOpen,
                    EncryptedTvPassword, EncryptedVncPassword, Note, PreferredMethod,
                    CreatedAtUtc, UpdatedAtUtc
                ) VALUES (
                    @HostName, @IpAddress, @MacAddress, @Department, @OuPath,
                    @IsOnline, @LastSeenUtc, @IsFavorite,
                    @CurrentUserLogin, @CurrentUserFullName, @PinnedUserLogin, @PinnedUserFullName, @IsUserPinned,
                    @UserSessionStatus, @IsAdUserLockedOut, @TeamViewerId,
                    @TeamViewerPortOpen, @VncPortOpen, @RdpPortOpen,
                    @EncryptedTvPassword, @EncryptedVncPassword, @Note, @PreferredMethod,
                    @CreatedAtUtc, @UpdatedAtUtc
                );
                """;

            foreach (var c in seedComputers)
            {
                await using var compCmd = connection.CreateCommand();
                compCmd.Transaction = transaction;
                compCmd.CommandText = insertComputerSql;
                compCmd.Parameters.AddWithValue("@HostName", c.HostName);
                compCmd.Parameters.AddWithValue("@IpAddress", c.Ip);
                compCmd.Parameters.AddWithValue("@MacAddress", c.Mac);
                compCmd.Parameters.AddWithValue("@Department", c.Dept);
                compCmd.Parameters.AddWithValue("@OuPath", c.Ou);
                compCmd.Parameters.AddWithValue("@IsOnline", c.Online);
                compCmd.Parameters.AddWithValue("@LastSeenUtc", c.LastSeen);
                compCmd.Parameters.AddWithValue("@IsFavorite", c.Fav);
                compCmd.Parameters.AddWithValue("@CurrentUserLogin", c.Login);
                compCmd.Parameters.AddWithValue("@CurrentUserFullName", c.FullName);
                compCmd.Parameters.AddWithValue("@PinnedUserLogin", (object?)c.PinnedLogin ?? DBNull.Value);
                compCmd.Parameters.AddWithValue("@PinnedUserFullName", (object?)c.PinnedName ?? DBNull.Value);
                compCmd.Parameters.AddWithValue("@IsUserPinned", string.IsNullOrWhiteSpace(c.PinnedLogin) ? 0 : 1);
                compCmd.Parameters.AddWithValue("@UserSessionStatus", c.Session);
                compCmd.Parameters.AddWithValue("@IsAdUserLockedOut", c.LockedOut);
                compCmd.Parameters.AddWithValue("@TeamViewerId", c.TvId);
                compCmd.Parameters.AddWithValue("@TeamViewerPortOpen", c.TvOpen);
                compCmd.Parameters.AddWithValue("@VncPortOpen", c.VncOpen);
                compCmd.Parameters.AddWithValue("@RdpPortOpen", c.RdpOpen);
                compCmd.Parameters.AddWithValue("@EncryptedTvPassword", c.TvPwd);
                compCmd.Parameters.AddWithValue("@EncryptedVncPassword", c.VncPwd);
                compCmd.Parameters.AddWithValue("@Note", c.Note);
                compCmd.Parameters.AddWithValue("@PreferredMethod", c.Method);
                compCmd.Parameters.AddWithValue("@CreatedAtUtc", now);
                compCmd.Parameters.AddWithValue("@UpdatedAtUtc", now);
                await compCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private static bool TryPrepareDatabasePath(string rawPath, out string preparedPath, out string? errorMessage)
    {
        preparedPath = string.Empty;
        errorMessage = null;

        try
        {
            string trimmed = rawPath.Trim();
            string fullPath = Path.GetFullPath(trimmed);
            string? directory = Path.GetDirectoryName(fullPath);

            if (string.IsNullOrWhiteSpace(directory))
            {
                errorMessage = "не указана родительская папка";
                return false;
            }

            if (!Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            if (!Directory.Exists(directory))
            {
                errorMessage = "папка недоступна";
                return false;
            }

            preparedPath = fullPath;
            return true;
        }
        catch (Exception ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    private static void EnsureLocalDirectory(string filePath)
    {
        string? directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    private static async Task ExecuteNonQueryAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<long> ExecuteScalarCountAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        object? result = await cmd.ExecuteScalarAsync(cancellationToken);
        return result is null or DBNull ? 0 : Convert.ToInt64(result);
    }
}
