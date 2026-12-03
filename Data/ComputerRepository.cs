using System.Globalization;
using Microsoft.Data.Sqlite;
using GVRemoteControl.Helpers;
using GVRemoteControl.Models;
using GVRemoteControl.Services;

namespace GVRemoteControl.Data;

/// <summary>
/// Parameterized SQLite repository for Computers, AdUsers, ScanAndConnectHistory, and AppSettings.
/// </summary>
public sealed class ComputerRepository
{
    private static readonly string[] StarterDemoHosts =
    [
        "WS-DEV-14",
        "WS-FIN-01",
        "NB-HR-03",
        "WS-SALES-07",
        "WS-WARE-02"
    ];

    private readonly DatabaseInitializer _initializer;

    public ComputerRepository(DatabaseInitializer initializer)
    {
        _initializer = initializer;
    }

    private async Task<SqliteConnection> OpenConnectionAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_initializer.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await DatabaseInitializer.ApplyConnectionPragmasAsync(
            connection,
            _initializer.IsNetworkDatabase,
            setJournalMode: false,
            cancellationToken);
        return connection;
    }

    public async Task<List<ComputerItem>> GetAllComputersAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT Id, HostName, IpAddress, MacAddress, Department, OuPath,
                   IsOnline, LastSeenUtc, IsFavorite,
                   CurrentUserLogin, CurrentUserFullName, PinnedUserLogin, PinnedUserFullName, IsUserPinned,
                   UserSessionStatus, IsAdUserLockedOut, TeamViewerId,
                   TeamViewerPortOpen, VncPortOpen, RdpPortOpen,
                   EncryptedTvPassword, EncryptedVncPassword, Note, PreferredMethod,
                   CreatedAtUtc, UpdatedAtUtc
            FROM Computers
            ORDER BY IsFavorite DESC, IsOnline DESC, HostName ASC;
            """;

        var items = new List<ComputerItem>();
        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            items.Add(MapComputer(reader));
        }

        return items;
    }

    public async Task<ComputerItem?> GetComputerByIdAsync(long id, CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT Id, HostName, IpAddress, MacAddress, Department, OuPath,
                   IsOnline, LastSeenUtc, IsFavorite,
                   CurrentUserLogin, CurrentUserFullName, PinnedUserLogin, PinnedUserFullName, IsUserPinned,
                   UserSessionStatus, IsAdUserLockedOut, TeamViewerId,
                   TeamViewerPortOpen, VncPortOpen, RdpPortOpen,
                   EncryptedTvPassword, EncryptedVncPassword, Note, PreferredMethod,
                   CreatedAtUtc, UpdatedAtUtc
            FROM Computers
            WHERE Id = @Id;
            """;

        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@Id", id);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken) ? MapComputer(reader) : null;
    }

    public async Task<long> UpsertComputerAsync(ComputerItem item, CancellationToken cancellationToken = default)
    {
        const string sql = """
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
            )
            ON CONFLICT(HostName) DO UPDATE SET
                IpAddress = excluded.IpAddress,
                MacAddress = excluded.MacAddress,
                Department = excluded.Department,
                OuPath = excluded.OuPath,
                IsOnline = excluded.IsOnline,
                LastSeenUtc = excluded.LastSeenUtc,
                IsFavorite = excluded.IsFavorite,
                CurrentUserLogin = excluded.CurrentUserLogin,
                CurrentUserFullName = excluded.CurrentUserFullName,
                PinnedUserLogin = excluded.PinnedUserLogin,
                PinnedUserFullName = excluded.PinnedUserFullName,
                IsUserPinned = excluded.IsUserPinned,
                UserSessionStatus = excluded.UserSessionStatus,
                IsAdUserLockedOut = excluded.IsAdUserLockedOut,
                TeamViewerId = excluded.TeamViewerId,
                TeamViewerPortOpen = excluded.TeamViewerPortOpen,
                VncPortOpen = excluded.VncPortOpen,
                RdpPortOpen = excluded.RdpPortOpen,
                EncryptedTvPassword = excluded.EncryptedTvPassword,
                EncryptedVncPassword = excluded.EncryptedVncPassword,
                Note = excluded.Note,
                PreferredMethod = excluded.PreferredMethod,
                UpdatedAtUtc = excluded.UpdatedAtUtc
            RETURNING Id;
            """;

        string now = DateTime.UtcNow.ToString("O");
        if (item.CreatedAtUtc == default)
        {
            item.CreatedAtUtc = DateTime.UtcNow;
        }
        item.UpdatedAtUtc = DateTime.UtcNow;

        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        BindComputerParameters(cmd, item, now);

        object? result = await cmd.ExecuteScalarAsync(cancellationToken);
        long id = result is null or DBNull ? item.Id : Convert.ToInt64(result);
        item.Id = id;
        return id;
    }

    public async Task UpdateInspectorFieldsAsync(ComputerItem item, CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE Computers
            SET IsFavorite = @IsFavorite,
                PinnedUserLogin = @PinnedUserLogin,
                PinnedUserFullName = @PinnedUserFullName,
                IsUserPinned = @IsUserPinned,
                TeamViewerId = @TeamViewerId,
                EncryptedTvPassword = @EncryptedTvPassword,
                EncryptedVncPassword = @EncryptedVncPassword,
                Note = @Note,
                PreferredMethod = @PreferredMethod,
                UpdatedAtUtc = @UpdatedAtUtc
            WHERE Id = @Id;
            """;

        item.UpdatedAtUtc = DateTime.UtcNow;

        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@Id", item.Id);
        cmd.Parameters.AddWithValue("@IsFavorite", item.IsFavorite ? 1 : 0);
        cmd.Parameters.AddWithValue("@PinnedUserLogin", (object?)LoginNormalizer.NormalizeOrNull(item.PinnedUserLogin) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@PinnedUserFullName", (object?)NullIfEmpty(item.PinnedUserFullName) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@IsUserPinned", item.IsUserPinned ? 1 : 0);
        cmd.Parameters.AddWithValue("@TeamViewerId", item.TeamViewerId ?? string.Empty);
        cmd.Parameters.AddWithValue("@EncryptedTvPassword", item.EncryptedTvPassword ?? string.Empty);
        cmd.Parameters.AddWithValue("@EncryptedVncPassword", item.EncryptedVncPassword ?? string.Empty);
        cmd.Parameters.AddWithValue("@Note", item.Note ?? string.Empty);
        cmd.Parameters.AddWithValue("@PreferredMethod", string.IsNullOrWhiteSpace(item.PreferredMethod) ? "Default" : item.PreferredMethod);
        cmd.Parameters.AddWithValue("@UpdatedAtUtc", item.UpdatedAtUtc.ToString("O"));

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<int> ResetAllPreferredMethodsToDefaultAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE Computers
            SET PreferredMethod = 'Default',
                UpdatedAtUtc = @UpdatedAtUtc
            WHERE PreferredMethod <> 'Default';
            """;

        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@UpdatedAtUtc", DateTime.UtcNow.ToString("O"));
        return await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateNetworkStatusAsync(
        long id,
        bool isOnline,
        DateTime? lastSeenUtc,
        bool teamViewerPortOpen,
        bool vncPortOpen,
        bool rdpPortOpen,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE Computers
            SET IsOnline = @IsOnline,
                LastSeenUtc = @LastSeenUtc,
                TeamViewerPortOpen = @TeamViewerPortOpen,
                VncPortOpen = @VncPortOpen,
                RdpPortOpen = @RdpPortOpen,
                UpdatedAtUtc = @UpdatedAtUtc
            WHERE Id = @Id;
            """;

        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@Id", id);
        cmd.Parameters.AddWithValue("@IsOnline", isOnline ? 1 : 0);
        cmd.Parameters.AddWithValue("@LastSeenUtc", (object?)lastSeenUtc?.ToString("O") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@TeamViewerPortOpen", teamViewerPortOpen ? 1 : 0);
        cmd.Parameters.AddWithValue("@VncPortOpen", vncPortOpen ? 1 : 0);
        cmd.Parameters.AddWithValue("@RdpPortOpen", rdpPortOpen ? 1 : 0);
        cmd.Parameters.AddWithValue("@UpdatedAtUtc", DateTime.UtcNow.ToString("O"));

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateScanResultAsync(ComputerItem item, CancellationToken cancellationToken = default)
    {
        const string sql = """
            UPDATE Computers
            SET IpAddress = @IpAddress,
                MacAddress = @MacAddress,
                IsOnline = @IsOnline,
                LastSeenUtc = @LastSeenUtc,
                TeamViewerPortOpen = @TeamViewerPortOpen,
                VncPortOpen = @VncPortOpen,
                RdpPortOpen = @RdpPortOpen,
                CurrentUserLogin = @CurrentUserLogin,
                CurrentUserFullName = @CurrentUserFullName,
                PinnedUserLogin = @PinnedUserLogin,
                PinnedUserFullName = @PinnedUserFullName,
                IsUserPinned = @IsUserPinned,
                UserSessionStatus = @UserSessionStatus,
                IsAdUserLockedOut = @IsAdUserLockedOut,
                TeamViewerId = @TeamViewerId,
                UpdatedAtUtc = @UpdatedAtUtc
            WHERE Id = @Id;
            """;

        item.UpdatedAtUtc = DateTime.UtcNow;

        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@Id", item.Id);
        cmd.Parameters.AddWithValue("@IpAddress", item.IpAddress ?? string.Empty);
        cmd.Parameters.AddWithValue("@MacAddress", item.MacAddress ?? string.Empty);
        cmd.Parameters.AddWithValue("@IsOnline", item.IsOnline ? 1 : 0);
        cmd.Parameters.AddWithValue("@LastSeenUtc", (object?)item.LastSeenUtc?.ToString("O") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@TeamViewerPortOpen", item.TeamViewerPortOpen ? 1 : 0);
        cmd.Parameters.AddWithValue("@VncPortOpen", item.VncPortOpen ? 1 : 0);
        cmd.Parameters.AddWithValue("@RdpPortOpen", item.RdpPortOpen ? 1 : 0);
        cmd.Parameters.AddWithValue("@CurrentUserLogin", LoginNormalizer.Normalize(item.CurrentUserLogin));
        cmd.Parameters.AddWithValue("@CurrentUserFullName", item.CurrentUserFullName ?? string.Empty);
        cmd.Parameters.AddWithValue("@PinnedUserLogin", (object?)LoginNormalizer.NormalizeOrNull(item.PinnedUserLogin) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@PinnedUserFullName", (object?)NullIfEmpty(item.PinnedUserFullName) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@IsUserPinned", item.IsUserPinned ? 1 : 0);
        cmd.Parameters.AddWithValue("@UserSessionStatus", item.UserSessionStatus ?? "Offline");
        cmd.Parameters.AddWithValue("@IsAdUserLockedOut", item.IsAdUserLockedOut ? 1 : 0);
        cmd.Parameters.AddWithValue("@TeamViewerId", item.TeamViewerId ?? string.Empty);
        cmd.Parameters.AddWithValue("@UpdatedAtUtc", item.UpdatedAtUtc.ToString("O"));

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<string?> GetMostFrequentUserLoginAsync(
        long computerId,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT UserLogin
            FROM ScanAndConnectHistory
            WHERE ComputerId = @ComputerId
              AND ActionType = 'SessionScan'
              AND TRIM(UserLogin) <> ''
            GROUP BY LOWER(UserLogin)
            ORDER BY COUNT(*) DESC, MAX(CreatedAtUtc) DESC
            LIMIT 1;
            """;

        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@ComputerId", computerId);

        object? result = await cmd.ExecuteScalarAsync(cancellationToken);
        return result is string login ? LoginNormalizer.NormalizeOrNull(login) : null;
    }

    public async Task SyncFromActiveDirectoryAsync(
        IReadOnlyList<AdComputerRecord> adComputers,
        IReadOnlyList<AdUserItem> adUsers,
        CancellationToken cancellationToken = default)
    {
        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);

        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);

        try
        {
            string now = DateTime.UtcNow.ToString("O");

            const string upsertUserSql = """
                INSERT INTO AdUsers (
                    SamAccountName, DisplayName, Department, Company, Title, Email, TelephoneNumber,
                    OrganizationalUnit, IsEnabled, IsLockedOut, IsPasswordExpired, LastLogonComputer, SyncedAtUtc
                ) VALUES (
                    @SamAccountName, @DisplayName, @Department, @Company, @Title, @Email, @TelephoneNumber,
                    @OrganizationalUnit, @IsEnabled, @IsLockedOut, @IsPasswordExpired, @LastLogonComputer, @SyncedAtUtc
                )
                ON CONFLICT(SamAccountName) DO UPDATE SET
                    DisplayName = excluded.DisplayName,
                    Department = excluded.Department,
                    Company = excluded.Company,
                    Title = excluded.Title,
                    Email = excluded.Email,
                    TelephoneNumber = excluded.TelephoneNumber,
                    OrganizationalUnit = excluded.OrganizationalUnit,
                    IsEnabled = excluded.IsEnabled,
                    IsLockedOut = excluded.IsLockedOut,
                    IsPasswordExpired = excluded.IsPasswordExpired,
                    SyncedAtUtc = excluded.SyncedAtUtc;
                """;

            foreach (AdUserItem user in adUsers)
            {
                string normalizedSam = LoginNormalizer.Normalize(user.SamAccountName);
                if (string.IsNullOrWhiteSpace(normalizedSam))
                {
                    continue;
                }

                user.SamAccountName = normalizedSam;

                await using (var dedupeCmd = connection.CreateCommand())
                {
                    dedupeCmd.Transaction = transaction;
                    dedupeCmd.CommandText = """
                        DELETE FROM AdUsers
                        WHERE LOWER(SamAccountName) = LOWER(@SamAccountName) COLLATE NOCASE
                          AND SamAccountName <> @SamAccountName;
                        """;
                    dedupeCmd.Parameters.AddWithValue("@SamAccountName", normalizedSam);
                    await dedupeCmd.ExecuteNonQueryAsync(cancellationToken);
                }

                await using var userCmd = connection.CreateCommand();
                userCmd.Transaction = transaction;
                userCmd.CommandText = upsertUserSql;
                userCmd.Parameters.AddWithValue("@SamAccountName", normalizedSam);
                userCmd.Parameters.AddWithValue("@DisplayName", user.DisplayName);
                userCmd.Parameters.AddWithValue("@Department", user.Department);
                userCmd.Parameters.AddWithValue("@Company", user.Company);
                userCmd.Parameters.AddWithValue("@Title", user.Title);
                userCmd.Parameters.AddWithValue("@Email", user.Email);
                userCmd.Parameters.AddWithValue("@TelephoneNumber", user.TelephoneNumber);
                userCmd.Parameters.AddWithValue("@OrganizationalUnit", user.OrganizationalUnit);
                userCmd.Parameters.AddWithValue("@IsEnabled", user.IsEnabled ? 1 : 0);
                userCmd.Parameters.AddWithValue("@IsLockedOut", user.IsLockedOut ? 1 : 0);
                userCmd.Parameters.AddWithValue("@IsPasswordExpired", user.IsPasswordExpired ? 1 : 0);
                userCmd.Parameters.AddWithValue("@LastLogonComputer", user.LastLogonComputer);
                userCmd.Parameters.AddWithValue("@SyncedAtUtc", now);
                await userCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            // Preserve user-owned fields (IsUserPinned, PinnedUserLogin/AssignedUserLogin, TeamViewerId,
            // EncryptedTvPassword, EncryptedVncPassword, IsFavorite, Note, PreferredMethod) on conflict.
            const string upsertComputerFromAdSql = """
                INSERT INTO Computers (
                    HostName, IpAddress, MacAddress, Department, OuPath,
                    IsOnline, LastSeenUtc, IsFavorite,
                    CurrentUserLogin, CurrentUserFullName, PinnedUserLogin, PinnedUserFullName, IsUserPinned,
                    UserSessionStatus, IsAdUserLockedOut, TeamViewerId,
                    TeamViewerPortOpen, VncPortOpen, RdpPortOpen,
                    EncryptedTvPassword, EncryptedVncPassword, Note, PreferredMethod,
                    CreatedAtUtc, UpdatedAtUtc
                ) VALUES (
                    @HostName, '', '', @Department, @OuPath,
                    0, NULL, 0,
                    '', '', NULL, NULL, 0,
                    'Offline', 0, '',
                    0, 0, 0,
                    '', '', '', 'Default',
                    @CreatedAtUtc, @UpdatedAtUtc
                )
                ON CONFLICT(HostName) DO UPDATE SET
                    Department = excluded.Department,
                    OuPath = excluded.OuPath,
                    UpdatedAtUtc = excluded.UpdatedAtUtc;
                """;

            var adHostSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (AdComputerRecord pc in adComputers)
            {
                adHostSet.Add(pc.HostName);
                await using var compCmd = connection.CreateCommand();
                compCmd.Transaction = transaction;
                compCmd.CommandText = upsertComputerFromAdSql;
                compCmd.Parameters.AddWithValue("@HostName", pc.HostName);
                compCmd.Parameters.AddWithValue("@Department", pc.OrganizationalUnit);
                compCmd.Parameters.AddWithValue("@OuPath", pc.DistinguishedName);
                compCmd.Parameters.AddWithValue("@CreatedAtUtc", now);
                compCmd.Parameters.AddWithValue("@UpdatedAtUtc", now);
                await compCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            // Refresh AD lock flag on existing computers based on synced AdUsers.
            const string syncLockStatusSql = """
                UPDATE Computers
                SET IsAdUserLockedOut = COALESCE(
                    (SELECT IsLockedOut
                     FROM AdUsers
                     WHERE LOWER(AdUsers.SamAccountName) = LOWER(
                         CASE
                             WHEN Computers.PinnedUserLogin IS NOT NULL AND TRIM(Computers.PinnedUserLogin) <> ''
                                 THEN Computers.PinnedUserLogin
                             ELSE Computers.CurrentUserLogin
                         END) COLLATE NOCASE
                     LIMIT 1),
                    0);
                """;
            await using (var lockCmd = connection.CreateCommand())
            {
                lockCmd.Transaction = transaction;
                lockCmd.CommandText = syncLockStatusSql;
                await lockCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            // Remove the 5 starter demo computers if they do not exist in the synced domain.
            foreach (string demoHost in StarterDemoHosts)
            {
                if (adHostSet.Contains(demoHost))
                {
                    continue;
                }

                await using var deleteCmd = connection.CreateCommand();
                deleteCmd.Transaction = transaction;
                deleteCmd.CommandText = "DELETE FROM Computers WHERE LOWER(HostName) = LOWER(@HostName);";
                deleteCmd.Parameters.AddWithValue("@HostName", demoHost);
                await deleteCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task MarkUserUnlockedAsync(string samAccountName, CancellationToken cancellationToken = default)
    {
        string cleanLogin = LoginNormalizer.Normalize(samAccountName);
        if (string.IsNullOrWhiteSpace(cleanLogin))
        {
            return;
        }

        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);

        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        try
        {
            await using (var userCmd = connection.CreateCommand())
            {
                userCmd.Transaction = transaction;
                userCmd.CommandText = """
                    UPDATE AdUsers
                    SET IsLockedOut = 0
                    WHERE LOWER(SamAccountName) = LOWER(@Login) COLLATE NOCASE;
                    """;
                userCmd.Parameters.AddWithValue("@Login", cleanLogin);
                await userCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var compCmd = connection.CreateCommand())
            {
                compCmd.Transaction = transaction;
                compCmd.CommandText = """
                    UPDATE Computers
                    SET IsAdUserLockedOut = 0,
                        UpdatedAtUtc = @UpdatedAtUtc
                    WHERE LOWER(COALESCE(NULLIF(TRIM(PinnedUserLogin), ''), CurrentUserLogin)) = LOWER(@Login) COLLATE NOCASE;
                    """;
                compCmd.Parameters.AddWithValue("@Login", cleanLogin);
                compCmd.Parameters.AddWithValue("@UpdatedAtUtc", DateTime.UtcNow.ToString("O"));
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

    public async Task DeleteComputerAsync(long id, CancellationToken cancellationToken = default)
    {
        const string sql = "DELETE FROM Computers WHERE Id = @Id;";

        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@Id", id);
        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<List<AdUserItem>> GetAllAdUsersAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT Id, SamAccountName, DisplayName, Department, Company, Title, Email, TelephoneNumber,
                   OrganizationalUnit, IsEnabled, IsLockedOut, IsPasswordExpired, LastLogonComputer, SyncedAtUtc
            FROM AdUsers
            ORDER BY DisplayName ASC, SamAccountName ASC;
            """;

        var users = new List<AdUserItem>();
        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            users.Add(MapAdUser(reader));
        }

        return users;
    }

    public async Task UpsertAdUserAsync(AdUserItem user, CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO AdUsers (
                SamAccountName, DisplayName, Department, Company, Title, Email, TelephoneNumber,
                OrganizationalUnit, IsEnabled, IsLockedOut, IsPasswordExpired, LastLogonComputer, SyncedAtUtc
            ) VALUES (
                @SamAccountName, @DisplayName, @Department, @Company, @Title, @Email, @TelephoneNumber,
                @OrganizationalUnit, @IsEnabled, @IsLockedOut, @IsPasswordExpired, @LastLogonComputer, @SyncedAtUtc
            )
            ON CONFLICT(SamAccountName) DO UPDATE SET
                DisplayName = excluded.DisplayName,
                Department = excluded.Department,
                Company = excluded.Company,
                Title = excluded.Title,
                Email = excluded.Email,
                TelephoneNumber = excluded.TelephoneNumber,
                OrganizationalUnit = excluded.OrganizationalUnit,
                IsEnabled = excluded.IsEnabled,
                IsLockedOut = excluded.IsLockedOut,
                IsPasswordExpired = excluded.IsPasswordExpired,
                LastLogonComputer = excluded.LastLogonComputer,
                SyncedAtUtc = excluded.SyncedAtUtc;
            """;

        string normalizedSam = LoginNormalizer.Normalize(user.SamAccountName);
        if (string.IsNullOrWhiteSpace(normalizedSam))
        {
            return;
        }

        user.SamAccountName = normalizedSam;
        user.SyncedAtUtc = DateTime.UtcNow;

        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@SamAccountName", normalizedSam);
        cmd.Parameters.AddWithValue("@DisplayName", user.DisplayName);
        cmd.Parameters.AddWithValue("@Department", user.Department);
        cmd.Parameters.AddWithValue("@Company", user.Company);
        cmd.Parameters.AddWithValue("@Title", user.Title);
        cmd.Parameters.AddWithValue("@Email", user.Email);
        cmd.Parameters.AddWithValue("@TelephoneNumber", user.TelephoneNumber);
        cmd.Parameters.AddWithValue("@OrganizationalUnit", user.OrganizationalUnit);
        cmd.Parameters.AddWithValue("@IsEnabled", user.IsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("@IsLockedOut", user.IsLockedOut ? 1 : 0);
        cmd.Parameters.AddWithValue("@IsPasswordExpired", user.IsPasswordExpired ? 1 : 0);
        cmd.Parameters.AddWithValue("@LastLogonComputer", user.LastLogonComputer);
        cmd.Parameters.AddWithValue("@SyncedAtUtc", user.SyncedAtUtc.ToString("O"));

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task AddHistoryEntryAsync(ScanAndConnectHistoryItem entry, CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO ScanAndConnectHistory (
                ComputerId, HostName, IpAddress, ActionType, Method, UserLogin, Success, Details, CreatedAtUtc
            ) VALUES (
                @ComputerId, @HostName, @IpAddress, @ActionType, @Method, @UserLogin, @Success, @Details, @CreatedAtUtc
            );
            """;

        entry.CreatedAtUtc = DateTime.UtcNow;

        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@ComputerId", (object?)entry.ComputerId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@HostName", entry.HostName);
        cmd.Parameters.AddWithValue("@IpAddress", entry.IpAddress);
        cmd.Parameters.AddWithValue("@ActionType", entry.ActionType);
        cmd.Parameters.AddWithValue("@Method", entry.Method);
        cmd.Parameters.AddWithValue("@UserLogin", entry.UserLogin ?? string.Empty);
        cmd.Parameters.AddWithValue("@Success", entry.Success ? 1 : 0);
        cmd.Parameters.AddWithValue("@Details", entry.Details);
        cmd.Parameters.AddWithValue("@CreatedAtUtc", entry.CreatedAtUtc.ToString("O"));

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<List<ScanAndConnectHistoryItem>> GetRecentHistoryAsync(
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT Id, ComputerId, HostName, IpAddress, ActionType, Method, UserLogin, Success, Details, CreatedAtUtc
            FROM ScanAndConnectHistory
            ORDER BY CreatedAtUtc DESC
            LIMIT @Limit;
            """;

        var list = new List<ScanAndConnectHistoryItem>();
        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@Limit", limit);

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(new ScanAndConnectHistoryItem
            {
                Id = reader.GetInt64(0),
                ComputerId = reader.IsDBNull(1) ? null : reader.GetInt64(1),
                HostName = reader.GetString(2),
                IpAddress = reader.GetString(3),
                ActionType = reader.GetString(4),
                Method = reader.GetString(5),
                UserLogin = reader.GetString(6),
                Success = reader.GetInt64(7) != 0,
                Details = reader.GetString(8),
                CreatedAtUtc = ParseUtc(reader.GetString(9)) ?? DateTime.UtcNow
            });
        }

        return list;
    }

    public async Task<AppSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        const string sql = """
            SELECT Id, Theme, DefaultTvPasswordEncrypted, DefaultVncPasswordEncrypted,
                   VncViewerPath, TeamViewerPath, SubnetCidr, AdDomain, AdSearchBaseDn,
                   PingTimeoutMs, PortCheckTimeoutMs, ScanConcurrencyLimit, AutoScanIntervalSeconds,
                   DefaultConnectMethod, AllowTeamViewerIdConnection, EnableTvToVncFallback, TeamViewerWaitSeconds, MinimizeToTrayOnClose, UpdatedAtUtc
            FROM AppSettings
            WHERE Id = 1;
            """;

        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return new AppSettings();
        }

        return new AppSettings
        {
            Id = reader.GetInt32(0),
            Theme = reader.GetString(1),
            DefaultTvPasswordEncrypted = reader.GetString(2),
            DefaultVncPasswordEncrypted = reader.GetString(3),
            VncViewerPath = reader.GetString(4),
            TeamViewerPath = reader.GetString(5),
            SubnetCidr = reader.GetString(6),
            AdDomain = reader.GetString(7),
            AdSearchBaseDn = reader.GetString(8),
            PingTimeoutMs = reader.GetInt32(9),
            PortCheckTimeoutMs = reader.GetInt32(10),
            ScanConcurrencyLimit = reader.GetInt32(11),
            AutoScanIntervalSeconds = reader.GetInt32(12),
            DefaultConnectMethod = reader.GetString(13),
            AllowTeamViewerIdConnection = reader.GetInt64(14) != 0,
            EnableTvToVncFallback = reader.GetInt64(15) != 0,
            TeamViewerWaitSeconds = AppSettings.NormalizeTeamViewerWaitSeconds(reader.GetInt32(16)),
            MinimizeToTrayOnClose = reader.GetInt64(17) != 0,
            UpdatedAtUtc = ParseUtc(reader.GetString(18)) ?? DateTime.UtcNow
        };
    }

    public async Task SaveSettingsAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        const string sql = """
            INSERT INTO AppSettings (
                Id, Theme, DefaultTvPasswordEncrypted, DefaultVncPasswordEncrypted,
                VncViewerPath, TeamViewerPath, SubnetCidr, AdDomain, AdSearchBaseDn,
                PingTimeoutMs, PortCheckTimeoutMs, ScanConcurrencyLimit, AutoScanIntervalSeconds,
                DefaultConnectMethod, AllowTeamViewerIdConnection, EnableTvToVncFallback, TeamViewerWaitSeconds, MinimizeToTrayOnClose, UpdatedAtUtc
            ) VALUES (
                1, @Theme, @DefaultTvPasswordEncrypted, @DefaultVncPasswordEncrypted,
                @VncViewerPath, @TeamViewerPath, @SubnetCidr, @AdDomain, @AdSearchBaseDn,
                @PingTimeoutMs, @PortCheckTimeoutMs, @ScanConcurrencyLimit, @AutoScanIntervalSeconds,
                @DefaultConnectMethod, @AllowTeamViewerIdConnection, @EnableTvToVncFallback, @TeamViewerWaitSeconds, @MinimizeToTrayOnClose, @UpdatedAtUtc
            )
            ON CONFLICT(Id) DO UPDATE SET
                Theme = excluded.Theme,
                DefaultTvPasswordEncrypted = excluded.DefaultTvPasswordEncrypted,
                DefaultVncPasswordEncrypted = excluded.DefaultVncPasswordEncrypted,
                VncViewerPath = excluded.VncViewerPath,
                TeamViewerPath = excluded.TeamViewerPath,
                SubnetCidr = excluded.SubnetCidr,
                AdDomain = excluded.AdDomain,
                AdSearchBaseDn = excluded.AdSearchBaseDn,
                PingTimeoutMs = excluded.PingTimeoutMs,
                PortCheckTimeoutMs = excluded.PortCheckTimeoutMs,
                ScanConcurrencyLimit = excluded.ScanConcurrencyLimit,
                AutoScanIntervalSeconds = excluded.AutoScanIntervalSeconds,
                DefaultConnectMethod = excluded.DefaultConnectMethod,
                AllowTeamViewerIdConnection = excluded.AllowTeamViewerIdConnection,
                EnableTvToVncFallback = excluded.EnableTvToVncFallback,
                TeamViewerWaitSeconds = excluded.TeamViewerWaitSeconds,
                MinimizeToTrayOnClose = excluded.MinimizeToTrayOnClose,
                UpdatedAtUtc = excluded.UpdatedAtUtc;
            """;

        settings.UpdatedAtUtc = DateTime.UtcNow;

        await using SqliteConnection connection = await OpenConnectionAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@Theme", settings.Theme);
        cmd.Parameters.AddWithValue("@DefaultTvPasswordEncrypted", settings.DefaultTvPasswordEncrypted);
        cmd.Parameters.AddWithValue("@DefaultVncPasswordEncrypted", settings.DefaultVncPasswordEncrypted);
        cmd.Parameters.AddWithValue("@VncViewerPath", settings.VncViewerPath);
        cmd.Parameters.AddWithValue("@TeamViewerPath", settings.TeamViewerPath);
        cmd.Parameters.AddWithValue("@SubnetCidr", settings.SubnetCidr);
        cmd.Parameters.AddWithValue("@AdDomain", settings.AdDomain);
        cmd.Parameters.AddWithValue("@AdSearchBaseDn", settings.AdSearchBaseDn);
        cmd.Parameters.AddWithValue("@PingTimeoutMs", settings.PingTimeoutMs);
        cmd.Parameters.AddWithValue("@PortCheckTimeoutMs", settings.PortCheckTimeoutMs);
        cmd.Parameters.AddWithValue("@ScanConcurrencyLimit", settings.ScanConcurrencyLimit);
        cmd.Parameters.AddWithValue("@AutoScanIntervalSeconds", settings.AutoScanIntervalSeconds);
        cmd.Parameters.AddWithValue("@DefaultConnectMethod", settings.DefaultConnectMethod);
        cmd.Parameters.AddWithValue("@AllowTeamViewerIdConnection", settings.AllowTeamViewerIdConnection ? 1 : 0);
        cmd.Parameters.AddWithValue("@EnableTvToVncFallback", settings.EnableTvToVncFallback ? 1 : 0);
        cmd.Parameters.AddWithValue("@TeamViewerWaitSeconds", AppSettings.NormalizeTeamViewerWaitSeconds(settings.TeamViewerWaitSeconds));
        cmd.Parameters.AddWithValue("@MinimizeToTrayOnClose", settings.MinimizeToTrayOnClose ? 1 : 0);
        cmd.Parameters.AddWithValue("@UpdatedAtUtc", settings.UpdatedAtUtc.ToString("O"));

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    private static void BindComputerParameters(SqliteCommand cmd, ComputerItem item, string nowUtc)
    {
        cmd.Parameters.AddWithValue("@HostName", item.HostName);
        cmd.Parameters.AddWithValue("@IpAddress", item.IpAddress);
        cmd.Parameters.AddWithValue("@MacAddress", item.MacAddress);
        cmd.Parameters.AddWithValue("@Department", item.Department);
        cmd.Parameters.AddWithValue("@OuPath", item.OuPath);
        cmd.Parameters.AddWithValue("@IsOnline", item.IsOnline ? 1 : 0);
        cmd.Parameters.AddWithValue("@LastSeenUtc", (object?)item.LastSeenUtc?.ToString("O") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@IsFavorite", item.IsFavorite ? 1 : 0);
        cmd.Parameters.AddWithValue("@CurrentUserLogin", LoginNormalizer.Normalize(item.CurrentUserLogin));
        cmd.Parameters.AddWithValue("@CurrentUserFullName", item.CurrentUserFullName);
        cmd.Parameters.AddWithValue("@PinnedUserLogin", (object?)LoginNormalizer.NormalizeOrNull(item.PinnedUserLogin) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@PinnedUserFullName", (object?)NullIfEmpty(item.PinnedUserFullName) ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@IsUserPinned", item.IsUserPinned ? 1 : 0);
        cmd.Parameters.AddWithValue("@UserSessionStatus", item.UserSessionStatus);
        cmd.Parameters.AddWithValue("@IsAdUserLockedOut", item.IsAdUserLockedOut ? 1 : 0);
        cmd.Parameters.AddWithValue("@TeamViewerId", item.TeamViewerId);
        cmd.Parameters.AddWithValue("@TeamViewerPortOpen", item.TeamViewerPortOpen ? 1 : 0);
        cmd.Parameters.AddWithValue("@VncPortOpen", item.VncPortOpen ? 1 : 0);
        cmd.Parameters.AddWithValue("@RdpPortOpen", item.RdpPortOpen ? 1 : 0);
        cmd.Parameters.AddWithValue("@EncryptedTvPassword", item.EncryptedTvPassword);
        cmd.Parameters.AddWithValue("@EncryptedVncPassword", item.EncryptedVncPassword);
        cmd.Parameters.AddWithValue("@Note", item.Note);
        cmd.Parameters.AddWithValue("@PreferredMethod", item.PreferredMethod);
        cmd.Parameters.AddWithValue("@CreatedAtUtc", item.CreatedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("@UpdatedAtUtc", nowUtc);
    }

    private static ComputerItem MapComputer(SqliteDataReader reader)
    {
        return new ComputerItem
        {
            Id = reader.GetInt64(0),
            HostName = reader.GetString(1),
            IpAddress = reader.GetString(2),
            MacAddress = reader.GetString(3),
            Department = reader.GetString(4),
            OuPath = reader.GetString(5),
            IsOnline = reader.GetInt64(6) != 0,
            LastSeenUtc = reader.IsDBNull(7) ? null : ParseUtc(reader.GetString(7)),
            IsFavorite = reader.GetInt64(8) != 0,
            CurrentUserLogin = reader.GetString(9),
            CurrentUserFullName = reader.GetString(10),
            PinnedUserLogin = reader.IsDBNull(11) ? null : reader.GetString(11),
            PinnedUserFullName = reader.IsDBNull(12) ? null : reader.GetString(12),
            IsUserPinned = reader.GetInt64(13) != 0,
            UserSessionStatus = reader.GetString(14),
            IsAdUserLockedOut = reader.GetInt64(15) != 0,
            TeamViewerId = reader.GetString(16),
            TeamViewerPortOpen = reader.GetInt64(17) != 0,
            VncPortOpen = reader.GetInt64(18) != 0,
            RdpPortOpen = reader.GetInt64(19) != 0,
            EncryptedTvPassword = reader.GetString(20),
            EncryptedVncPassword = reader.GetString(21),
            Note = reader.GetString(22),
            PreferredMethod = reader.GetString(23),
            CreatedAtUtc = ParseUtc(reader.GetString(24)) ?? DateTime.UtcNow,
            UpdatedAtUtc = ParseUtc(reader.GetString(25)) ?? DateTime.UtcNow
        };
    }

    private static AdUserItem MapAdUser(SqliteDataReader reader)
    {
        return new AdUserItem
        {
            Id = reader.GetInt64(0),
            SamAccountName = reader.GetString(1),
            DisplayName = reader.GetString(2),
            Department = reader.GetString(3),
            Company = reader.GetString(4),
            Title = reader.GetString(5),
            Email = reader.GetString(6),
            TelephoneNumber = reader.GetString(7),
            OrganizationalUnit = reader.GetString(8),
            IsEnabled = reader.GetInt64(9) != 0,
            IsLockedOut = reader.GetInt64(10) != 0,
            IsPasswordExpired = reader.GetInt64(11) != 0,
            LastLogonComputer = reader.GetString(12),
            SyncedAtUtc = ParseUtc(reader.GetString(13)) ?? DateTime.UtcNow
        };
    }

    private static DateTime? ParseUtc(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return DateTime.TryParse(
            value,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind,
            out DateTime dt)
            ? dt
            : null;
    }

    private static string? NullIfEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
