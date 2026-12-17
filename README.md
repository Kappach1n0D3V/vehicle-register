# Vehicle Register

Vehicle Register is a Windows desktop app for second-hand vehicle sellers. It tracks stock and sales, searches vehicle and contact details, and previews attached images and PDFs.

Download **Vehicle-Register-Setup.exe** from the [latest release](../../releases/latest). Setup adds a desktop shortcut and configures the app to open at Windows sign-in.

Records and documents are encrypted locally for the signed-in Windows account. **Back up to Google Drive** updates a password-protected backup in your chosen Drive for desktop folder. Keep the backup password to restore records and documents.

## Build

On Windows x64, install the .NET 10 SDK and run `./installer/Build.ps1` from the repository root. The installer is written to `artifacts/Vehicle Register Setup.exe`.
