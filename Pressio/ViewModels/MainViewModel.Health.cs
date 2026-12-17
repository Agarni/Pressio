using System;
using System.Linq;
using System.Threading.Tasks;
using Pressio.Services;
using ReactiveUI;
using Unit = ReactiveUI.Primitives.RxVoid;

namespace Pressio.ViewModels;

public partial class MainViewModel
{
    private HealthExportCoordinator? _health;
    private bool _healthPending, _cloudFailed;
    public string SyncButtonText => _cloudFailed ? "Tentar novamente" : "Sincronizar";
    public string CloudStatus => _syncInProgress ? "Sincronizando…" : !_supabase.IsAuthenticated
        ? "Nuvem desconectada" : _cloudFailed ? "Falha na sincronização" : "Nuvem conectada";
    public ReactiveCommand<Unit, Unit> RetrySyncCommand { get; private set; } = null!;
    public bool CanRetryHealth => _healthPending && _health?.PatientSyncId != null;
    public ReactiveCommand<Unit, Unit> RetryHealthCommand { get; private set; } = null!;
    private string _healthStatus = string.Empty;
    public string HealthStatus { get => _healthStatus; private set => this.RaiseAndSetIfChanged(ref _healthStatus, value); }
    public string HealthAction => _health?.PatientSyncId == null ? "Ativar envio automático" : "Desativar envio automático";
    public ReactiveCommand<Unit, Unit> ToggleHealthCommand { get; private set; } = null!;

    private void InitializeHealthExport()
    {
        RetrySyncCommand = ReactiveCommand.Create(SyncNow);
        RetryHealthCommand = ReactiveCommand.Create(RetryHealthExport);
        ToggleHealthCommand = ReactiveCommand.CreateFromTask(ToggleHealthAsync);
        if (IsHealthExportAvailable)
            _health = new HealthExportCoordinator(_measurementRepository, HealthExport.Service);
    }

    private void RefreshHealthStatus()
    {
        if (_health == null) return;
        var id = _health.PatientSyncId;
        var localId = id == null ? null : _measurementRepository.GetPatientIdBySyncId(id);
        var patient = Patients.FirstOrDefault(p => p.Id == localId);
        if (id != null && patient == null) { _health.Configure(null); _healthPending = false; }
        var profile = _health.PatientSyncId ?? (SelectedPatient is { } selected ? _measurementRepository.GetPatientSyncId(selected.Id) : null);
        var last = profile == null ? null : _health.LastExport(profile);
        var lastText = last?.ToString("dd/MM/yyyy HH:mm") ?? "sem registro";
        this.RaisePropertyChanged(nameof(CanRetryHealth));
        int pending = _health.PendingCount;
        string queue = pending switch { 0 => "em dia", 1 => "1 pendente", _ => $"{pending} pendentes" };
        HealthStatus = (patient == null
            ? "Envio automático desativado."
            : $"Automático · {patient.Name} · {queue}") +
            $"\nÚltima exportação · {lastText}" +
            (CanRetryHealth ? "\nFalha no envio. Confira as permissões do Saúde." : "");
        this.RaisePropertyChanged(nameof(HealthAction));
    }

    private void DisableHealthExport()
    {
        _health?.Configure(null);
        _healthPending = false;
        RefreshHealthStatus();
    }

    private async Task ToggleHealthAsync()
    {
        if (_health == null) return;
        if (_health.PatientSyncId != null) { DisableHealthExport(); return; }
        if (SelectedPatient is not { } patient || _measurementRepository.GetPatientSyncId(patient.Id) is not { } id)
        {
            Notify("Selecione seu usuário antes de ativar o envio.", "App Saúde");
            return;
        }
        if (!await Dialog.ConfirmAsync("Ativar envio para o Saúde?",
            $"Confirme que {patient.Name} é você. Este iPhone enviará somente as aferições novas ou editadas desse usuário, incluindo a frequência cardíaca quando informada. As alterações do computador serão enviadas após a sincronização, mesmo com outro usuário selecionado. Exclusões não serão replicadas.",
            "Ativar", "Cancelar")) return;
        try
        {
            if (!await HealthExport.Service.RequestAuthorizationAsync()) { ShowHealthError(); return; }
            if (_measurementRepository.GetPatientSyncId(patient.Id) != id) return;
            _health.Configure(id);
            _healthPending = false;
            RefreshHealthStatus();
        }
        catch (Exception) { ShowHealthError(); }
    }

    public void RetryHealthExport()
    {
        if (_health?.PatientSyncId != null) _ = SendPendingHealthAsync(_health);
    }

    private async Task SendPendingHealthAsync(HealthExportCoordinator health)
    {
        try { _healthPending = await health.SendPendingAsync() < 0; }
        catch (Exception) { _healthPending = true; }
        RefreshHealthStatus();
    }

    private async Task SendToHealth()
    {
        if (_health == null) return;
        if (SelectedPatient is not { } patient || Measurements.Count == 0)
        {
            Notify("Não há medições para enviar.");
            return;
        }
        var id = _measurementRepository.GetPatientSyncId(patient.Id);
        if (id == null) return;
        var ids = Measurements.Select(m => m.Id).ToHashSet();
        try
        {
            if (!await HealthExport.Service.RequestAuthorizationAsync()) { ShowHealthError(); return; }
            var count = await _health.SendManualAsync(id, ids);
            if (count < 0) { ShowHealthError(); return; }
            RefreshHealthStatus();
            Notify(count == 0 ? "Todas as aferições selecionadas já foram processadas."
                : $"Envio de {patient.Name} concluído. Aferições verificadas: {count}.", "App Saúde");
            RetryHealthExport();
        }
        catch (Exception) { ShowHealthError(); }
    }

    private void ShowHealthError()
    {
        var missing = HealthExport.Service.LastError?.Contains("entitlement", StringComparison.OrdinalIgnoreCase) == true;
        Notify(missing
            ? "O HealthKit está ausente da assinatura. Reimporte o IPA assinado pelo AltStore."
            : "Não foi possível concluir o envio. Verifique as permissões de pressão arterial e frequência cardíaca para o Pressio no Saúde.", "App Saúde");
    }
}
