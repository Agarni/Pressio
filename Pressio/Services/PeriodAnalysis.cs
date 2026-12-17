using System;
using System.Collections.Generic;
using System.Linq;
using Pressio.Models;

namespace Pressio.Services;

public readonly record struct ReadingPeriod(DateTime Start, DateTime End, bool CalendarMonth = false)
{
    public string Label => $"{Start:dd/MM/yyyy} – {End:dd/MM/yyyy}";
    public static ReadingPeriod Current(string option, DateTime today)
    {
        today = today.Date;
        if (option == "Mês")
        {
            var first = new DateTime(today.Year, today.Month, 1);
            return new(first, first.AddMonths(1).AddDays(-1), true);
        }
        if (option == "Semana")
        {
            var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
            return new(monday, monday.AddDays(6));
        }
        var days = option switch { "Hoje" => 1, "Últimos 7 dias" => 7, "Últimos 15 dias" => 15, _ => 30 };
        return new(today.AddDays(1 - days), today);
    }

    public ReadingPeriod Move(int direction)
    {
        if (CalendarMonth) return Current("Mês", Start.AddMonths(direction));
        int shift = direction * ((End - Start).Days + 1);
        return new(Start.AddDays(shift), End.AddDays(shift));
    }

    public List<BloodPressureMeasurement> Select(IEnumerable<BloodPressureMeasurement> source)
    {
        var (start, end, _) = this;
        return source.Where(m => m.MeasuredAt.Date >= start && m.MeasuredAt.Date <= end)
            .OrderBy(m => m.MeasuredAt).ToList();
    }
}

public sealed record PeriodSummary(string Pressure, string Pulse, int Count, int Days)
{
    public static PeriodSummary Calculate(IReadOnlyList<BloodPressureMeasurement> items)
    {
        static int Round(double n) => (int)Math.Round(n, MidpointRounding.AwayFromZero);
        var pressure = items.Count == 0 ? "—" : BloodPressureMeasurement.Format(
            Round(items.Average(m => m.Systolic)), Round(items.Average(m => m.Diastolic)));
        var pulse = items.Average(m => (double?)m.HeartRate);
        return new(pressure, pulse.HasValue ? $"{Round(pulse.Value)} bpm" : "—", items.Count,
            items.Select(m => m.MeasuredAt.Date).Distinct().Count());
    }
}
