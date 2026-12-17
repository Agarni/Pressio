using System;
using System.Collections.Generic;
using Unit = ReactiveUI.Primitives.RxVoid;
using ReactiveUI;
using Pressio.Services;

namespace Pressio.ViewModels;

public sealed class SettingsViewModel : ViewModelBase
{
    public SettingsViewModel()
    {
        ApplyCommand = ReactiveCommand.Create(() => ApplyRequested?.Invoke());
        CancelCommand = ReactiveCommand.Create(() => CancelRequested?.Invoke());
        BackupCommand = ReactiveCommand.Create(() => BackupRequested?.Invoke());
        RestoreVersionCommand = ReactiveCommand.Create(() =>
        {
            if (SelectedVersion != null) RestoreVersionRequested?.Invoke(SelectedVersion);
        });
        RestoreCommand = ReactiveCommand.Create(() => RestoreRequested?.Invoke());
        SelectPrimaryColorCommand = ReactiveCommand.Create<string>(color => SelectedPrimaryColor = color);
        ChooseDirectoryCommand = ReactiveCommand.Create(() => ChooseDirectoryRequested?.Invoke());
        SaveSupabaseCommand = ReactiveCommand.Create(() => SaveSupabaseRequested?.Invoke());
        SignInCommand = ReactiveCommand.Create(() => SignInRequested?.Invoke());
        SignUpCommand = ReactiveCommand.Create(() => SignUpRequested?.Invoke());
        SignOutCommand = ReactiveCommand.Create(() => SignOutRequested?.Invoke());
        SyncNowCommand = ReactiveCommand.Create(() => SyncRequested?.Invoke());
        ForgotPasswordCommand = ReactiveCommand.Create(() => ForgotPasswordRequested?.Invoke());
    }

    public event Action<BackupVersion>? RestoreVersionRequested;
    public ReactiveCommand<Unit, Unit> RestoreVersionCommand { get; }
    private string _backupStatus = "", _backupHistory = "";
    private IReadOnlyList<BackupVersion> _versions = Array.Empty<BackupVersion>();
    private BackupVersion? _selectedVersion;
    public string BackupStatus { get => _backupStatus; set => this.RaiseAndSetIfChanged(ref _backupStatus, value); }
    public string BackupHistory { get => _backupHistory; set => this.RaiseAndSetIfChanged(ref _backupHistory, value); }
    public IReadOnlyList<BackupVersion> Versions { get => _versions; set => this.RaiseAndSetIfChanged(ref _versions, value); }
    public BackupVersion? SelectedVersion { get => _selectedVersion; set => this.RaiseAndSetIfChanged(ref _selectedVersion, value); }
    public event Action? ApplyRequested;
    public event Action? CancelRequested;
    public event Action? BackupRequested;
    public event Action? RestoreRequested;
    public event Action? ChooseDirectoryRequested;
    public event Action? SaveSupabaseRequested;
    public event Action? SignInRequested;
    public event Action? SignUpRequested;
    public event Action? SignOutRequested;
    public event Action? SyncRequested;
    public event Action? ForgotPasswordRequested;

    public ReactiveCommand<Unit, Unit> ApplyCommand { get; }
    public ReactiveCommand<Unit, Unit> CancelCommand { get; }
    public ReactiveCommand<Unit, Unit> BackupCommand { get; }
    public ReactiveCommand<Unit, Unit> RestoreCommand { get; }
    public ReactiveCommand<string, Unit> SelectPrimaryColorCommand { get; }
    public ReactiveCommand<Unit, Unit> ChooseDirectoryCommand { get; }
    public ReactiveCommand<Unit, Unit> SaveSupabaseCommand { get; }
    public ReactiveCommand<Unit, Unit> SignInCommand { get; }
    public ReactiveCommand<Unit, Unit> SignUpCommand { get; }
    public ReactiveCommand<Unit, Unit> SignOutCommand { get; }
    public ReactiveCommand<Unit, Unit> SyncNowCommand { get; }
    public ReactiveCommand<Unit, Unit> ForgotPasswordCommand { get; }

    public IReadOnlyList<string> AppearanceOptions { get; } = new[] { "Claro", "Escuro" };
    public IReadOnlyList<string> PrimaryColorOptions { get; } = new[] { "Índigo", "Azul", "Verde", "Roxo", "Coral" };
    public IReadOnlyList<string> MeasurementDisplayFormatOptions { get; } = new[] { "13/8", "130/80" };

    private string _selectedAppearance = "Claro";
    public string SelectedAppearance { get => _selectedAppearance; set => this.RaiseAndSetIfChanged(ref _selectedAppearance, value); }

    private string _selectedPrimaryColor = "Índigo";
    public string SelectedPrimaryColor { get => _selectedPrimaryColor; set => this.RaiseAndSetIfChanged(ref _selectedPrimaryColor, value); }

    private string _selectedDisplayFormat = "13/8";
    public string SelectedDisplayFormat { get => _selectedDisplayFormat; set => this.RaiseAndSetIfChanged(ref _selectedDisplayFormat, value); }

    private string _syncDirectory = string.Empty;
    public string SyncDirectory { get => _syncDirectory; set => this.RaiseAndSetIfChanged(ref _syncDirectory, value); }

    private string _supabaseUrl = string.Empty;
    public string SupabaseUrl { get => _supabaseUrl; set => this.RaiseAndSetIfChanged(ref _supabaseUrl, value); }

    private string _supabaseAnonKey = string.Empty;
    public string SupabaseAnonKey { get => _supabaseAnonKey; set => this.RaiseAndSetIfChanged(ref _supabaseAnonKey, value); }

    private string _authEmail = string.Empty;
    public string AuthEmail { get => _authEmail; set => this.RaiseAndSetIfChanged(ref _authEmail, value); }

    private string _authPassword = string.Empty;
    public string AuthPassword { get => _authPassword; set => this.RaiseAndSetIfChanged(ref _authPassword, value); }

    private bool _isAuthenticated;
    public bool IsAuthenticated { get => _isAuthenticated; set => this.RaiseAndSetIfChanged(ref _isAuthenticated, value); }

    private string _authUserEmail = string.Empty;
    public string AuthUserEmail { get => _authUserEmail; set => this.RaiseAndSetIfChanged(ref _authUserEmail, value); }
}
