using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace VehicleRegister;

internal sealed record Vehicle
{
    public string Id { get; init; } = "";
    public int Revision { get; init; }
    public string Number { get; init; } = "";
    public string Make { get; init; } = "";
    public string Model { get; init; } = "";
    public int? Year { get; init; }
    public int? Kilometers { get; init; }
    public string Status { get; init; } = "stock";
    public string OwnerName { get; init; } = "";
    public string OwnerPhone { get; init; } = "";
    public string BuyerName { get; init; } = "";
    public string BuyerPhone { get; init; } = "";
    public Dictionary<string, string> Documents { get; init; } = new();
}

internal sealed record PickedDocument(string Name, byte[] Contents, string Type);
internal sealed record StoredDocument(string Name, byte[] Contents);

internal sealed class LedgerStore : IDisposable
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    internal static readonly HashSet<string> Slots = new() { "ownerAadhaar", "noc", "rc", "buyerAadhaar" };
    private readonly SqliteConnection database;

    static LedgerStore() => SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_winsqlite3());

    public LedgerStore(string directory)
    {
        Directory.CreateDirectory(directory);
        database = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(directory, "vehicles.db"),
            ForeignKeys = true,
            Pooling = false
        }.ToString());
        database.Open();
        using var command = database.CreateCommand();
        command.CommandText = """
            PRAGMA secure_delete = ON;
            CREATE TABLE IF NOT EXISTS vehicles (
                id TEXT PRIMARY KEY,
                revision INTEGER NOT NULL,
                updated TEXT NOT NULL,
                payload BLOB NOT NULL
            );
            CREATE TABLE IF NOT EXISTS documents (
                vehicle_id TEXT NOT NULL REFERENCES vehicles(id) ON DELETE CASCADE,
                slot TEXT NOT NULL,
                payload BLOB NOT NULL,
                PRIMARY KEY (vehicle_id, slot)
            );
            CREATE TABLE IF NOT EXISTS backup_settings (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                payload BLOB NOT NULL
            );
            """;
        command.ExecuteNonQuery();
    }

    public List<Vehicle> List() => List(null);

    private List<Vehicle> List(SqliteTransaction? transaction)
    {
        using var command = database.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT payload FROM vehicles ORDER BY updated DESC, id";
        using var reader = command.ExecuteReader();
        var vehicles = new List<Vehicle>();
        while (reader.Read())
            vehicles.Add(ReadVehicle(reader.GetFieldValue<byte[]>(0)));
        return vehicles;
    }

    public bool HasVehicles(SqliteTransaction? transaction = null)
    {
        using var command = database.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM vehicles)";
        return Convert.ToInt64(command.ExecuteScalar()) != 0;
    }

    public DriveBackupSettings? GetBackupSettings()
    {
        using var command = database.CreateCommand();
        command.CommandText = "SELECT payload FROM backup_settings WHERE id = 1";
        return command.ExecuteScalar() is byte[] payload
            ? JsonSerializer.Deserialize<DriveBackupSettings>(Unprotect(payload), Json)
            : null;
    }

    public void SaveBackupSettings(DriveBackupSettings settings, SqliteTransaction? transaction = null)
    {
        using var command = database.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO backup_settings (id, payload) VALUES (1, $payload)
            ON CONFLICT(id) DO UPDATE SET payload = $payload
            """;
        command.Parameters.AddWithValue("$payload", Protect(JsonSerializer.SerializeToUtf8Bytes(settings, Json)));
        command.ExecuteNonQuery();
    }

    public void ReadSnapshot(Action<IReadOnlyList<Vehicle>, Func<string, string, byte[]>> write)
    {
        using var transaction = database.BeginTransaction(deferred: true);
        write(List(transaction), (id, slot) => GetDocument(id, slot, transaction).Contents);
        transaction.Commit();
    }

    public void RestoreSnapshot(IReadOnlyList<Vehicle> vehicles, Func<string, string, byte[]> readDocument,
        DriveBackupSettings settings)
    {
        using var transaction = database.BeginTransaction();
        if (HasVehicles(transaction))
            throw new InvalidOperationException("Restore is available when the register is empty.");
        foreach (var saved in vehicles.Reverse())
        {
            if (!Guid.TryParseExact(saved.Id, "N", out _) || saved.Revision <= 0 ||
                saved.Documents.Keys.Any(slot => !Slots.Contains(slot)))
                throw new InvalidDataException();
            var vehicle = Validate(saved);
            WriteVehicle(vehicle, transaction);
            foreach (var slot in vehicle.Documents.Keys)
                WriteDocument(vehicle.Id, slot, readDocument(vehicle.Id, slot), transaction);
        }
        SaveBackupSettings(settings, transaction);
        transaction.Commit();
    }

    public Vehicle Save(Vehicle submission, IReadOnlyDictionary<string, PickedDocument?> changes)
    {
        submission = Validate(submission);
        if (changes.Keys.Any(slot => !Slots.Contains(slot)))
            throw new InvalidOperationException("Unknown document type.");

        using var transaction = database.BeginTransaction();
        var isNew = submission.Id.Length == 0;
        var id = isNew ? Guid.NewGuid().ToString("N") : submission.Id;
        Vehicle? previous = null;
        if (!isNew)
        {
            using var get = database.CreateCommand();
            get.Transaction = transaction;
            get.CommandText = "SELECT payload FROM vehicles WHERE id = $id";
            get.Parameters.AddWithValue("$id", id);
            if (get.ExecuteScalar() is byte[] payload)
                previous = ReadVehicle(payload);
            if (previous is null || previous.Revision != submission.Revision)
                throw new InvalidOperationException("This record changed. Reopen it and try again.");
        }

        var documents = previous?.Documents ?? new Dictionary<string, string>();
        foreach (var (slot, document) in changes)
        {
            if (document is null)
                documents.Remove(slot);
            else
                documents[slot] = document.Name;
        }

        var vehicle = submission with
        {
            Id = id,
            Revision = (previous?.Revision ?? 0) + 1,
            Documents = documents
        };
        WriteVehicle(vehicle, transaction);
        foreach (var (slot, document) in changes)
            WriteDocument(id, slot, document?.Contents, transaction);

        transaction.Commit();
        return vehicle;
    }

    private void WriteVehicle(Vehicle vehicle, SqliteTransaction transaction)
    {
        using var save = database.CreateCommand();
        save.Transaction = transaction;
        save.CommandText = """
            INSERT INTO vehicles (id, revision, updated, payload) VALUES ($id, $revision, $updated, $payload)
            ON CONFLICT(id) DO UPDATE SET revision = $revision, updated = $updated, payload = $payload
            """;
        save.Parameters.AddWithValue("$id", vehicle.Id);
        save.Parameters.AddWithValue("$revision", vehicle.Revision);
        save.Parameters.AddWithValue("$updated", DateTime.UtcNow.ToString("O"));
        save.Parameters.AddWithValue("$payload", Protect(JsonSerializer.SerializeToUtf8Bytes(vehicle, Json)));
        save.ExecuteNonQuery();
    }

    private void WriteDocument(string id, string slot, byte[]? contents, SqliteTransaction transaction)
    {
        using var update = database.CreateCommand();
        update.Transaction = transaction;
        update.Parameters.AddWithValue("$id", id);
        update.Parameters.AddWithValue("$slot", slot);
        if (contents is null)
        {
            update.CommandText = "DELETE FROM documents WHERE vehicle_id = $id AND slot = $slot";
        }
        else
        {
            update.CommandText = """
                INSERT INTO documents (vehicle_id, slot, payload) VALUES ($id, $slot, $payload)
                ON CONFLICT(vehicle_id, slot) DO UPDATE SET payload = $payload
                """;
            update.Parameters.AddWithValue("$payload", Protect(contents));
        }
        update.ExecuteNonQuery();
    }

    public StoredDocument GetDocument(string id, string slot, SqliteTransaction? transaction = null)
    {
        using var command = database.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT vehicles.payload, documents.payload
            FROM documents JOIN vehicles ON vehicles.id = documents.vehicle_id
            WHERE vehicle_id = $id AND slot = $slot
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$slot", slot);
        using var reader = command.ExecuteReader();
        if (!reader.Read())
            throw new InvalidOperationException("This document is no longer attached.");
        var record = ReadVehicle(reader.GetFieldValue<byte[]>(0));
        return new StoredDocument(record.Documents[slot], Unprotect(reader.GetFieldValue<byte[]>(1)));
    }

    private static Vehicle Validate(Vehicle vehicle)
    {
        if (vehicle.Status is not ("stock" or "sold"))
            throw new InvalidOperationException("Choose In stock or Sold.");
        if (vehicle.Year is null || vehicle.Year < 1886 || vehicle.Year > DateTime.Now.Year + 1)
            throw new InvalidOperationException("Enter a valid manufacture year.");
        if (vehicle.Kilometers is < 0 or > 99_999_999)
            throw new InvalidOperationException("Enter a valid kilometer reading.");
        var number = Field(vehicle.Number, "vehicle number", 24);
        if (!Regex.IsMatch(number, @"\A[A-Z0-9][A-Z0-9 -]*\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
            throw new InvalidOperationException("Use letters, numbers, spaces or hyphens in the vehicle number.");
        var sold = vehicle.Status == "sold";
        return vehicle with
        {
            Number = number.ToUpperInvariant(),
            Make = Field(vehicle.Make, "make", 80),
            Model = Field(vehicle.Model, "model", 80),
            OwnerName = Field(vehicle.OwnerName, "owner name", 120),
            OwnerPhone = Phone(vehicle.OwnerPhone, "owner phone number", true),
            BuyerName = Field(vehicle.BuyerName, "buyer name", 120, sold),
            BuyerPhone = Phone(vehicle.BuyerPhone, "buyer phone number", sold)
        };
    }

    private static string Field(string value, string label, int maxLength, bool required = true)
    {
        value = value.Trim();
        if ((required && value.Length == 0) || value.Length > maxLength || value.Any(char.IsControl))
            throw new InvalidOperationException($"Enter a valid {label}.");
        return value;
    }

    private static string Phone(string value, string label, bool required)
    {
        value = Field(value, label, 25, required);
        if (value.Length > 0 &&
            (!Regex.IsMatch(value, @"\A\+?[0-9() .-]+\z") || value.Count(char.IsAsciiDigit) is < 7 or > 15))
            throw new InvalidOperationException($"Enter a valid {label}.");
        return value;
    }

    private static Vehicle ReadVehicle(byte[] data) =>
        JsonSerializer.Deserialize<Vehicle>(Unprotect(data), Json) ?? throw new InvalidDataException();

    private static byte[] Protect(byte[] data) => ProtectedData.Protect(data, null, DataProtectionScope.CurrentUser);
    private static byte[] Unprotect(byte[] data) => ProtectedData.Unprotect(data, null, DataProtectionScope.CurrentUser);

    public void Dispose() => database.Dispose();
}
