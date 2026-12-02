using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WebhookTester.Core.Listening;

namespace WebhookTester.App.ViewModels;

/// <summary>The fixed response sent to every webhook sender: a status code and an optional JSON body.</summary>
public partial class ResponseSettingsViewModel : ViewModelBase
{
    private readonly ResponseSettings _settings;

    public ResponseSettingsViewModel(ResponseSettings settings)
    {
        _settings = settings;
    }

    public IReadOnlyList<string> CommonCodes { get; } =
        ["200", "201", "202", "204", "400", "401", "403", "404", "500", "503"];

    [ObservableProperty]
    public partial string StatusCodeText { get; set; } = "200";

    /// <summary>Set while the box does not hold a usable code. The last valid code stays in force.</summary>
    [ObservableProperty]
    public partial string? StatusCodeError { get; set; }

    [ObservableProperty]
    public partial string Body { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsBodyExpanded { get; set; }

    [ObservableProperty]
    public partial string BodyHeader { get; set; } = "Response body (empty)";

    [ObservableProperty]
    public partial string? BodyWarning { get; set; }

    [ObservableProperty]
    public partial string? BodyNote { get; set; }

    [RelayCommand]
    private void UseCode(string code) => StatusCodeText = code;

    partial void OnStatusCodeTextChanged(string value)
    {
        var accepted = int.TryParse(value?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var code)
            && _settings.TrySetStatusCode(code);

        StatusCodeError = accepted
            ? null
            : $"Enter a number from {ResponseSettings.MinStatusCode} to {ResponseSettings.MaxStatusCode}. Still replying with {_settings.StatusCode}.";

        RefreshBodyHints();
    }

    partial void OnBodyChanged(string value)
    {
        _settings.SetBody(value);
        RefreshBodyHints();
    }

    private void RefreshBodyHints()
    {
        var body = Body ?? string.Empty;
        var code = _settings.StatusCode;

        BodyHeader = body.Length == 0 ? "Response body (empty)" : "Response body";
        BodyWarning = ResponseSettings.IsValidJson(body) ? null : "Not valid JSON. It will be sent exactly as typed.";
        BodyNote = body.Length > 0 && !ResponseSettings.BodyIsSent(code) ? $"No body is sent with status {code}." : null;
    }
}
