using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Foundation;
using HealthKit;
using Pressio.Services;

namespace Pressio.iOS;

// Exporta as medições de pressão para o app Saúde (HealthKit), sem conta de terceiros.
public sealed class IosHealthExportService : IHealthExportService
{
    private readonly HKHealthStore _store = new();
    private static readonly HKUnit MmHg = HKUnit.FromString("mmHg");
    private static readonly HKUnit Bpm = HKUnit.FromString("count/min");

    public bool IsSupported => true;

    // Preenchido quando uma operação falha (ex.: entitlement HealthKit ausente no build do AltStore).
    public string? LastError { get; private set; }

    private static HKQuantityType? Systolic => HKQuantityType.Create(HKQuantityTypeIdentifier.BloodPressureSystolic);
    private static HKQuantityType? Diastolic => HKQuantityType.Create(HKQuantityTypeIdentifier.BloodPressureDiastolic);
    private static HKQuantityType? HeartRate => HKQuantityType.Create(HKQuantityTypeIdentifier.HeartRate);

    private Task<bool> TypesUnavailable()
    {
        LastError = "Tipos de pressão ou frequência cardíaca indisponíveis no Saúde.";
        return Task.FromResult(false);
    }

    public Task<bool> RequestAuthorizationAsync()
    {
        LastError = null;
        var tcs = new TaskCompletionSource<bool>();
        if (Systolic is not { } systolic || Diastolic is not { } diastolic || HeartRate is not { } heartRate)
            return TypesUnavailable();

        var share = new NSSet(new NSObject[] { systolic, diastolic, heartRate });
        _store.RequestAuthorizationToShare(share, null, (ok, error) =>
        {
            if (!ok) LastError = error?.LocalizedDescription;
            tcs.TrySetResult(ok);
        });
        return tcs.Task;
    }

    public Task<bool> ExportAsync(IReadOnlyList<HealthReading> readings)
    {
        LastError = null;
        var tcs = new TaskCompletionSource<bool>();
        if (Systolic is not { } systolic || Diastolic is not { } diastolic || HeartRate is not { } heartRate ||
            HKCorrelationType.Create(HKCorrelationTypeIdentifier.BloodPressure) is not { } corrType)
            return TypesUnavailable();

        var objects = new List<HKObject>();

        foreach (var r in readings)
        {
            var start = (NSDate)r.MeasuredAt;
            var end = start;

            var sys = HKQuantity.FromQuantity(MmHg, r.Systolic);
            var dia = HKQuantity.FromQuantity(MmHg, r.Diastolic);
            var sysSample = HKQuantitySample.FromType(systolic, sys, start, end);
            var diaSample = HKQuantitySample.FromType(diastolic, dia, start, end);
            var correlation = HKCorrelation.Create(corrType, start, end, new NSSet(new NSObject[] { sysSample, diaSample }));
            objects.Add(correlation);

            if (r.HeartRate is { } hr)
                objects.Add(HKQuantitySample.FromType(heartRate, HKQuantity.FromQuantity(Bpm, hr), start, end));
        }

        _store.SaveObjects(objects.ToArray(), (ok, error) =>
        {
            if (!ok) LastError = error?.LocalizedDescription;
            tcs.TrySetResult(ok);
        });
        return tcs.Task;
    }
}
