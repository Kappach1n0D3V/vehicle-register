# Vehicle Register

Vehicle Register is a Windows desktop app for second-hand vehicle sellers. It tracks stock and sales, searches vehicle and contact details, previews attached images and PDFs, and stores photos of the front, rear, left and right sides of each vehicle.

Choose **Card view** to browse by photo or **Table view** to compare records. Open a vehicle to see its overview, search its documents or browse its photos. **Back** (Alt + Left) returns to the previous screen and keeps inventory filters and search text.

Attach the front and back of the owner's Aadhaar, buyer's Aadhaar and vehicle RC book separately. NOC is optional.

When adding or editing a vehicle, switch between **Details**, **Documents** and **Photos** without losing unsaved changes. Select **Sold** to enter the buyer's name and phone number directly below the vehicle status. **Buyer documents** takes you to the buyer's Aadhaar and additional files, such as address proof or a sale agreement. Switching back to **In stock** preserves buyer information and files. **Save vehicle** saves all three tabs.

Under **Additional documents**, enter a name and upload a file. Repeat for as many attachments as needed, up to 20 MB each. You can rename, replace or remove each one independently. Both backup destinations include the names and original files. Use **View** for images, PDFs and text previews of common text, Office and OpenDocument files. **Save a copy** exports the original outside the encrypted register so you can open it with a compatible app.

Open **Settings** to change Windows startup, dark mode, data location and backups. The Windows startup switch controls the scheduled launch at sign-in, and updates preserve the setting. **Check for updates** downloads and verifies a newer public GitHub release.

Download **Vehicle-Register-Setup.exe** from the [latest release](../../releases/latest). Setup adds a desktop shortcut and configures the app to open at Windows sign-in.

Records, photos and documents are encrypted locally for the signed-in Windows account. **Local data location** lets you move the database to a chosen folder on the PC.

**Backup & restore** saves a password-protected backup to a local folder or a Google Drive for desktop folder. Each destination remembers its folder and backup key. Restore adds missing vehicles and updates older records while preserving newer local records. Keep the backup password for recovery.

## Build

On Windows x64, install the .NET 10 SDK and run `./installer/Build.ps1` from the repository root. The installer is written to `artifacts/Vehicle Register Setup.exe`.
