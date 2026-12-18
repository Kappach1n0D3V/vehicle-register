using System.IO;

namespace VehicleRegister;

internal sealed record StorageInfo(string Folder, bool PreviousCopyRetained = false);

internal sealed class LocalStorage : IDisposable
{
    private const string DatabaseName = "vehicles.db";
    private readonly string preference;
    public string Folder { get; private set; }
    public LedgerStore Store { get; private set; }

    public LocalStorage(string profile)
    {
        Directory.CreateDirectory(profile);
        preference = Path.Combine(profile, "storage-location.txt");
        Folder = Path.Combine(profile, "Data");
        if (File.Exists(preference))
        {
            Folder = File.ReadAllText(preference).Trim();
            if (!Path.IsPathFullyQualified(Folder) || !File.Exists(Path.Combine(Folder, DatabaseName)))
                throw new InvalidOperationException("The selected local data folder is unavailable. Reconnect it or return the database to that folder, then reopen Vehicle Register.");
        }
        Store = new LedgerStore(Folder);
    }

    public StorageInfo MoveTo(string selectedFolder)
    {
        if (!Path.IsPathFullyQualified(selectedFolder) || !Directory.Exists(selectedFolder))
            throw new InvalidOperationException("Choose an existing local folder on this PC.");
        var folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(selectedFolder));
        if (string.Equals(folder, Path.TrimEndingDirectorySeparator(Folder), StringComparison.OrdinalIgnoreCase))
            return new StorageInfo(Folder);

        var destination = Path.Combine(folder, DatabaseName);
        if (File.Exists(destination))
            throw new InvalidOperationException("This folder already contains a vehicle database. Choose another folder.");

        var temporary = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        var preferenceTemporary = preference + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var previousFile = Path.Combine(Folder, DatabaseName);
        LedgerStore? next = null;
        var copied = false;
        try
        {
            Store.CopyTo(temporary);
            File.Move(temporary, destination);
            copied = true;
            next = new LedgerStore(folder);
            File.WriteAllText(preferenceTemporary, folder);
            File.Move(preferenceTemporary, preference, overwrite: true);
            var previous = Store;
            Store = next;
            next = null;
            Folder = folder;
            previous.Dispose();
        }
        catch (Exception)
        {
            next?.Dispose();
            if (copied && Folder != folder)
                TryDelete(destination);
            throw new InvalidOperationException("The data could not be moved. Choose an available, writable local folder.");
        }
        finally
        {
            TryDelete(temporary);
            TryDelete(preferenceTemporary);
        }
        return new StorageInfo(Folder, !TryDelete(previousFile));
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Dispose() => Store.Dispose();
}
