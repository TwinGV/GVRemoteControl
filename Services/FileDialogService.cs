using System.IO;
using Microsoft.Win32;

namespace GVRemoteControl.Services;

/// <summary>
/// Displays the standard Windows file dialogs for CSV exports and SQLite database selection.
/// </summary>
public sealed class FileDialogService : IFileDialogService
{
    public string? ShowSaveCsvDialog(string defaultFileName)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Экспорт списка компьютеров в CSV",
            FileName = defaultFileName,
            DefaultExt = ".csv",
            AddExtension = true,
            Filter = "CSV (разделитель — точка с запятой) (*.csv)|*.csv|Все файлы (*.*)|*.*"
        };

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? ShowSelectDatabaseDialog(string currentDatabasePath)
    {
        string? initialDir = Path.GetDirectoryName(currentDatabasePath);
        string initialName = Path.GetFileName(currentDatabasePath);

        var dialog = new SaveFileDialog
        {
            Title = "Выбор или создание файла базы данных SQLite",
            FileName = string.IsNullOrWhiteSpace(initialName) ? "remote_admin.db" : initialName,
            DefaultExt = ".db",
            AddExtension = true,
            OverwritePrompt = false,
            CreatePrompt = false,
            CheckPathExists = true,
            Filter = "База данных SQLite (*.db)|*.db|Все файлы (*.*)|*.*"
        };

        if (!string.IsNullOrWhiteSpace(initialDir) && Directory.Exists(initialDir))
        {
            dialog.InitialDirectory = initialDir;
        }

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }
}
