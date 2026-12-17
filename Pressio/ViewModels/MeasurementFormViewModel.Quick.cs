using System.Linq;
using System;
using System.Collections.Generic;
using Pressio.Models;
using Pressio.Services;
using ReactiveUI;
using Unit = ReactiveUI.Primitives.RxVoid;

namespace Pressio.ViewModels;

public sealed partial class MeasurementFormViewModel
{
    private BloodPressureMeasurement? _previous;
    private bool _series;
    private string _second = "", _third = "";
    private IReadOnlyList<string> _suggestions = Array.Empty<string>();
    public ReactiveCommand<Unit, Unit> RepeatCommand { get; private set; } = null!;
    public bool HasPrevious => _previous != null;
    public bool IsSeries
    {
        get => _series;
        set { this.RaiseAndSetIfChanged(ref _series, value); RefreshAverage(); }
    }
    public string SecondInput
    {
        get => _second;
        set { this.RaiseAndSetIfChanged(ref _second, value); RefreshAverage(); }
    }
    public string ThirdInput
    {
        get => _third;
        set { this.RaiseAndSetIfChanged(ref _third, value); RefreshAverage(); }
    }
    public string AveragePreview => IsSeries && MeasurementSeries.TryCalculate(BloodPressureInput, SecondInput, ThirdInput,
        out var average, out _, out _) ? $"Média · {BloodPressureMeasurement.Format(average!.Systolic, average.Diastolic)}" : "";
    public IReadOnlyList<string> Suggestions => _suggestions;
    public bool HasSuggestions => Suggestions.Count > 0;
    public string? SelectedSuggestion
    {
        get => null;
        set
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            if (!Notes.Split('\n').Contains(value))
                Notes = string.IsNullOrWhiteSpace(Notes) ? value : Notes.TrimEnd() + "\n" + value;
            this.RaisePropertyChanged(nameof(SelectedSuggestion));
        }
    }

    private void RefreshAverage()
    {
        MeasurementError = "";
        this.RaisePropertyChanged(nameof(AveragePreview));
    }

    public void PrepareQuickEntry(BloodPressureMeasurement? previous, IReadOnlyList<string> notes)
    {
        _previous = previous;
        _suggestions = notes;
        IsSeries = false;
        SecondInput = ThirdInput = "";
        this.RaisePropertyChanged(nameof(HasPrevious));
        this.RaisePropertyChanged(nameof(Suggestions));
        this.RaisePropertyChanged(nameof(HasSuggestions));
        this.RaisePropertyChanged(nameof(SelectedSuggestion));
    }

    public void RepeatPrevious()
    {
        if (_previous is not { } m || IsEditMode) return;
        var now = DateTime.Now;
        MeasurementDate = now.Date;
        MeasurementTime = now.TimeOfDay;
        BloodPressureInput = $"{m.Systolic}/{m.Diastolic}";
        MedicationTiming = m.MedicationTiming;
        SelectedMedicationName = m.MedicationName is { } name && MedicationNames.Contains(name) ? name : "—";
        SelectedArm = m.Arm switch { Arm.Right => "Direito", Arm.Left => "Esquerdo", _ => "Não informado" };
        SelectedPosition = m.Position switch { BodyPosition.Seated => "Sentado", BodyPosition.Lying => "Deitado", BodyPosition.Standing => "Em pé", _ => "Não informado" };
        AtRest = m.AtRest;
    }
}
