using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace VehicleRegister;

internal sealed record DriveBackupSettings(string Folder, byte[] Salt, byte[] Key, DateTimeOffset? LastSaved);
internal sealed record BackupDestination(string Folder, bool Configured, DateTimeOffset? LastSaved);
internal sealed record RestoreSummary(int Added, int Updated, int Kept, int Conflicts);
internal sealed record DriveBackupInfo(BackupDestination Drive, BackupDestination Local, RestoreSummary? Restored = null);

internal sealed class DriveBackup(string dataDirectory)
{
    private const string FileName = "Vehicle Register.vrbackup";
    private const string Header = "vehicle-register-v1";
    private const string Manifest = "vehicles";
    private const int FileLimit = 20 * 1024 * 1024;
    private const int ManifestLimit = 64 * 1024 * 1024;
    private const int SaltSize = 16;
    private const int NonceSize = 12;
    private const int TagSize = 16;

    public DriveBackupInfo GetInfo(LedgerStore store)
    {
        const string defaultDriveFolder = @"G:\My Drive";
        var drive = Destination(store.GetBackupSettings("drive"), Directory.Exists(defaultDriveFolder) ? defaultDriveFolder : "");
        var local = Destination(store.GetBackupSettings("local"), "");
        return new DriveBackupInfo(drive, local);
    }

    private static BackupDestination Destination(DriveBackupSettings? settings, string defaultFolder) =>
        new(settings?.Folder ?? defaultFolder, settings is not null, settings?.LastSaved);

