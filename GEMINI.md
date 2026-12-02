# Project Rules: GVRemoteControl

## Tech Stack
- **Platform:** .NET 11 (`net11.0-windows`), C# 13, WPF.
- **UI Framework:** `WPF-UI` (`Wpf.Ui`). Use `FluentWindow`, `SymbolIcon`, `TextBox`, `Button`, `DataGrid` styled with WPF-UI resources. Support Dark/Light Fluent themes.
- **Architecture:** Strict MVVM using `CommunityToolkit.Mvvm` (`ObservableObject`, `[ObservableProperty]`, `[RelayCommand]`). Zero business logic in `.xaml.cs` code-behind.
- **Database:** `Microsoft.Data.Sqlite` (raw parameterized SQL, no Entity Framework). Store DB in `%LocalAppData%\GVRemoteControl\remote_admin.db`.
- **Security:** Encrypt all passwords using Windows DPAPI (`System.Security.Cryptography.ProtectedData`, `DataProtectionScope.CurrentUser`). Never store plaintext passwords in SQLite or pass VNC passwords via CLI arguments (use temporary `.vnc` options files and delete them 2 seconds after launch).

## Verification Rule
- After ANY modification to `.cs` or `.xaml` files, ALWAYS run `dotnet build` via terminal and fix all compilation errors or warnings before finishing the turn.