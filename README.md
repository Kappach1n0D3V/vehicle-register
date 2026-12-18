# Vehicle Register

Vehicle Register is a Windows desktop app for second-hand vehicle sellers. It tracks stock and sales, searches vehicle and contact details, previews attached images and PDFs, and stores photos of the front, rear, left and right sides of each vehicle.

Switch between light and dark mode from the title bar. **Updates** checks the public GitHub releases for a newer Windows installer, verifies its integrity and installs it without replacing the local database.

Download **Vehicle-Register-Setup.exe** from the [latest release](../../releases/latest). Setup adds a desktop shortcut and configures the app to open at Windows sign-in.

Records, photos and documents are encrypted locally for the signed-in Windows account. **Local data location** lets you move the database to a chosen folder on the PC.

**Backup & restore** saves a password-protected backup to a local folder or a Google Drive for desktop folder. Each destination remembers its folder and backup key. Restore adds missing vehicles and updates older records while preserving newer local records. Keep the backup password for recovery.

## Build

On Windows x64, install the .NET 10 SDK and run `./installer/Build.ps1` from the repository root. The installer is written to `artifacts/Vehicle Register Setup.exe`.
