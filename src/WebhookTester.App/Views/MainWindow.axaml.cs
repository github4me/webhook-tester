using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using WebhookTester.App.Services;
using WebhookTester.App.ViewModels;

namespace WebhookTester.App.Views;

public partial class MainWindow : Window, IUiServices
{
    private static readonly FontFamily Monospace = new("Cascadia Mono, Consolas, Menlo, monospace");

    private IStorageFolder? _lastSaveFolder;

    public MainWindow()
    {
        InitializeComponent();
    }

    public async Task SetClipboardTextAsync(string text)
    {
        if (Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }

    public async Task<bool> SaveTextFileAsync(string suggestedFileName, string content)
    {
        // Documents the first time, then wherever the user last saved during this run.
        var startFolder = _lastSaveFolder
            ?? await StorageProvider.TryGetWellKnownFolderAsync(WellKnownFolder.Documents);

        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save requests",
            SuggestedFileName = suggestedFileName,
            SuggestedStartLocation = startFolder,
            DefaultExtension = "json",
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType("JSON") { Patterns = ["*.json"] }],
        });

        if (file is null)
        {
            return false;
        }

        try
        {
            await using var stream = await file.OpenWriteAsync();
            if (stream.CanSeek)
            {
                stream.SetLength(0);
            }

            await using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            await writer.WriteAsync(content);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await ShowDialogAsync($"The file could not be saved: {ex.Message}", "OK", cancelText: null);
            return false;
        }

        _lastSaveFolder = await file.GetParentAsync() ?? _lastSaveFolder;
        return true;
    }

    public Task<bool> ConfirmAsync(string message) => ShowDialogAsync(message, "Clear all", "Cancel");

    public void ShowAbout()
    {
        var appVersion = typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "unknown";

        var heading = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(0, 0, 0, 12),
            Children =
            {
                new TextBlock { Text = $"Webhook Tester {appVersion}", FontSize = 18, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = $"Includes cloudflared {MainWindowViewModel.CloudflaredVersion}" },
                new TextBlock
                {
                    Text = "Opens a Cloudflare quick tunnel to this computer and shows every request sent to it.",
                    TextWrapping = TextWrapping.Wrap,
                },
            },
        };
        DockPanel.SetDock(heading, Dock.Top);

        var notices = new ScrollViewer
        {
            Content = new SelectableTextBlock { Text = ReadNotices(), FontFamily = Monospace, FontSize = 12 },
        };

        var about = new Window
        {
            Title = "About Webhook Tester",
            Width = 700,
            Height = 540,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new DockPanel { Margin = new Thickness(20), Children = { heading, notices } },
        };

        _ = about.ShowDialog(this);
    }

    public void Post(Action action) => Dispatcher.UIThread.Post(action);

    private static string ReadNotices()
    {
        using var stream = AssetLoader.Open(new Uri("avares://WebhookTester/Assets/THIRD-PARTY-NOTICES.txt"));
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    /// <summary>A small modal message. Returns true only when the first button is chosen.</summary>
    private async Task<bool> ShowDialogAsync(string message, string okText, string? cancelText)
    {
        var dialog = new Window
        {
            Title = "Webhook Tester",
            SizeToContent = SizeToContent.WidthAndHeight,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
        };

        if (cancelText is not null)
        {
            var cancel = new Button { Content = cancelText, IsCancel = true, MinWidth = 88, HorizontalContentAlignment = HorizontalAlignment.Center };
            cancel.Click += (_, _) => dialog.Close(false);
            buttons.Children.Add(cancel);
        }

        var ok = new Button { Content = okText, IsDefault = true, MinWidth = 88, HorizontalContentAlignment = HorizontalAlignment.Center };
        ok.Click += (_, _) => dialog.Close(true);
        buttons.Children.Add(ok);

        dialog.Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 16,
            Children =
            {
                new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 440 },
                buttons,
            },
        };

        return await dialog.ShowDialog<bool>(this);
    }
}
