using System;
using System.Linq;
using Avalonia;
using Pressio.Models;
using Pressio.Services;
using Xunit;

namespace Pressio.Tests;

public class ChartLabelLayoutTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LabelsFitWithoutOverlapAndKeepEndpoints(bool mobile)
    {
        for (int count = 0; count <= 150; count++)
        {
            var readings = Enumerable.Range(0, count).Select(i => new BloodPressureMeasurement(
                129 + i % 10, 101 + i % 7, DateTime.UnixEpoch.AddHours(i), MedicationTiming.BeforeMedication)).ToArray();
            var upper = Enumerable.Range(0, count).Select(i =>
                new Point(count == 1 ? 250 : 5 + 490d * i / (count - 1), 38)).ToArray();
            var lower = upper.Select(p => new Point(p.X, 112)).ToArray();
            var labels = ChartLabelLayout.Build(readings, upper, lower, mobile);

            if (count == 0) { Assert.Empty(labels); continue; }
            Assert.InRange(labels.Count, Math.Min(count, 5), count);
            Assert.Equal(upper[0].X, labels[0].GuideEnd.X);
            Assert.Equal(upper[^1].X, labels[^1].GuideEnd.X);
            for (int i = 0; i < labels.Count; i++)
            {
                var label = labels[i];
                Assert.InRange(label.X, 0, ChartLabelLayout.Width - label.Width);
                Assert.InRange(label.Y, 0, ChartLabelLayout.Height - 24);
                Assert.Contains(label.GuideEnd, i % 2 == 0 ? upper : lower);
                if (i > 0) Assert.True(label.GuideEnd.X > labels[i - 1].GuideEnd.X);
                if (i > 1) Assert.True(labels[i - 2].X + labels[i - 2].Width < label.X);
            }
        }
    }
}
