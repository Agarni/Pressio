using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using Pressio.ViewModels;
using Pressio.Views;
using System.Threading.Tasks;

namespace Pressio;

public partial class App : Application
{
    /// <summary>ViewModel principal ativo (usado para navegação, ex.: botão voltar do Android).</summary>
    public static MainViewModel? Main { get; private set; }

    public App()
    {
        Name = "Pressio";
    }

    public static void ApplyAppearance(string appearance, string primaryColor)
    {
        if (Current is not App app) return;
        app.RequestedThemeVariant = appearance == "Escuro" ? ThemeVariant.Dark : ThemeVariant.Light;
        var (baseColor, hover, pressed) = primaryColor switch
        {
            "Azul" => ("#2775D8", "#4089E6", "#1B5EB2"),
            "Verde" => ("#16846F", "#239983", "#106A59"),
            "Roxo" => ("#7954C8", "#8D6ED7", "#5F3DA8"),
            "Coral" => ("#D65B54", "#E5726B", "#AF413C"),
            _ => ("#5B5BD6", "#6D6DE0", "#4848B3")
        };
        app.Resources["PressioPrimaryBrush"] = new SolidColorBrush(Color.Parse(baseColor));
        app.Resources["PressioPrimaryHoverBrush"] = new SolidColorBrush(Color.Parse(hover));
        app.Resources["PressioPrimaryPressedBrush"] = new SolidColorBrush(Color.Parse(pressed));
        var dark = appearance == "Escuro";
        var accent = Color.Parse(baseColor);
        static Color Mix(Color a, Color b, double amount) => Color.FromRgb(
            (byte)(a.R * (1 - amount) + b.R * amount),
            (byte)(a.G * (1 - amount) + b.G * amount),
            (byte)(a.B * (1 - amount) + b.B * amount));
        var surface = Color.Parse(dark ? "#222438" : "#FFFFFF");
        var hero = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new GradientStop(Mix(surface, accent, dark ? 0.24 : 0.10), 0),
                new GradientStop(surface, 0.58),
                new GradientStop(Mix(surface, accent, dark ? 0.36 : 0.20), 1)
            }
        };
        app.Resources["PressioActionBrush"] = new LinearGradientBrush
        {
            Opacity = 0.88,
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = new GradientStops
            {
                new GradientStop(Color.Parse(baseColor), 0),
                new GradientStop(Color.Parse(pressed), 1)
            }
        };
        app.Resources["PressioHeroBrush"] = hero;
        app.Resources["PressioNavigationSelectedBrush"] = new SolidColorBrush(Mix(surface, accent, dark ? 0.35 : 0.20));
        app.Resources["PressioGlassBrush"] = new SolidColorBrush(Mix(surface, accent, dark ? 0.20 : 0.09));

        app.Resources["PressioBackgroundBrush"] = new SolidColorBrush(Color.Parse(dark ? "#171827" : "#F7F7FC"));
        app.Resources["PressioSurfaceBrush"] = new SolidColorBrush(Color.Parse(dark ? "#222438" : "#FFFFFF"));
        app.Resources["PressioTextBrush"] = new SolidColorBrush(Color.Parse(dark ? "#F2F3FF" : "#242B4A"));
        app.Resources["PressioMutedBrush"] = new SolidColorBrush(Color.Parse(dark ? "#B7BAD2" : "#73799B"));
        app.Resources["PressioBorderBrush"] = new SolidColorBrush(Color.Parse(dark ? "#3A3D57" : "#E0E3F1"));
        app.Resources["PressioBannerBrush"] = new SolidColorBrush(Color.Parse(dark ? "#0F1020" : "#242B4A"));
        app.Resources["PressioBannerTextBrush"] = new SolidColorBrush(Color.Parse(dark ? "#D6D8F7" : "#D6D8F7"));
    }
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Main = new MainViewModel();
            desktop.MainWindow = new MainWindow
            {
                DataContext = Main
            };
            _ = SyncOnCloseAsync(desktop);
        }
        else if (ApplicationLifetime is IActivityApplicationLifetime singleViewFactoryApplicationLifetime)
        {
            Main = new MainViewModel(isMobileLayout: true);
            singleViewFactoryApplicationLifetime.MainViewFactory = () => new MainView { DataContext = Main };
        }
        else if (ApplicationLifetime is ISingleViewApplicationLifetime singleViewPlatform)
        {
            Main = new MainViewModel(isMobileLayout: true);
            singleViewPlatform.MainView = new MainView
            {
                DataContext = Main
            };
        }

        base.OnFrameworkInitializationCompleted();
    }

    // Sincroniza na nuvem ao fechar a janela (desktop) antes de o processo sair.
    private async Task SyncOnCloseAsync(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (desktop.MainWindow is not { } window) return;
        var syncing = false;
        window.Closing += async (_, e) =>
        {
            if (Main is null || syncing) return;
            syncing = true;
            e.Cancel = true;
            try { await Main.SyncNowFromHost(); }
            catch { }
            window.Close();
            syncing = false;
        };
        await Task.CompletedTask;
    }
}
