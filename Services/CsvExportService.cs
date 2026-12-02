using System.Globalization;
using System.IO;
using System.Text;
using GVRemoteControl.Models;

namespace GVRemoteControl.Services;

/// <summary>
/// Exports computer inventory lists to UTF-8 BOM semicolon-delimited CSV for Russian Excel compatibility.
/// </summary>
public sealed class CsvExportService
{
    private static readonly Encoding Utf8BomEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);

    public async Task ExportAsync(
        string filePath,
        IEnumerable<ComputerItem> computers,
        CancellationToken cancellationToken = default)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Имя ПК;Подразделение (OU);IP-адрес;MAC-адрес;ФИО пользователя;Логин;Статус сессии;Онлайн;TeamViewer;VNC;TeamViewer ID;Заметка;Последний раз в сети");

        foreach (ComputerItem pc in computers)
        {
            string ouOrDept = !string.IsNullOrWhiteSpace(pc.OuPath) ? pc.OuPath : pc.Department;
            string lastSeen = pc.LastSeenUtc.HasValue
                ? pc.LastSeenUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
                : string.Empty;

            string[] columns =
            [
                EscapeCsv(pc.HostName),
                EscapeCsv(ouOrDept),
                EscapeCsv(pc.IpAddress),
                EscapeCsv(pc.MacAddress),
                EscapeCsv(pc.DisplayUserFullName),
                EscapeCsv(pc.DisplayUserLogin),
                EscapeCsv(pc.SessionStatusLabel),
                EscapeCsv(pc.IsOnline ? "Да" : "Нет"),
                EscapeCsv(pc.TeamViewerPortOpen ? "Открыт" : "Закрыт"),
                EscapeCsv(pc.VncPortOpen ? "Открыт" : "Закрыт"),
                EscapeCsv(pc.TeamViewerId),
                EscapeCsv(pc.Note),
                EscapeCsv(lastSeen)
            ];

            sb.AppendLine(string.Join(';', columns));
        }

        await File.WriteAllTextAsync(filePath, sb.ToString(), Utf8BomEncoding, cancellationToken);
    }

    private static string EscapeCsv(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        bool needsQuotes = value.IndexOfAny([';', '"', '\r', '\n']) >= 0;
        if (!needsQuotes)
        {
            return value;
        }

        return $"\"{value.Replace("\"", "\"\"")}\"";
    }
}
