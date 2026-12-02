using Microsoft.Win32;

namespace GVRemoteControl.Services;

/// <summary>
/// Displays the standard Windows SaveFileDialog for CSV exports.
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
}
