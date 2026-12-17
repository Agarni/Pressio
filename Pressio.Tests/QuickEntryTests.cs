using System;
using System.IO;
using Pressio.Models;
using Pressio.Services;
using Xunit;

namespace Pressio.Tests;

public class QuickEntryTests
{
    [Theory]
    [InlineData("13/8", "121x77", "", 126, 79)]
    [InlineData("130/80", "12 7", "125/75", 125, 75)]
    public void AverageAcceptsMixedFormatsAndRoundsOnce(string a, string b, string c, int sys, int dia)
    {
        Assert.True(MeasurementSeries.TryCalculate(a, b, c, out var pressure, out var note, out _));
        Assert.Equal(new ParsedBloodPressure(sys, dia), pressure);
        Assert.StartsWith(MeasurementSeries.Prefix + "130/80", note);
    }

    [Theory]
    [InlineData("", "120/80")]
    [InlineData("13/8", "x")]
    public void InvalidSeriesCannotSave(string second, string third)
    {
        Assert.False(MeasurementSeries.TryCalculate("11/7", second, third, out _, out var note, out var error));
        Assert.Null(note);
        Assert.NotEmpty(error!);
    }

    [Fact]
    public void DuplicateCheckAndSuggestionsArePerPatient()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var repo = new MeasurementRepository(Path.Combine(dir.FullName, "test.db"));
            var a = repo.AddPatient("Ana", null, null);
            var b = repo.AddPatient("Beto", null, null);
            var reading = new BloodPressureMeasurement(120, 80, DateTime.Now, MedicationTiming.NotInformed, "Rotina");
            var id = repo.Add(reading, a);
            Assert.False(repo.HasPossibleDuplicate(b, reading));
            Assert.False(repo.HasPossibleDuplicate(a, reading with { Id = id }));
            Assert.False(repo.HasPossibleDuplicate(a, reading with { Diastolic = 81 }));
            Assert.True(repo.HasPossibleDuplicate(a, reading with { MeasuredAt = reading.MeasuredAt.AddMinutes(2) }));
            Assert.False(repo.HasPossibleDuplicate(a, reading with { MeasuredAt = reading.MeasuredAt.AddSeconds(-121) }));
            repo.Delete(id);
            Assert.False(repo.HasPossibleDuplicate(a, reading));
            repo.Add(reading with { Notes = "Privado" }, b);
            repo.Add(reading with { Notes = MeasurementSeries.Prefix + "120/80 · 120/80\nRotina" }, a);
            repo.Add(reading, a);
            repo.Add(reading with { Notes = "Outra" }, a);
            Assert.Equal(new[] { "Rotina", "Outra" }, repo.FrequentNotes(a));
        }
        finally { dir.Delete(true); }
    }
}
