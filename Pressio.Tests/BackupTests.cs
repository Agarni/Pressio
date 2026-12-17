using System;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.Data.Sqlite;
using Pressio.Models;
using Pressio.Services;
using Xunit;

namespace Pressio.Tests;

public sealed class BackupTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("PressioBackup").FullName;
    private readonly MeasurementRepository _repo;
    private readonly SettingsRepository _settings;
    private readonly ReminderRepository _reminders;
    private readonly BackupService _backups;
    private readonly long _patient;
    private readonly DateTime _now = DateTime.UtcNow;

    public BackupTests()
    {
        var db = Path.Combine(_dir, "pressio.db");
        _repo = new(db);
        _settings = new(db);
        _reminders = new(db);
        _backups = new(db);
        _patient = _repo.AddPatient("Teste", null, null);
    }

    [Fact]
    public void OnePerLocalDayRetainsSevenAndTenEvents()
    {
        for (var i = -12; i <= 0; i++)
        {
            _backups.RunDaily(_now.AddDays(i));
            _backups.RunDaily(_now.AddDays(i));
        }
        var versions = _backups.Versions();
        Assert.Equal(7, versions.Count);
        Assert.Equal(_now.ToLocalTime().Date.AddDays(-6), versions.Last().Created.Date);
        Assert.Equal(10, _backups.RecentHistory().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Length);
        _backups.ClearLocal();
        Assert.Empty(_backups.Versions());
        _repo.ClearAllData();
        _backups.RunDaily(_now);
        Assert.Empty(_backups.Versions());
    }

    [Fact]
    public void RecoverMeasurementsAndRemindersWithoutCredentialsAndUndoRestore()
    {
        _settings.SaveAuthSession("secret-place-holder");
        _settings.SaveAppearance("Escuro", "Azul");
        _repo.Add(new(125, 78, _now, MedicationTiming.BeforeMedication, "Notas", HeartRate: 75), _patient);
        _reminders.Add(new(0, TimeSpan.FromHours(9), ReminderDays.All, true));
        string sync = _repo.GetSyncMeasurements().Single().SyncId;
        var bytes = _backups.Export();
        Assert.DoesNotContain("secret-place-holder", Encoding.UTF8.GetString(bytes));
        var external = Path.Combine(_dir, "external.db");
        File.WriteAllBytes(external, bytes);
        _repo.ClearAllData();
        _reminders.ClearAllData();
        _settings.SaveAppearance("Claro", "Azul");
        _repo.AddPatient("Outra pessoa", null, null);
        _backups.Restore(external);
        Assert.Equal("Teste", Assert.Single(_repo.GetPatients()).Name);
        Assert.Equal(sync, Assert.Single(_repo.GetSyncMeasurements()).SyncId);
        Assert.Equal(75, Assert.Single(_repo.GetRecent(_patient)).HeartRate);
        Assert.Single(_reminders.GetAll());
        Assert.Equal("Escuro", _settings.GetAppearance());
        Assert.Empty(_settings.GetAuthSession());
        var original = Assert.Single(_backups.Versions());
        Assert.True(original.BeforeRestore);
        _backups.Restore(original.Path);
        Assert.Equal("Outra pessoa", Assert.Single(_repo.GetPatients()).Name);
        Assert.Empty(_reminders.GetAll());
        for (int i = 0; i < 4; i++) _backups.Restore(_backups.Versions().Last().Path);
        Assert.Equal(3, _backups.Versions().Count);
    }

    [Theory]
    [InlineData("DROP TABLE Reminders")]
    [InlineData("ALTER TABLE Reminders RENAME COLUMN Note TO Other")]
    [InlineData("UPDATE Patients SET BirthDate='inválida'")]
    public void IncompatibleRestoreLeavesLiveDatabaseUntouched(string sql)
    {
        var file = Path.Combine(_dir, "other.db");
        File.WriteAllBytes(file, _backups.Export());
        using (var db = new SqliteConnection($"Data Source={file};Pooling=False"))
        {
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
        _repo.AddPatient("Preservado", null, null);
        Assert.ThrowsAny<Exception>(() => _backups.Restore(file));
        Assert.Equal(2, _repo.GetPatients().Count);
    }

    [Fact]
    public void RejectsDamagedFile()
    {
        var file = Path.Combine(_dir, "broken.db");
        File.WriteAllText(file, "Inválido");
        Assert.ThrowsAny<Exception>(() => _backups.Restore(file));
        Assert.Single(_repo.GetPatients());
    }

    public void Dispose() => Directory.Delete(_dir, true);
}
