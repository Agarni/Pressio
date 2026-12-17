using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Data.Sqlite;
using Pressio.Models;

namespace Pressio.Services;

public sealed record BackupVersion(string Path, DateTime Created, bool BeforeRestore)
{
    public string Label => $"{Created:dd/MM/yyyy HH:mm:ss} · {(BeforeRestore ? "Pré-restauração" : "Diário")}";
}

// As versões pertencem à instalação local. Nenhum token ou configuração de conexão é exportado.
public sealed class BackupService
{
    private const string Preferences = "('Appearance','PrimaryColor','MeasurementDisplayFormat','LastPatientId')";
    private const string Stamp = "yyyyMMdd-HHmmss-fffffff";
    private readonly string _database;
    private readonly string _directory;
    private readonly object _gate = new();
    private string History => Path.Combine(_directory, "historico.txt");

    public BackupService(string database)
    {
        _database = database;
        _directory = Path.Combine(Path.GetDirectoryName(database)!, "Backups");
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = path, Mode = mode, Pooling = false
        }.ToString());
        db.Open();
        Execute(db, "PRAGMA trusted_schema=OFF;");
        return db;
    }

    private static void Execute(SqliteConnection db, string sql, SqliteTransaction? transaction = null)
    {
        using var cmd = db.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void Check(SqliteConnection db)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA integrity_check";
        if (cmd.ExecuteScalar() as string != "ok") throw new InvalidDataException("Banco SQLite danificado.");
        cmd.CommandText = """
            SELECT COUNT(*) FROM sqlite_master WHERE type='table'
              AND name IN ('Patients','BloodPressureMeasurements','Reminders','Settings');
            """;
        if ((long)cmd.ExecuteScalar()! != 4) throw new InvalidDataException("Arquivo incompatível com o Pressio.");
        cmd.CommandText = """
            SELECT COUNT(*) FROM BloodPressureMeasurements m LEFT JOIN Patients p ON p.Id=m.PatientId
            WHERE m.Deleted=0 AND (p.Id IS NULL OR m.PatientSyncId IS NOT p.SyncId OR
                m.Systolic NOT BETWEEN 50 AND 300 OR m.Diastolic NOT BETWEEN 30 AND 200);
            """;
        if ((long)cmd.ExecuteScalar()! != 0) throw new InvalidDataException("Há aferições inválidas ou sem usuário.");
        cmd.CommandText = "SELECT BirthDate FROM Patients WHERE BirthDate IS NOT NULL";
        using (var patients = cmd.ExecuteReader())
            while (patients.Read())
                if (!DateTime.TryParse(patients.GetString(0), out _))
                    throw new InvalidDataException("Data de nascimento inválida.");
        cmd.CommandText = "SELECT Time FROM Reminders";
        using (var reminders = cmd.ExecuteReader())
            while (reminders.Read())
                if (!TimeSpan.TryParse(reminders.GetString(0), out var time) || time < TimeSpan.Zero || time >= TimeSpan.FromDays(1))
                    throw new InvalidDataException("Horário de lembrete inválido.");
        foreach (string table in new[] { "Patients", "BloodPressureMeasurements", "Reminders" })
        {
            cmd.CommandText = $"SELECT SyncId, UpdatedAtUtc, COUNT(*) FROM {table} GROUP BY SyncId";
            using var ids = cmd.ExecuteReader();
            while (ids.Read())
                if (ids.IsDBNull(0) || string.IsNullOrWhiteSpace(ids.GetString(0)) || ids.GetInt32(2) != 1 ||
                    ids.IsDBNull(1) || !DateTimeOffset.TryParse(ids.GetString(1), out _))
                    throw new InvalidDataException("Dados de sincronização incompatíveis.");
        }
        cmd.CommandText = "SELECT MeasuredAtUtc,MedicationTiming,Arm,Position FROM BloodPressureMeasurements";
        using var rows = cmd.ExecuteReader();
        while (rows.Read())
            if (!DateTimeOffset.TryParse(rows.GetString(0), out _) ||
                !Enum.TryParse<MedicationTiming>(rows.GetString(1), out _) ||
                !Enum.TryParse<Arm>(rows.GetString(2), out _) ||
                !Enum.TryParse<BodyPosition>(rows.GetString(3), out _))
                throw new InvalidDataException("Há aferições com dados incompatíveis.");
    }

    private void Snapshot(string path)
    {
        using var source = Open(_database, SqliteOpenMode.ReadOnly);
        using var clean = Open(":memory:", SqliteOpenMode.Memory);
        source.BackupDatabase(clean);
        Execute(clean, $"""
            PRAGMA secure_delete=ON;
            DELETE FROM Settings WHERE Key NOT IN {Preferences};
            VACUUM;
            """);
        using var target = Open(path, SqliteOpenMode.ReadWriteCreate);
        clean.BackupDatabase(target);
        Check(target);
    }

    public IReadOnlyList<BackupVersion> Versions()
    {
        var versions = new List<BackupVersion>();
        if (!Directory.Exists(_directory)) return versions;
        foreach (var file in Directory.EnumerateFiles(_directory, "*.db"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (!(name.StartsWith("auto-") || name.StartsWith("prev-"))) continue;
            if (DateTime.TryParseExact(name[5..], Stamp, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc))
                versions.Add(new(file, utc.ToLocalTime(), name.StartsWith("prev-")));
        }
        return versions.OrderByDescending(v => v.Created).ToList();
    }

    public string RecentHistory() => File.Exists(History) ? File.ReadAllText(History) : "Nenhuma operação registrada.";

    public void Record(string action)
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(_directory);
                var older = File.Exists(History) ? File.ReadAllLines(History) : Array.Empty<string>();
                File.WriteAllLines(History, older.Prepend($"{DateTime.Now:dd/MM HH:mm} · {action}").Take(10));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private void SaveVersion(DateTime utc, bool before)
    {
        Directory.CreateDirectory(_directory);
        var prefix = before ? "prev-" : "auto-";
        var file = Path.Combine(_directory, prefix + utc.ToString(Stamp, CultureInfo.InvariantCulture) + ".db");
        var temp = file + ".tmp";
        try
        {
            Snapshot(temp);
            File.Move(temp, file);
            if (!before) Prune(false);
            Record(before ? "Cópia antes da restauração" : "Backup diário verificado");
        }
        finally { File.Delete(temp); }
    }

    private void Prune(bool before)
    {
        foreach (var old in Versions().Where(v => v.BeforeRestore == before).Skip(before ? 3 : 7))
            File.Delete(old.Path);
    }

    public void RunDaily(DateTime utc)
    {
        lock (_gate)
        {
            if (Versions().Any(v => !v.BeforeRestore && v.Created.Date == utc.ToLocalTime().Date)) return;
            using var db = Open(_database, SqliteOpenMode.ReadOnly);
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT EXISTS(SELECT 1 FROM Patients WHERE Deleted=0) OR EXISTS(SELECT 1 FROM Reminders WHERE Deleted=0)";
            if ((long)cmd.ExecuteScalar()! != 0) SaveVersion(utc, false);
        }
    }

    public byte[] Export()
    {
        lock (_gate)
        {
            var temp = Path.GetTempFileName();
            try { Snapshot(temp); return File.ReadAllBytes(temp); }
            finally { File.Delete(temp); }
        }
    }

    public void Verify(string path)
    {
        using var db = Open(path, SqliteOpenMode.ReadOnly);
        Check(db);
    }

    public void Restore(string path)
    {
        lock (_gate)
        {
            Verify(path);
            SaveVersion(DateTime.UtcNow, true);
            try { Import(path); }
            finally
            {
                try { Prune(true); }
                catch (IOException) { Record("Não foi possível remover uma cópia antiga"); }
            }
            Record("Restauração concluída");
        }
    }

    private void Import(string path)
    {
        using var db = Open(_database, SqliteOpenMode.ReadWrite);
        using var attach = db.CreateCommand();
        attach.CommandText = "ATTACH DATABASE $path AS backup";
        attach.Parameters.AddWithValue("$path", path);
        attach.ExecuteNonQuery();
        using var tx = db.BeginTransaction(deferred: true);
        // Importa apenas as colunas conhecidas, sem substituir o esquema, conexões ou gatilhos.
        foreach (string table in new[] { "Patients", "BloodPressureMeasurements", "Reminders" })
        {
            using var names = db.CreateCommand();
            names.Transaction = tx;
            names.CommandText = $"SELECT group_concat(name, ',') FROM pragma_table_info('{table}', 'main')";
            string columns = (string)names.ExecuteScalar()!;
            Execute(db, $"DELETE FROM main.{table}; INSERT INTO main.{table} ({columns}) SELECT {columns} FROM backup.{table}", tx);
        }
        Execute(db, $"""
            DELETE FROM main.Settings WHERE Key IN {Preferences} OR Key IN ('SupabaseSession','LastSyncAtUtc','AuthEmail');
            INSERT INTO main.Settings (Key,Value) SELECT Key,Value FROM backup.Settings WHERE Key IN {Preferences};
            """, tx);
        tx.Commit();
    }

    public void ClearLocal()
    {
        lock (_gate)
        {
            foreach (var v in Versions()) File.Delete(v.Path);
            File.Delete(History);
        }
    }
}
