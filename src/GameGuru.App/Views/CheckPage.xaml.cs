using GameGuru.App.Controls;
using GameGuru.App.Services;
using GameGuru.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GameGuru.App.Views;

public sealed partial class CheckPage : Page
{
    private static List<Finding>? _last;

    public CheckPage()
    {
        InitializeComponent();
        if (_last is not null) Look.RenderFindings(Results, _last, compact: false);
        Loaded += async (_, _) => { if (_last is null) await RunAsync(); };
    }

    private async void OnRun(object sender, RoutedEventArgs e) => await RunAsync();

    private async Task RunAsync()
    {
        Busy.Visibility = Visibility.Visible;
        try
        {
            var settings = App.Current.Engine.Settings;
            _last = await Task.Run(() => SystemChecks.Run(settings, Engine.IsAdmin));
            Look.RenderFindings(Results, _last, compact: false);
        }
        finally { Busy.Visibility = Visibility.Collapsed; }
    }
}
