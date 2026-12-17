using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Pressio.Models;
using Pressio.Services;

namespace Pressio.Tests;

public class DashboardCalculatorTests
{
    private static BloodPressureMeasurement M(int sys, int dia, DateTime when, MeasurementContext ctx = MeasurementContext.None, MedicationTiming med = MedicationTiming.NotInformed)
        => new BloodPressureMeasurement(sys, dia, when, med, null, ctx);

    [Fact]
    public void TimeDistribution_ComputesAveragesAndCounts()
    {
        BloodPressureMeasurement.UseShorthandFormat = false;
        var items = new List<BloodPressureMeasurement>
        {
            M(120, 80, new DateTime(2026, 9, 1, 8, 0, 0)),   // manhã
            M(130, 85, new DateTime(2026, 9, 1, 9, 0, 0)),   // manhã
            M(140, 90, new DateTime(2026, 9, 1, 15, 0, 0)),  // tarde
            M(150, 95, new DateTime(2026, 9, 1, 21, 0, 0)),  // noite
        };
        var slots = DashboardCalculator.TimeDistribution(items).ToDictionary(s => s.Label);

        Assert.Equal(2, slots["Manhã"].Count);
        Assert.Equal("125/83", slots["Manhã"].AverageText);
        Assert.Equal(1, slots["Tarde"].Count);
        Assert.Equal("0", slots["Madrugada"].Count.ToString());
        Assert.Equal("—", slots["Madrugada"].AverageText);
    }

    [Fact]
    public void ContextCounts_CountsOnlyPresentFactors()
    {
        var items = new List<BloodPressureMeasurement>
        {
            M(120, 80, DateTime.Now, MeasurementContext.Caffeine),
            M(130, 85, DateTime.Now, MeasurementContext.Caffeine | MeasurementContext.Stress),
            M(140, 90, DateTime.Now, MeasurementContext.None),
        };
        var counts = DashboardCalculator.ContextCounts(items).ToDictionary(c => c.Label, c => c.Count);
        Assert.Equal(2, counts["Café ou energético"]);
        Assert.Equal(1, counts["Estresse ou ansiedade"]);
    }

    [Fact]
    public void MedicationSummary_ReturnsDashWhenNone()
        => Assert.Equal("—", DashboardCalculator.MedicationSummary(new List<BloodPressureMeasurement>(), MedicationTiming.BeforeMedication));

    [Fact]
    public void FilterByPeriod_SevenDays_FiltersByDate()
    {
        var today = DateTime.Today;
        var items = new List<BloodPressureMeasurement>
        {
            M(120, 80, today.AddHours(8)),          // hoje
            M(130, 85, today.AddDays(-2).AddHours(8)), // 2 dias atrás
            M(140, 90, today.AddDays(-10).AddHours(8)), // fora
        };
        var result = DashboardCalculator.FilterByPeriod(items, "Últimos 7 dias", null, null);
        Assert.Equal(2, result.Count);
    }

    [Fact]
    public void FilterByPeriod_CustomRange()
    {
        var items = new List<BloodPressureMeasurement>
        {
            M(120, 80, new DateTime(2026, 8, 1, 8, 0, 0)),
            M(130, 85, new DateTime(2026, 8, 10, 8, 0, 0)),
            M(140, 90, new DateTime(2026, 8, 20, 8, 0, 0)),
        };
        var result = DashboardCalculator.FilterByPeriod(items, "Período personalizado", new DateTime(2026, 8, 5), new DateTime(2026, 8, 12));
        Assert.Single(result);
        Assert.Equal(new DateTime(2026, 8, 10, 8, 0, 0), result[0].MeasuredAt);
    }

    [Fact]
    public void FilterByPeriod_KeepsAllReadings()
    {
        var items = Enumerable.Range(1, 40)
            .Select(i => M(100 + i, 60, DateTime.Today.AddDays(-i).AddHours(8)))
            .ToList();
        var result = DashboardCalculator.FilterByPeriod(items, "Todo o histórico", null, null);
        Assert.Equal(40, result.Count);
        Assert.Equal(items.Last(), result.First());
    }

    [Fact]
    public void MonthsRespectLeapYearsAndWeeksStartOnMonday()
    {
        var march = ReadingPeriod.Current("Mês", new DateTime(2024, 3, 31));
        var february = march.Move(-1);
        Assert.Equal(new DateTime(2024, 2, 29), february.End);
        Assert.Equal(march, february.Move(1));
        var week = ReadingPeriod.Current("Semana", new DateTime(2025, 1, 5));
        Assert.Equal(new DateTime(2024, 12, 30), week.Start);
        Assert.Equal(week.Start.AddDays(-1), week.Move(-1).End);
    }

    [Fact]
    public void CustomPeriodIncludesLastEveningAndCountsOnlyAvailablePulse()
    {
        var date = new DateTime(2026, 11, 10);
        var period = new ReadingPeriod(date, date.AddDays(2));
        var items = new[] {
            M(150, 90, date.AddMinutes(-1)),
            M(120, 80, date) with { HeartRate = 61 },
            M(120, 80, date.AddHours(2)),
            M(120, 80, date.AddDays(3).AddSeconds(-1)) with { HeartRate = 70 },
            M(145, 85, date.AddDays(3))
        };
        var summary = PeriodSummary.Calculate(period.Select(items));
        Assert.Equal(3, summary.Count);
        Assert.Equal(2, summary.Days);
        Assert.Equal("66 bpm", summary.Pulse);
        Assert.Equal("—", PeriodSummary.Calculate(period.Move(-1).Select(items)).Pulse);
        Assert.Equal(date.AddDays(-3), period.Move(-1).Start);
        Assert.Equal(new PeriodSummary("—", "—", 0, 0), PeriodSummary.Calculate(Array.Empty<BloodPressureMeasurement>()));
    }
}
