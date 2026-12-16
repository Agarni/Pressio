using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Pressio.ViewModels;
using Pressio.Views;

namespace Pressio;

// Referências diretas mantêm os construtores das telas durante o trimming.
public class ViewLocator : IDataTemplate
{
    public Control? Build(object? param) => param switch
    {
        MainViewModel => new MainView(),
        MeasurementFormViewModel => new MeasurementFormView(),
        PatientFormViewModel => new PatientFormView(),
        ProfileListViewModel => new ProfileListView(),
        ReminderFormViewModel => new ReminderFormView(),
        SettingsViewModel => new SettingsView(),
        null => null,
        _ => new TextBlock { Text = $"Tela não encontrada para {param.GetType().Name}" }
    };

    public bool Match(object? data) => data is ViewModelBase;
}
