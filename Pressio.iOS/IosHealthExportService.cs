using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Foundation;
using HealthKit;
using Pressio.Services;

namespace Pressio.iOS;

public sealed class IosHealthExportService : IHealthExportService
{
    private readonly HKHealthStore _store = new();
    private static readonly HKUnit MmHg = HKUnit.FromString("mmHg");
    private static readonly HKUnit Bpm = HKUnit.FromString("count/min");
    public bool IsSupported => HKHealthStore.IsHealthDataAvailable;
    public bool LastBatchWritten { get; private set; }
    public string? LastError { get; private set; }

    private static HKQuantityType? Systolic => HKQuantityType.Create(HKQuantityTypeIdentifier.BloodPressureSystolic);
    private static HKQuantityType? Diastolic => HKQuantityType.Create(HKQuantityTypeIdentifier.BloodPressureDiastolic);
    private static HKQuantityType? HeartRate => HKQuantityType.Create(HKQuantityTypeIdentifier.HeartRate);

    private bool CanWrite(HKQuantityType type) =>
        _store.GetAuthorizationStatus(type) == HKAuthorizationStatus.SharingAuthorized;

    public async Task<bool> RequestAuthorizationAsync()
    {
        LastError = null;
        if (Systolic is not { } sys || Diastolic is not { } dia || HeartRate is not { } hr) return false;
        using var share = new NSSet(new NSObject[] { sys, dia, hr });
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _store.RequestAuthorizationToShare(share, null, (ok, error) =>
        {
            LastError = error?.LocalizedDescription;
            completion.TrySetResult(ok);
        });
        // O sucesso do diálogo não significa que a gravação foi autorizada.
        return await completion.Task && CanWrite(sys) && CanWrite(dia);
    }

    private static NSDictionary Metadata(HealthReading r, string kind) =>
        NSDictionary.FromObjectsAndKeys(
            new NSObject[] { new NSString($"pressio.{r.SyncId}.{kind}"), NSNumber.FromInt64(r.Version) },
            new NSObject[] { HKMetadataKey.SyncIdentifier, HKMetadataKey.SyncVersion });

    // As versões antigas não gravavam SyncIdentifier. Consultar apenas a própria fonte
    // evita confundir medições de outros apps com exportações anteriores do Pressio.
    private async Task<HashSet<(long Second, int Value)>> LegacyAsync(HKQuantityType type, HKUnit unit,
        DateTime first, DateTime last)
    {
        using var source = HKQuery.GetPredicateForObjectsFromSource(HKSource.GetDefaultSource);
        using var period = HKQuery.GetPredicateForSamples((NSDate)first.AddSeconds(-1),
            (NSDate)last.AddSeconds(1), HKQueryOptions.None);
        using var predicate = NSCompoundPredicate.CreateAndPredicate(new[] { source, period });
        var completion = new TaskCompletionSource<HKSample[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var query = new HKSampleQuery(type, predicate, HKSampleQuery.NoLimit, null, (_, samples, error) =>
        {
            if (error != null) completion.TrySetException(new NSErrorException(error));
            else completion.TrySetResult(samples ?? Array.Empty<HKSample>());
        });
        _store.ExecuteQuery(query);
        var result = await completion.Task;
        return result.OfType<HKQuantitySample>()
            .Where(s => s.Metadata?.SyncIdentifier == null)
            .Select(s => (new DateTimeOffset((DateTime)s.StartDate).ToUnixTimeSeconds(),
                (int)Math.Round(s.Quantity.GetDoubleValue(unit)))).ToHashSet();
    }

    public async Task<bool> ExportAsync(IReadOnlyList<HealthReading> readings)
    {
        LastError = null;
        LastBatchWritten = false;
        if (readings.Count == 0) return true;
        if (Systolic is not { } systolic || Diastolic is not { } diastolic || HeartRate is not { } heartRate ||
            HKCorrelationType.Create(HKCorrelationTypeIdentifier.BloodPressure) is not { } corrType) return false;

        var hasPulse = readings.Any(r => r.HeartRate.HasValue);
        if (!CanWrite(systolic) || !CanWrite(diastolic) || (hasPulse && !CanWrite(heartRate)))
        {
            LastError = "Verifique as permissões para pressão arterial e frequência cardíaca.";
            return false;
        }
        var first = readings.Min(r => r.MeasuredAt);
        var last = readings.Max(r => r.MeasuredAt);
        var oldSys = await LegacyAsync(systolic, MmHg, first, last);
        var oldDia = await LegacyAsync(diastolic, MmHg, first, last);
        var oldPulse = hasPulse ? await LegacyAsync(heartRate, Bpm, first, last) : null;
        var objects = new List<HKObject>();
        foreach (var r in readings)
        {
            var start = (NSDate)r.MeasuredAt;
            var second = new DateTimeOffset(r.MeasuredAt).ToUnixTimeSeconds();
            if (!(oldSys.Contains((second, r.Systolic)) && oldDia.Contains((second, r.Diastolic))))
            {
                var sys = HKQuantitySample.FromType(systolic, HKQuantity.FromQuantity(MmHg, r.Systolic),
                    start, start, Metadata(r, "systolic"));
                var dia = HKQuantitySample.FromType(diastolic, HKQuantity.FromQuantity(MmHg, r.Diastolic),
                    start, start, Metadata(r, "diastolic"));
                using var pair = new NSSet(new NSObject[] { sys, dia });
                objects.Add(HKCorrelation.Create(corrType, start, start, pair, Metadata(r, "pressure")));
            }
            if (r.HeartRate is { } hr && oldPulse?.Contains((second, hr)) != true)
                objects.Add(HKQuantitySample.FromType(heartRate, HKQuantity.FromQuantity(Bpm, hr),
                    start, start, Metadata(r, "pulse")));
        }
        if (objects.Count == 0) return true;
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _store.SaveObjects(objects.ToArray(), (ok, error) =>
        {
            LastError = error?.LocalizedDescription;
            completion.TrySetResult(ok);
        });
        LastBatchWritten = await completion.Task;
        return LastBatchWritten;
    }
}
