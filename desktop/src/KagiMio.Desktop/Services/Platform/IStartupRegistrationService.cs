namespace KagiMio.Desktop.Services.Platform;

public interface IStartupRegistrationService
{
    bool IsEnabled();

    string? GetRegisteredCommand();

    bool SetEnabled(bool enabled, string? executablePath = null);
}
