using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Pressio.Models;
using Pressio.Services;
using ReactiveUI;
using Unit = ReactiveUI.Primitives.RxVoid;

namespace Pressio.ViewModels;

public partial class MainViewModel
{
    private bool _analysisOpen, _showMeans = true, _showPulse;
    private bool _showEvolution = true;
    public bool ShowEvolution
    {
        get => _showEvolution;
        private set
        {
            if (_showEvolution == value) return;
            this.RaiseAndSetIfChanged(ref _showEvolution, value);
            this.RaisePropertyChanged(nameof(ShowRecords));
        }
    }
    public bool ShowRecords => !ShowEvolution;
    public ReactiveCommand<string, Unit> SelectHomeTabCommand { get; private set; } = null!;

    private ReadingPeriod _period;
    private DateTime? _from, _until;
    private string _mode = "", _rangeError = "";
    public bool AnalysisOpen { get => _analysisOpen; private set => this.RaiseAndSetIfChanged(ref _analysisOpen, value); }
    public bool ShowMeans { get => _showMeans; set => this.RaiseAndSetIfChanged(ref _showMeans, value); }
    public bool ShowPulse { get => _showPulse; set => this.RaiseAndSetIfChanged(ref _showPulse, value); }
    public DateTime? AnalysisFrom { get => _from; set => this.RaiseAndSetIfChanged(ref _from, value); }
    public DateTime? AnalysisUntil { get => _until; set => this.RaiseAndSetIfChanged(ref _until, value); }
    public string RangeError { get => _rangeError; private set => this.RaiseAndSetIfChanged(ref _rangeError, value); }
    public string AnalysisMode { get => _mode; private set => this.RaiseAndSetIfChanged(ref _mode, value); }
    public bool CustomAnalysis => AnalysisMode == "Intervalo";
    public string PeriodLabel => _period.Label;
    public bool PeriodInProgress => _period.End > DateTime.Today;
    public string PreviousLabel => _period.Start.Year < 2 ? "" : $"Anterior · {_period.Move(-1).Label}";
    public bool CanAdvance => AnalysisOpen && _period.End < DateTime.Today &&
        (AnalysisMode is "Mês" or "Semana" || _period.Move(1).End <= DateTime.Today);
    public PeriodSummary CurrentSummary { get; private set; } = new("—", "—", 0, 0);
    public PeriodSummary PreviousSummary { get; private set; } = new("—", "—", 0, 0);
    public Geometry MeanLines { get; private set; } = new StreamGeometry();
    public Geometry PulsePlot { get; private set; } = new StreamGeometry();
    public bool HasPulsePlot { get; private set; }
    public string PulseCaption { get; private set; } = "";
    public ReactiveCommand<string, Unit> AnalysisCommand { get; private set; } = null!;

    private IReadOnlyList<BloodPressureMeasurement> FilteredHistory(string period) =>
        SelectedPatient == null ? Array.Empty<BloodPressureMeasurement>() :
        MeasurementFilter.Apply(_measurementRepository.GetRecent(SelectedPatient.Id, -1),
            period, FilterMedication, FilterTimeOfDay, FilterSearch, DateTime.Today);

    private void ChangeAnalysis(string action)
    {
        RangeError = "";
        if (action == "Fechar")
        {
            AnalysisOpen = false;
            RefreshDashboard();
            return;
        }
        if (action == "Abrir")
        {
            AnalysisOpen = true;
            AnalysisMode = ChartPeriod;
            _period = ReadingPeriod.Current(ChartPeriod, DateTime.Today);
        }
        else if (action == "Aplicar")
        {
            if (AnalysisFrom is not { } start || AnalysisUntil is not { } end ||
                start.Date > end.Date || end.Date > DateTime.Today || start.Year < 1900)
            {
                RangeError = "Escolha datas de 1900 até hoje, com início igual ou anterior ao fim.";
                return;
            }
            _period = new(start.Date, end.Date);
        }
        else if (action is "Anterior" or "Próximo")
        {
            if (action == "Próximo" && !CanAdvance) return;
            var shifted = _period.Move(action == "Anterior" ? -1 : 1);
            if (shifted.Start.Year < 1900) return;
            _period = shifted;
        }
        else
        {
            AnalysisMode = action;
            if (!CustomAnalysis) _period = ReadingPeriod.Current(action, DateTime.Today);
        }
        AnalysisFrom = _period.Start;
        AnalysisUntil = _period.End > DateTime.Today ? DateTime.Today : _period.End;
        this.RaisePropertyChanged(nameof(CustomAnalysis));
        this.RaisePropertyChanged(nameof(PeriodLabel));
        this.RaisePropertyChanged(nameof(PeriodInProgress));
        this.RaisePropertyChanged(nameof(PreviousLabel));
        this.RaisePropertyChanged(nameof(CanAdvance));
        RefreshDashboard();
    }

    private List<BloodPressureMeasurement> Analyze()
    {
        var history = FilteredHistory("").Where(m => m.MeasuredAt.Date <= DateTime.Today).ToList();
        var current = _period.Select(history);
        CurrentSummary = PeriodSummary.Calculate(current);
        PreviousSummary = PeriodSummary.Calculate(_period.Move(-1).Select(history));
        this.RaisePropertyChanged(nameof(CurrentSummary));
        this.RaisePropertyChanged(nameof(PreviousSummary));
        var values = current.Where(m => m.HeartRate.HasValue).Select(m => m.HeartRate!.Value).ToList();
        PulseCaption = values.Count == 0 ? "Sem frequência cardíaca registrada."
            : $"Frequência cardíaca · {values.Min()} a {values.Max()} bpm";
        var plot = new StreamGeometry();
        if (values.Count > 0)
        {
            int low = values.Min(), high = values.Max();
            using var pen = plot.Open();
            for (int i = 0; i < values.Count; i++)
            {
                var point = new Point(values.Count == 1 ? 250 : 5 + i * 490d / (values.Count - 1),
                    high == low ? 45 : 80 - (values[i] - low) * 70d / (high - low));
                if (i == 0) pen.BeginFigure(point, false);
                pen.LineTo(point);
            }
        }
        PulsePlot = plot;
        HasPulsePlot = values.Count > 1;
        this.RaisePropertyChanged(nameof(HasPulsePlot));
        this.RaisePropertyChanged(nameof(PulsePlot));
        this.RaisePropertyChanged(nameof(PulseCaption));
        return current;
    }
}
