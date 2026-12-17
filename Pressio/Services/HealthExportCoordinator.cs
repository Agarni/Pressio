using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace Pressio.Services;

// Estado exclusivo do aparelho, fora do banco de backup e do snapshot da nuvem.
public sealed class HealthExportCoordinator
{
    private readonly MeasurementRepository _measurements;
    private readonly IHealthExportService _service;
    private readonly string _connectionString;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private long _since;
    private int _generation;
    public string? PatientSyncId { get; private set; }

    public HealthExportCoordinator(MeasurementRepository measurements, IHealthExportService service, string? path = null)
    {
        _measurements = measurements;
        _service = service;
        _connectionString = new SqliteConnectionStringBuilder {
            DataSource = path ?? Path.ChangeExtension(PressioDatabase.Path, "health.db")
        }.ToString();
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS Automatic (Id INTEGER PRIMARY KEY CHECK(Id=1), Patient TEXT, Since INTEGER);
            CREATE TABLE IF NOT EXISTS LastExport (Patient TEXT PRIMARY KEY, SentUtc INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS Sent (SyncId TEXT PRIMARY KEY, Version INTEGER NOT NULL);
            SELECT Patient, Since FROM Automatic WHERE Id=1;
            """;
        using var reader = cmd.ExecuteReader();
        if (reader.Read())
        {
            PatientSyncId = reader.GetString(0);
            _since = reader.GetInt64(1);
        }
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connectionString);
        db.Open();
        return db;
    }

    public void Configure(string? patientSyncId)
    {
        var since = DateTime.UtcNow.Ticks;
        using var db = Open();
        using var cmd = db.CreateCommand();
        if (patientSyncId == null) cmd.CommandText = "DELETE FROM Automatic";
        else
        {
            cmd.CommandText = "INSERT OR REPLACE INTO Automatic VALUES (1,$patient,$since)";
            cmd.Parameters.AddWithValue("$patient", patientSyncId);
            cmd.Parameters.AddWithValue("$since", since);
        }
        cmd.ExecuteNonQuery();
        _generation++;
        PatientSyncId = patientSyncId;
        _since = since;
    }

    public int PendingCount => PatientSyncId is { } patient ? Pending(patient, null).Count : 0;

    public DateTime? LastExport(string patient)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT SentUtc FROM LastExport WHERE Patient=$patient";
        cmd.Parameters.AddWithValue("$patient", patient);
        return cmd.ExecuteScalar() is long ticks ? new DateTime(ticks, DateTimeKind.Utc).ToLocalTime() : null;
    }

    private IReadOnlyList<HealthReading> Pending(string patient, IReadOnlySet<long>? ids)
    {
        var readings = _measurements.GetHealthReadings(patient, ids == null ? _since : 0);
        if (readings.Count == 0) return readings;
        var sent = new Dictionary<string, long>();
        using (var db = Open())
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "SELECT SyncId, Version FROM Sent";
            using var reader = cmd.ExecuteReader();
            while (reader.Read()) sent[reader.GetString(0)] = reader.GetInt64(1);
        }
        return readings.Where(r => (ids == null || ids.Contains(r.LocalId))
            && r.Version > sent.GetValueOrDefault(r.SyncId)).ToList();
    }

    public Task<int> SendPendingAsync() => PatientSyncId is { } id
        ? SendAsync(id, null) : Task.FromResult(0);

    public Task<int> SendManualAsync(string patient, IReadOnlySet<long> ids) => SendAsync(patient, ids);

    // -1 indica falha. A próxima tentativa recalcula as pendências a partir do SQLite.
    private async Task<int> SendAsync(string patient, IReadOnlySet<long>? ids)
    {
        var generation = _generation;
        await _gate.WaitAsync();
        try
        {
            if (generation != _generation || !_service.IsSupported) return 0;
            var pending = Pending(patient, ids);
            int count = 0;
            // A falta de permissão para batimentos não deve bloquear aferições sem pulso.
            foreach (var batch in pending.GroupBy(r => r.HeartRate.HasValue)
                         .OrderBy(group => group.Key).SelectMany(group => group.Chunk(50)))
            {
                if (generation != _generation) break;
                if (!await _service.ExportAsync(batch)) return -1;
                if (generation != _generation) break;
                using var db = Open();
                using var transaction = db.BeginTransaction();
                using var cmd = db.CreateCommand();
                cmd.Transaction = transaction;
                cmd.CommandText = "INSERT OR REPLACE INTO Sent VALUES ($id,$version)";
                var id = cmd.Parameters.Add("$id", SqliteType.Text);
                var version = cmd.Parameters.Add("$version", SqliteType.Integer);
                foreach (var r in batch)
                {
                    id.Value = r.SyncId;
                    version.Value = r.Version;
                    cmd.ExecuteNonQuery();
                }
                if (_service.LastBatchWritten)
                {
                    cmd.Parameters.Clear();
                    cmd.CommandText = "INSERT OR REPLACE INTO LastExport VALUES ($patient,$utc)";
                    cmd.Parameters.AddWithValue("$patient", patient);
                    cmd.Parameters.AddWithValue("$utc", DateTime.UtcNow.Ticks);
                    cmd.ExecuteNonQuery();
                }
                transaction.Commit();
                count += batch.Length;
            }
            return count;
        }
        finally { _gate.Release(); }
    }
}
