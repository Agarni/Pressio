using System;
using System.Collections.Generic;
using System.Linq;

namespace Pressio.Services;

public static class MeasurementSeries
{
    public const string Prefix = "Série de pressão · ";

    public static bool TryCalculate(string first, string second, string third,
        out ParsedBloodPressure? result, out string? detail, out string? error)
    {
        detail = null;
        result = null;
        var items = new List<ParsedBloodPressure>();
        var inputs = string.IsNullOrWhiteSpace(third) ? new[] { first, second } : new[] { first, second, third };
        foreach (var input in inputs)
        {
            if (!BloodPressureParser.TryParse(input, out var reading, out error))
            {
                error = $"{items.Count + 1}ª aferição: {error}";
                return false;
            }
            items.Add(reading!);
        }
        static int Round(double n) => (int)Math.Round(n, MidpointRounding.AwayFromZero);
        result = new(Round(items.Average(m => m.Systolic)), Round(items.Average(m => m.Diastolic)));
        detail = Prefix + string.Join(" · ", items.Select(m => $"{m.Systolic}/{m.Diastolic}"));
        error = null;
        return true;
    }
}
