using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using Pressio.Models;
using Pressio.Services;
using ReactiveUI;
using Unit = ReactiveUI.Primitives.RxVoid;

namespace Pressio.ViewModels;

public partial class MainViewModel
{
    private readonly BackupService _backups = new(PressioDatabase.Path);
    private bool _backupBusy;

    private void RefreshBackups()
    {
        try
        {
            var versions = _backups.Versions();
            if (!Settings.Versions.SequenceEqual(versions))
            {
                var selected = Settings.SelectedVersion;
                Settings.Versions = versions;
                Settings.SelectedVersion = versions.FirstOrDefault(v => v == selected) ?? versions.FirstOrDefault();
            }
            Settings.BackupHistory = _backups.RecentHistory();
            var latest = Settings.Versions.FirstOrDefault(v => !v.BeforeRestore);
            Settings.BackupStatus = latest == null ? "Backup diário · aguardando dados"
                : $"Backup diário · {latest.Created:dd/MM/yyyy HH:mm}";
        }
        catch (Exception) { Settings.BackupStatus = "Não foi possível consultar as cópias locais."; }
    }

    public async Task RunDailyBackup()
    {
        if (_backupBusy || OperatingSystem.IsBrowser()) return;
        _backupBusy = true;
        try
        {
            await Task.Run(() => _backups.RunDaily(DateTime.UtcNow));
            RefreshBackups();
        }
        catch (Exception)
        {
            _backups.Record("Falha no backup diário");
            RefreshBackups();
            Settings.BackupStatus = "Falha no backup diário. Confira o espaço disponível.";
        }
        finally { _backupBusy = false; }
    }

    private async Task Backup()
    {
        if (_backupBusy) { Notify("Aguarde a operação de backup em andamento."); return; }
        _backupBusy = true;
        try
        {
            var file = await ExportFileInteraction.Handle(new ExportFileRequest($"pressio-backup-{DateTime.Now:yyyyMMdd-HHmmss}.db", ".db", "Backup", _settingsRepository.GetLastExportDirectory()));
            if (file == null) return;
            if (file.TryGetLocalPath() is { } path && Path.GetFullPath(path) == PressioDatabase.Path)
                throw new IOException("Escolha outro arquivo para a cópia.");
            var bytes = await Task.Run(_backups.Export);
            if (!await StorageWriter.Service.WriteAsync(file, bytes)) throw new IOException("Falha na gravação.");
            SaveExportDirectory(file);
            _backups.Record("Backup manual criado");
            Notify("Backup criado com sucesso.");
        }
        catch (Exception ex)
        {
            _backups.Record("Falha no backup manual");
            Notify("Não foi possível criar o backup: " + ex.Message);
        }
        finally { _backupBusy = false; RefreshBackups(); }
    }

    private Task Restore() => RestoreBackup(null);

    private async Task RestoreBackup(BackupVersion? version)
    {
        if (_backupBusy) { Notify("Aguarde a operação de backup em andamento."); return; }
        _backupBusy = true;
        string? temp = null;
        bool restored = false;
        try
        {
            var path = version?.Path;
            if (path == null)
            {
                var file = await OpenFileInteraction.Handle(Unit.Default);
                if (file == null) return;
                temp = path = Path.GetTempFileName();
                await using var input = await file.OpenReadAsync();
                await using var output = File.Create(path);
                await input.CopyToAsync(output);
            }
            await Task.Run(() => _backups.Verify(path));
            if (!await Dialog.ConfirmAsync("Restaurar backup?",
                $"A cópia de {version?.Label ?? "arquivo externo"} substituirá os dados de todos os usuários neste aparelho. Antes, o Pressio guardará uma cópia local. Entre novamente na conta para sincronizar e reative o envio ao Saúde se desejar.",
                "Restaurar", "Cancelar")) return;
            if (_syncInProgress) { Notify("Aguarde o fim da sincronização e tente novamente."); return; }
            var previous = _reminderRepository.GetAll();
            _backups.Restore(path);
            restored = true;
            _supabase.ClearSession();
            DisableHealthExport();
            _lastUploadedSnapshot = "";
            _cloudFailed = false;
            Settings.AuthPassword = "";
            this.RaisePropertyChanged(nameof(SyncButtonText));
            LoadAppSettings();
            RefreshDiagnostics();
            ReloadPatients();
            ReloadReminders();
            foreach (var reminder in previous) await Notifications.Service.CancelAsync(reminder.Id);
            RescheduleEnabledReminders();
            Notify("Backup restaurado. Confira os dados antes de voltar a sincronizar.");
        }
        catch (Exception ex)
        {
            if (restored)
            {
                Notify("Dados restaurados. Reabra o Pressio para atualizar a tela e os lembretes.");
                return;
            }
            _backups.Record("Falha na restauração");
            Notify("Não foi possível restaurar o backup: " + ex.Message);
        }
        finally
        {
            _backupBusy = false;
            if (temp != null)
                try { File.Delete(temp); } catch (IOException) { _backups.Record("Falha ao remover arquivo temporário"); }
            RefreshBackups();
        }
    }
}
