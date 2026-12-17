using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Pressio.Models;
using Pressio.Services;
using Xunit;

namespace Pressio.Tests;

public sealed class HealthExportTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("PressioHealth").FullName;
    private readonly MeasurementRepository _phone;
    private readonly FakeStore _store = new();
    private readonly long _owner;
    private readonly string _profile;
    private HealthExportCoordinator Coordinator() => new(_phone, _store, Path.Combine(_dir, "health.db"));
    private static BloodPressureMeasurement Reading() =>
        new(126, 78, DateTime.UtcNow.AddDays(-8), MedicationTiming.BeforeMedication, HeartRate: 72);

    public HealthExportTests()
    {
        _phone = new MeasurementRepository(Path.Combine(_dir, "phone.db"));
        _owner = _phone.AddPatient("Ana", null, null);
        _profile = _phone.GetPatientSyncId(_owner)!;
    }

    private SyncService Sync(string name, MeasurementRepository repo)
    {
        var path = Path.Combine(_dir, name + ".db");
        return new SyncService(repo, new ReminderRepository(path), new SettingsRepository(path), name);
    }

    [Fact]
    public async Task DesktopSyncUsesStableIdentityAcrossLocalIdsAndEdits()
    {
        var pc = new MeasurementRepository(Path.Combine(_dir, "pc.db"));
        var desktop = Sync("pc", pc);
        var phone = Sync("phone", _phone);
        var other = pc.AddPatient("Outro", null, null);
        pc.Delete(pc.Add(Reading(), other));
        desktop.ApplyRemote(phone.Serialize(phone.BuildLocalSnapshot()));
        var pcOwner = pc.GetPatientIdBySyncId(_profile)!.Value;
        Assert.NotEqual(_owner, pcOwner);
        var health = Coordinator();
        health.Configure(_profile);
        var reading = Reading();
        var pcId = pc.Add(reading, pcOwner);
        pc.Add(reading, other);
        void Pull() => phone.ApplyRemote(desktop.Serialize(desktop.BuildLocalSnapshot()));
        Pull();
        Assert.Equal(1, await health.SendPendingAsync());
        var first = Assert.Single(_store.Saved);
        Assert.NotEqual(pcId, first.LocalId);
        Assert.Equal(reading.MeasuredAt, first.MeasuredAt);
        Pull();
        Assert.Equal(0, await Coordinator().SendPendingAsync());
        pc.Update(reading with { Id = pcId, Systolic = 135, HeartRate = 84 });
        Pull();
        Assert.Equal(1, await health.SendPendingAsync());
        var edited = _store.Saved.Last();
        Assert.Equal(first.SyncId, edited.SyncId);
        Assert.True(edited.Version > first.Version);
        Assert.Equal(135, edited.Systolic);
        Assert.Equal(84, edited.HeartRate);
        Assert.Equal(0, await health.SendManualAsync(_profile, new HashSet<long> { first.LocalId }));
        pc.Delete(pcId);
        Pull();
        Assert.Equal(0, await health.SendPendingAsync());
        Assert.Equal(2, _store.Saved.Count);
    }

    [Fact]
    public async Task ManualRespectsFilterAndAutomaticDoesNotBackfillHistory()
    {
        var health = Coordinator();
        var old = _phone.Add(Reading(), _owner);
        _phone.Add(Reading(), _owner);
        Assert.Equal(0, await health.SendPendingAsync());
        health.Configure(_profile);
        Assert.Equal(0, await health.SendPendingAsync());
        var ids = new HashSet<long> { old };
        Assert.Equal(1, await health.SendManualAsync(_profile, ids));
        Assert.Equal(0, await Coordinator().SendManualAsync(_profile, ids));
        Assert.Equal(old, Assert.Single(_store.Saved).LocalId);
        health.Configure(null);
        _phone.Add(Reading(), _owner);
        Assert.Equal(0, await Coordinator().SendPendingAsync());
    }

    [Fact]
    public async Task FailureSurvivesRestartAndOverlappingRequestsDoNotResend()
    {
        var health = Coordinator();
        health.Configure(_profile);
        var id = _phone.Add(Reading(), _owner);
        _store.Fail = true;
        Assert.Equal(-1, await health.SendPendingAsync());
        _store.Fail = false;
        health = Coordinator();
        var results = await Task.WhenAll(health.SendPendingAsync(),
            health.SendManualAsync(_profile, new HashSet<long> { id }));
        Assert.Equal(new[] { 1, 0 }, results);
        Assert.Single(_store.Saved);
    }

    [Fact]
    public async Task PendingIsIndependentOfUiLimitAndExcludesDeletedRows()
    {
        var health = Coordinator();
        health.Configure(_profile);
        for (int i = 0; i < 105; i++) _phone.Add(Reading(), _owner);
        _phone.Delete(_phone.Add(Reading(), _owner));
        Assert.Equal(105, await health.SendPendingAsync());
        Assert.Equal(105, _store.Saved.Select(r => r.SyncId).Distinct().Count());
        Assert.Equal(0, await health.SendPendingAsync());
    }

    [Fact]
    public async Task PulseDenialDoesNotBlockPressureOnlyReadings()
    {
        var health = Coordinator();
        health.Configure(_profile);
        var withPulse = _phone.Add(Reading(), _owner);
        var pressureOnly = _phone.Add(Reading() with { HeartRate = null }, _owner);
        _store.DenyPulse = true;
        Assert.Equal(-1, await health.SendPendingAsync());
        Assert.Equal(pressureOnly, Assert.Single(_store.Saved).LocalId);
        _store.DenyPulse = false;
        Assert.Equal(1, await Coordinator().SendPendingAsync());
        Assert.Equal(withPulse, _store.Saved.Last().LocalId);
    }

    private sealed class FakeStore : IHealthExportService
    {
        public bool IsSupported => true;
        public string? LastError => null;
        public bool Fail { get; set; }
        public bool DenyPulse { get; set; }
        public List<HealthReading> Saved { get; } = new();
        public Task<bool> RequestAuthorizationAsync() => Task.FromResult(true);
        public async Task<bool> ExportAsync(IReadOnlyList<HealthReading> readings)
        {
            await Task.Yield();
            if (Fail || (DenyPulse && readings.Any(r => r.HeartRate.HasValue))) return false;
            Saved.AddRange(readings);
            return true;
        }
    }

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public async Task StatusTracksPendingAndLastConfirmedWritePerProfile()
    {
        var health = Coordinator();
        health.Configure(_profile);
        _phone.Add(Reading(), _owner);
        Assert.Equal(1, health.PendingCount);
        _store.Fail = true;
        await health.SendPendingAsync();
        Assert.Null(health.LastExport(_profile));
        Assert.Equal(1, Coordinator().PendingCount);
        _store.Fail = false;
        await health.SendPendingAsync();
        var last = health.LastExport(_profile);
        Assert.NotNull(last);
        Assert.Equal(0, Coordinator().PendingCount);
        Assert.Null(health.LastExport("outro"));
        await health.SendPendingAsync();
        Assert.Equal(last, Coordinator().LastExport(_profile));
    }
}