    public DriveBackupInfo Write(string kind, string selectedFolder, string? password)
    {
        var folder = LocateFolder(kind, selectedFolder);
        var destination = Path.Combine(folder, FileName);
        var temporary = Path.Combine(folder, "." + Guid.NewGuid().ToString("N") + ".tmp");
        using var store = new LedgerStore(dataDirectory);
        var settings = store.GetBackupSettings(kind);
        try
        {
            var fileExists = File.Exists(destination);
            using (var existing = fileExists ? ZipFile.OpenRead(destination) : null)
            {
                if (existing is not null)
                {
                    var salt = ReadSalt(existing);
                    settings ??= CreateSettings(folder, salt, password);
                    if (!CryptographicOperations.FixedTimeEquals(settings.Salt, salt))
                        throw new InvalidOperationException("This folder contains a backup with a different key. Restore that backup or choose another folder.");
                }
                settings ??= CreateSettings(folder, RandomNumberGenerator.GetBytes(SaltSize), password);

                using var key = new AesGcm(settings.Key, TagSize);
                store.ReadSnapshot((vehicles, readDocument) =>
                {
                    if (existing is not null)
                        CheckForNewerRecords(existing, key, vehicles, readDocument);
                    var manifest = JsonSerializer.SerializeToUtf8Bytes(vehicles, LedgerStore.Json);
                    if (manifest.Length > ManifestLimit)
                        throw new InvalidOperationException("The vehicle index is too large for one backup.");
                    using var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
                    {
                        using (var header = archive.CreateEntry(Header, CompressionLevel.NoCompression).Open())
                            header.Write(settings.Salt);
                        WriteEntry(archive, key, Manifest, manifest);
                        foreach (var vehicle in vehicles)
                        {
                            foreach (var slot in vehicle.Documents.Keys)
                                WriteEntry(archive, key, EntryName(vehicle.Id, slot), readDocument(vehicle.Id, slot));
                        }
                    }
                    output.Flush(flushToDisk: true);
                });
            }

            File.Move(temporary, destination, overwrite: fileExists);
            store.SaveBackupSettings(kind, settings with { Folder = folder, LastSaved = DateTimeOffset.UtcNow });
            return GetInfo(store);
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("The existing backup couldn't be unlocked. Check the backup password or choose another folder.");
        }
        catch (Exception error) when (error is InvalidDataException or JsonException)
        {
            throw new InvalidOperationException("The existing file is not a readable Vehicle Register backup. Choose another folder.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("The backup couldn't be saved. Check that the folder is available and writable.");
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    public DriveBackupInfo Restore(string kind, string selectedFolder, string? password)
    {
        var folder = LocateFolder(kind, selectedFolder);
        using var store = new LedgerStore(dataDirectory);
        try
        {
            using var archive = ZipFile.OpenRead(Path.Combine(folder, FileName));
            var settings = CreateSettings(folder, ReadSalt(archive), password);
            using var key = new AesGcm(settings.Key, TagSize);
            var vehicles = ReadManifest(archive, key);
            var restored = store.RestoreSnapshot(vehicles,
                (id, slot) => ReadEntry(archive, key, EntryName(id, slot), FileLimit), kind, settings);
            return GetInfo(store) with { Restored = restored };
        }
        catch (CryptographicException)
        {
            throw new InvalidOperationException("The backup couldn't be unlocked. Check the password and try again.");
        }
        catch (Exception error) when (error is InvalidDataException or JsonException)
        {
            throw new InvalidOperationException("The backup file is incomplete or unreadable.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException($"Couldn't read {FileName}. Check that it's available in the selected folder.");
        }
    }

    private static string LocateFolder(string kind, string input)
    {
        if (kind is not ("local" or "drive"))
            throw new InvalidOperationException("Choose Local folder or Google Drive.");
        var trimmed = input.Trim();
        if (!Path.IsPathFullyQualified(trimmed) || !Directory.Exists(trimmed))
            throw new InvalidOperationException("Choose an existing folder on this PC.");
        return Path.GetFullPath(trimmed);
    }

    private static DriveBackupSettings CreateSettings(string folder, byte[] salt, string? password)
    {
        if (password is null || password.Length is < 12 or > 128 || string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Enter a backup password using 12 to 128 characters.");
        var key = Rfc2898DeriveBytes.Pbkdf2(password, salt, 600_000, HashAlgorithmName.SHA256, 32);
        return new DriveBackupSettings(folder, salt, key, null);
    }

    private static void CheckForNewerRecords(ZipArchive previous, AesGcm key, IReadOnlyList<Vehicle> vehicles,
        Func<string, string, byte[]> readDocument)
    {
        var current = vehicles.ToDictionary(vehicle => vehicle.Id);
        foreach (var saved in ReadManifest(previous, key))
        {
            if (!current.TryGetValue(saved.Id, out var local) || local.Revision < saved.Revision ||
                (local.Revision == saved.Revision &&
                 (JsonSerializer.Serialize(local, LedgerStore.Json) != JsonSerializer.Serialize(saved, LedgerStore.Json) ||
                  saved.Documents.Keys.Any(slot => !readDocument(saved.Id, slot).AsSpan()
                      .SequenceEqual(ReadEntry(previous, key, EntryName(saved.Id, slot), FileLimit))))))
                throw new InvalidOperationException("The existing backup has records that differ from this register. Restore it first or choose another folder.");
        }
    }

    private static List<Vehicle> ReadManifest(ZipArchive archive, AesGcm key) =>
        JsonSerializer.Deserialize<List<Vehicle>>(ReadEntry(archive, key, Manifest, ManifestLimit), LedgerStore.Json)
        ?? throw new InvalidDataException();

    private static byte[] ReadSalt(ZipArchive archive)
    {
        var entry = archive.GetEntry(Header);
        if (entry is null || entry.Length != SaltSize)
            throw new InvalidDataException();
        var salt = new byte[SaltSize];
        using var stream = entry.Open();
        stream.ReadExactly(salt);
        return salt;
    }

    private static string EntryName(string id, string slot) => id + "/" + slot;

    private static void WriteEntry(ZipArchive archive, AesGcm key, string name, byte[] plain)
    {
        var encrypted = new byte[plain.Length];
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        Span<byte> tag = stackalloc byte[TagSize];
        key.Encrypt(nonce, plain, encrypted, tag, Encoding.UTF8.GetBytes(name));
        using var entry = archive.CreateEntry(name, CompressionLevel.NoCompression).Open();
        entry.Write(nonce);
        entry.Write(tag);
        entry.Write(encrypted);
    }

    private static byte[] ReadEntry(ZipArchive archive, AesGcm key, string name, int limit)
    {
        var entry = archive.GetEntry(name);
        if (entry is null || entry.Length < NonceSize + TagSize || entry.Length > limit + NonceSize + TagSize)
            throw new InvalidDataException();
        using var stream = entry.Open();
        Span<byte> nonce = stackalloc byte[NonceSize];
        Span<byte> tag = stackalloc byte[TagSize];
        stream.ReadExactly(nonce);
        stream.ReadExactly(tag);
        var encrypted = new byte[entry.Length - NonceSize - TagSize];
        stream.ReadExactly(encrypted);
        var plain = new byte[encrypted.Length];
        key.Decrypt(nonce, encrypted, tag, plain, Encoding.UTF8.GetBytes(name));
        return plain;
    }
}
