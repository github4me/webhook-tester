using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using WebhookTester.App.ViewModels;
using WebhookTester.App.Views;

namespace WebhookTester.App;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            var viewModel = new MainWindowViewModel(window);
            window.DataContext = viewModel;

            // Start listening and open the tunnel as soon as the window is on screen.
            window.Opened += async (_, _) => await viewModel.InitializeAsync();

            // Hold the first close request until cloudflared and the listener have stopped,
            // then close for real. cloudflared must not outlive the app.
            var shuttingDown = false;
            window.Closing += async (_, e) =>
            {
                if (shuttingDown)
                {
                    return;
                }

                shuttingDown = true;
                e.Cancel = true;
                window.IsEnabled = false;

                try
                {
                    await viewModel.ShutdownAsync();
                }
                finally
                {
                    window.Close();
                }
            };

            desktop.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }
}