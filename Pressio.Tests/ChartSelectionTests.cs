using System;
using System.Linq;
using Avalonia;
using Pressio.Models;
using Pressio.Services;
using Xunit;

namespace Pressio.Tests;

public class ChartSelectionTests
{
    private static ChartReading Reading(int index) => new(
        new BloodPressureMeasurement(120, 80, DateTime.UnixEpoch.AddHours(index), MedicationTiming.BeforeMedication),
        new Point(5 + index * 4.9, 38), new Point(5 + index * 4.9, 112));

    [Fact]
    public void BothCurvesIdentifyTheSameReadingEvenWithRepeatedValues()
    {
        var readings = Enumerable.Range(0, 101).Select(Reading).ToArray();
        for (int i = 0; i < readings.Length; i++)
        {
            Assert.Equal(i, ChartSelection.FindNearest(readings[i].Systolic + new Vector(1, 3), readings, []));
            Assert.Equal(i, ChartSelection.FindNearest(readings[i].Diastolic + new Vector(-1, -4), readings, []));
        }
    }

    [Fact]
    public void DisplacedLabelSelectsItsOwnPoint()
    {
        var readings = Enumerable.Range(0, 101).Select(Reading).ToArray();
        var labels = ChartLabelLayout.Build(readings.Select(x => x.Measurement).ToArray(),
            readings.Select(x => x.Systolic).ToArray(), readings.Select(x => x.Diastolic).ToArray(), true);
        Assert.Equal(0, ChartSelection.FindNearest(new Point(54, 12), readings, labels));
        Assert.Equal(100, ChartSelection.FindNearest(new Point(446, labels[^1].Y + 12), readings, labels));
    }

    [Fact]
    public void EmptyChartOrDistantTapClearsSelection()
    {
        Assert.Equal(-1, ChartSelection.FindNearest(new Point(5, 38), [], []));
        Assert.Equal(-1, ChartSelection.FindNearest(new Point(400, 38), [Reading(0)], []));
    }
}
