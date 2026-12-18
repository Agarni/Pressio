using System;
using System.IO;
using System.Linq;
using Unit = ReactiveUI.Primitives.RxVoid;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Pressio.Services;
using Pressio.ViewModels;

namespace Pressio.Views;

public partial class MainView : UserControl
{
    private bool _interactionsRegistered;
    private bool _isMobile;
    private IStorageFolder? _syncFolder;
    private IStorageFile? _lastExportFile;

    // Gestos (mobile): swipe da borda esquerda = voltar; toque na barra de status = rolar ao topo.
    private Point _gestureStart;
    private DateTime? _gestureDownAt;
    private bool _swipeArmed;
    private bool _tapTopArmed;

    public MainView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        DesktopHomeScroll.SizeChanged += (_, e) => UpdateDesktopHomeLayout(e.NewSize.Width);
    }

    private void UpdateDesktopHomeLayout(double width)
    {
        if (width <= 0) return;
        var compact = width < 900;
        DesktopHomeGrid.ColumnDefinitions = compact ? new ColumnDefinitions("*") : new ColumnDefinitions("320,*");
        DesktopHomeGrid.RowDefinitions = compact ? new RowDefinitions("Auto,Auto") : new RowDefinitions("Auto");
        Grid.SetColumn(DesktopHomeContent, compact ? 0 : 1);
        Grid.SetRow(DesktopHomeContent, compact ? 1 : 0);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // No mobile a raiz é edge-to-edge (AutoSafeAreaPadding=False); aplicamos o inset
        // do sistema como padding para o conteúdo ficar abaixo da barra de status/notch,
        // enquanto o fundo (Root) ocupa a tela inteira.
        Dispatcher.UIThread.Post(ApplySafeAreaPadding, DispatcherPriority.Loaded);
    }

    private void OnChartTapped(object? sender, TappedEventArgs e)
    {
        if (sender is not Control chart || DataContext is not MainViewModel vm) return;
        vm.SelectChartPoint(e.GetPosition(chart));
        e.Handled = true;
    }

    private void OnPreviousReading(object? sender, RoutedEventArgs e) =>
        (DataContext as MainViewModel)?.MoveChartSelection(-1);

    private void OnNextReading(object? sender, RoutedEventArgs e) =>
        (DataContext as MainViewModel)?.MoveChartSelection(1);

    private void OnCloseReading(object? sender, RoutedEventArgs e) =>
        (DataContext as MainViewModel)?.ClearChartSelection();

    private void ApplySafeAreaPadding()
    {
        var top = TopLevel.GetTopLevel(this)?.InsetsManager?.SafeAreaPadding.Top ?? 0;
        Root.Padding = new Thickness(0, top, 0, 0);
        var bottom = TopLevel.GetTopLevel(this)?.InsetsManager?.SafeAreaPadding.Bottom ?? 0;
        MobileHomeScroll.Padding = new Thickness(0, 0, 0, bottom);

    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_interactionsRegistered || DataContext is not MainViewModel vm) return;
        _interactionsRegistered = true;
        _isMobile = vm.IsMobileLayout;
        if (_isMobile)
        {
            AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Bubble, handledEventsToo: true);
            AddHandler(PointerReleasedEvent, OnPointerReleased, RoutingStrategies.Bubble, handledEventsToo: true);
        }

        vm.ExportFileInteraction.RegisterHandler(async ctx =>
        {
            var provider = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (provider is null) { ctx.SetOutput(null); return; }

            IStorageFolder? start = null;
            if (!string.IsNullOrWhiteSpace(ctx.Input.StartDirectory))
                start = await provider.TryGetFolderFromPathAsync(ctx.Input.StartDirectory);

            var file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                SuggestedFileName = ctx.Input.FileName,
                DefaultExtension = ctx.Input.Extension,
                SuggestedStartLocation = start,
                FileTypeChoices = new[]
                {
                    new FilePickerFileType(ctx.Input.Kind) { Patterns = new[] { $"*{ctx.Input.Extension}" } }
                }
            });
            _lastExportFile = file;
            ctx.SetOutput(file);
        });

        vm.OpenExportInteraction.RegisterHandler(async ctx =>
        {
            var topLevel = TopLevel.GetTopLevel(this);
            var launcher = topLevel?.Launcher;
            try
            {
                // Primeiro tenta o launcher nativo (desktop/Android); no iOS ele não abre
                // arquivos, então cai no preview nativo (QLPreviewController).
                var item = _lastExportFile;
                if (item is null && topLevel?.StorageProvider is { } provider && !string.IsNullOrWhiteSpace(ctx.Input))
                    item = await provider.TryGetFileFromPathAsync(ctx.Input);
                if (item is not null && launcher is not null)
                {
                    if (await launcher.LaunchFileAsync(item)) { ctx.SetOutput(true); return; }
                    if (await launcher.LaunchUriAsync(item.Path)) { ctx.SetOutput(true); return; }
                }

                var path = item?.TryGetLocalPath() ?? item?.Path?.LocalPath ?? ctx.Input;
                ctx.SetOutput(await FilePreview.Service.PreviewAsync(path));
            }
            catch
            {
                try { ctx.SetOutput(await FilePreview.Service.PreviewAsync(ctx.Input)); }
                catch { ctx.SetOutput(false); }
            }
        });

        vm.OpenFileInteraction.RegisterHandler(async ctx =>
        {
            var provider = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (provider is null) { ctx.SetOutput(null); return; }
            var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Selecione o arquivo de backup (.db)",
                AllowMultiple = false,
                FileTypeFilter = new[] { new FilePickerFileType("Backup") { Patterns = new[] { "*.db" } } }
            });
            ctx.SetOutput(files.Count > 0 ? files[0] : null);
        });

        vm.FolderPickerInteraction.RegisterHandler(async ctx =>
        {
            var provider = TopLevel.GetTopLevel(this)?.StorageProvider;
            if (provider is null) { ctx.SetOutput(null); return; }
            try
            {
                var folders = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions
                {
                    Title = "Escolha a pasta de sincronização (OneDrive / Google Drive / iCloud)",
                    AllowMultiple = false
                });
                _syncFolder = folders.Count > 0 ? folders[0] : null;
                // Para pastas "cloud" (ex.: iCloud), TryGetLocalPath pode retornar null;
                // usamos o local path da URI como fallback.
                var path = _syncFolder is not null
                    ? _syncFolder.TryGetLocalPath() ?? _syncFolder.Path.LocalPath
                    : null;
                ctx.SetOutput(path);
            }
            catch
            {
                _syncFolder = null;
                ctx.SetOutput(null);
            }
        });

        vm.SyncNowInteraction.RegisterHandler(async ctx =>
        {
            var provider = TopLevel.GetTopLevel(this)?.StorageProvider;
            var folder = _syncFolder;
            // Recomposição no desktop (pasta persistida entre aberturas).
            if (folder is null && !string.IsNullOrWhiteSpace(vm.Settings.SyncDirectory) && provider is not null)
                folder = await provider.TryGetFolderFromPathAsync(vm.Settings.SyncDirectory);
            if (folder is null) { vm.SetSyncError("Escolha primeiro a pasta de sincronização."); ctx.SetOutput(Unit.Default); return; }

            try
            {
                var file = await folder.GetFileAsync("pressio-sync.json");
                string? remoteJson = null;
                if (file is not null)
                {
                    await using var read = await file.OpenReadAsync();
                    using var reader = new StreamReader(read);
                    remoteJson = await reader.ReadToEndAsync();
                }

                var mergedJson = vm.ApplyRemoteSync(remoteJson);

                // Reescreve o arquivo (vazio primeiro para sobrescrever por completo).
                var outFile = file ?? await folder.CreateFileAsync("pressio-sync.json");
                await using var write = await outFile!.OpenWriteAsync();
                write.SetLength(0);
                using var writer = new StreamWriter(write);
                await writer.WriteAsync(mergedJson);
            }
            catch (Exception ex)
            {
                vm.SetSyncError("Falha ao sincronizar: " + ex.Message);
            }
            ctx.SetOutput(Unit.Default);
        });
    }

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_isMobile) return;
        var pos = e.GetPosition(this);
        _gestureStart = pos;
        _gestureDownAt = DateTime.UtcNow;
        // Swipe de voltar: começa perto da borda esquerda.
        _swipeArmed = pos.X <= Math.Max(24, Bounds.Width * 0.12);
        // Toque para rolar ao topo: na faixa da barra de status / topo.
        var topStrip = Root.Padding.Top > 0 ? Root.Padding.Top : 24;
        _tapTopArmed = pos.Y <= topStrip;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_isMobile) return;
        var pos = e.GetPosition(this);
        var dx = pos.X - _gestureStart.X;
        var dy = Math.Abs(pos.Y - _gestureStart.Y);
        var elapsed = DateTime.UtcNow - (_gestureDownAt ?? DateTime.UtcNow);

        // Swipe da esquerda para a direita -> voltar.
        if (_swipeArmed && dx > 70 && dy < dx * 0.6 && DataContext is MainViewModel vm)
        {
            if (vm.HandleBack()) e.Handled = true;
        }
        // Toque curto e sem mover na faixa do topo -> rolar ao topo.
        else if (_tapTopArmed && elapsed < TimeSpan.FromMilliseconds(400) && Math.Abs(dx) < 12 && dy < 12)
        {
            ScrollToTop();
            e.Handled = true;
        }

        _swipeArmed = false;
        _tapTopArmed = false;
    }

    private void ScrollToTop()
    {
        foreach (var scroll in this.GetVisualDescendants().OfType<ScrollViewer>())
            scroll.Offset = default;
    }
}
