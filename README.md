# Vehicle Register

Vehicle Register is a Windows desktop application for second-hand vehicle dealers. Manage vehicles in stock, record sales, find owner and buyer details, and keep vehicle documents and photos together in one searchable register.

**[Download the latest Windows installer (.exe)](https://github.com/Kappach1n0D3V/vehicle-register/releases/latest/download/Vehicle-Register-Setup.exe)** · [Release notes](https://github.com/Kappach1n0D3V/vehicle-register/releases/latest)

**Version 1.6.0** · Windows 10/11 (64-bit)

![Vehicle overview in dark mode](docs/screenshots/vehicle-overview-dark.png)

## Features

- **Inventory and search** – Browse photo cards or a table, filter by All vehicles, In stock or Sold, and find records by vehicle number, owner or buyer name, or phone number. Search suggestions help you find matches.
- **Vehicle records** – Store registration number, make, model, manufacture year, optional kilometers traveled, owner details and sale status. Selecting Sold reveals the buyer's details.
- **Documents** – Attach front and back images or PDFs for owner Aadhaar, buyer Aadhaar and the vehicle RC book. NOC is optional.
- **Additional files** – Keep named owner, vehicle and buyer attachments in separate sections. Rename, replace, remove or view individual files. Each file can be up to 20 MB.
- **Vehicle photos** – Upload and preview front, rear, left and right photos.
- **Record overview** – Switch between Overview, Documents and Photos, or edit the record using Details, Documents and Photos tabs. Back navigation preserves inventory search and filters.
- **Light and dark themes** – Choose a lavender and navy light theme or a charcoal, blue and amber dark theme. Both include subtle transitions and reduced-motion support.
- **Local storage, backups and updates** – Choose where records are stored, create encrypted backups, restore records, manage Windows startup and check for new GitHub releases in Settings.

## Screenshots

### Add or edit a vehicle · Light mode

![Tabbed vehicle form with buyer details shown after Sold is selected](docs/screenshots/add-vehicle-light.png)

### Document management · Dark mode

![Owner, Aadhaar, RC book, optional NOC and additional buyer documents](docs/screenshots/vehicle-documents-dark.png)

Screenshots use demonstration data.

## Getting started

1. Download and run [Vehicle-Register-Setup.exe](https://github.com/Kappach1n0D3V/vehicle-register/releases/latest/download/Vehicle-Register-Setup.exe).
2. Launch Vehicle Register using the desktop shortcut. Setup enables launch at Windows sign-in by default.
3. Select **Add vehicle**, fill in the details, and choose In stock or Sold.
4. Use **Documents** and **Photos** to attach files, then select **Save vehicle** to save the entire record.
5. Open **Settings** to choose your preferred local data folder, select a theme, manage startup and configure backups.

The app requires the Microsoft Edge WebView2 Runtime. Internet access is needed to download updates or sync a Google Drive backup. Routine vehicle registration and search work locally.

### Viewing documents

Images and PDFs open inside the app. Common text, Office and OpenDocument files have text previews. **Save a copy** lets you export an additional file in its original format for use with a compatible application.

## Data storage and backup

Vehicle records, attachments and photos are encrypted locally for the signed-in Windows account. Use **Settings → Local data location** to move the database to a folder of your choice.

### Back up

1. Open **Settings → Backup & restore**.
2. Choose a local folder or Google Drive.
3. Select a destination folder. For Google Drive, choose a folder within your signed-in Google Drive for desktop.
4. Set a backup password of at least 12 characters on the first backup and select **Back up now**.

The app writes or updates an encrypted backup containing the records and original files. Google Drive for desktop syncs the backup when connected.

### Restore

Open **Backup & restore → Restore a backup**, select the backup destination and enter its password. Restore adds missing records and updates older records while preserving newer local records.

Keep the backup password somewhere safe so the backup can be restored on another Windows PC.

## Updates

Select **Settings → Check for updates** to download and verify the latest installer from GitHub. Existing installations can update directly using the same installer.

## Build from source

On Windows x64, install the .NET 10 SDK and run the following PowerShell command from the repository root.

```powershell
./installer/Build.ps1
```

The installer is generated at `artifacts/Vehicle Register Setup.exe`.

The application uses .NET, WPF, WebView2, SQLite and a local HTML/CSS/JavaScript interface.
