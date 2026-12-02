namespace WebhookTester.App.Services;

/// <summary>
/// What the view models need from the window. Keeping it behind an interface means the
/// view models contain no window, dialog, or clipboard code.
/// </summary>
public interface IUiServices
{
    Task SetClipboardTextAsync(string text);

    /// <summary>Shows a save dialog and writes the file. Returns false when the user cancels.</summary>
    Task<bool> SaveTextFileAsync(string suggestedFileName, string content);

    Task<bool> ConfirmAsync(string message);

    void ShowAbout();

    /// <summary>Runs the action on the UI thread. Listener and tunnel events arrive on background threads.</summary>
    void Post(Action action);
}
