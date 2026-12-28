using System.Runtime.InteropServices;
using System.Text;

namespace KagiMio.Desktop.Services.Platform;

public sealed class WindowsStartupRegistrationService : IStartupRegistrationService
{
    public const string DefaultRunSubKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string DefaultValueName = "KagiMio";
    public const string BackgroundArgument = "--background";

    private static readonly nint HkeyCurrentUser = unchecked((nint)0x80000001);
    private const uint KeyQueryValue = 0x0001;
    private const uint KeySetValue = 0x0002;
    private const uint RegSz = 1;
    private const int ErrorSuccess = 0;
    private const int ErrorFileNotFound = 2;

    private readonly string _registrySubKey;
    private readonly string _valueName;

    public WindowsStartupRegistrationService(
        string? registrySubKey = null,
        string? valueName = null)
    {
        _registrySubKey = string.IsNullOrWhiteSpace(registrySubKey) ? DefaultRunSubKey : registrySubKey.Trim();
        _valueName = string.IsNullOrWhiteSpace(valueName) ? DefaultValueName : valueName.Trim();
    }

    public static string FormatStartupCommand(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            throw new ArgumentException("Executable path must not be empty.", nameof(executablePath));
        }

        string trimmed = executablePath.Trim().Trim('"');
        return $"\"{trimmed}\" {BackgroundArgument}";
    }

    public bool IsEnabled()
    {
        return !string.IsNullOrWhiteSpace(GetRegisteredCommand());
    }

    public string? GetRegisteredCommand()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        int openStatus = RegOpenKeyExW(HkeyCurrentUser, _registrySubKey, 0, KeyQueryValue, out nint hKey);
        if (openStatus != ErrorSuccess || hKey == 0)
        {
            return null;
        }

        try
        {
            uint sizeBytes = 0;
            int probeStatus = RegQueryValueExW(hKey, _valueName, 0, out uint type, null, ref sizeBytes);
            if (probeStatus != ErrorSuccess || type != RegSz || sizeBytes == 0)
            {
                return null;
            }

            byte[] buffer = new byte[sizeBytes];
            int readStatus = RegQueryValueExW(hKey, _valueName, 0, out type, buffer, ref sizeBytes);
            if (readStatus != ErrorSuccess || type != RegSz || sizeBytes == 0)
            {
                return null;
            }

            int effectiveBytes = Math.Min(buffer.Length, checked((int)sizeBytes));
            string raw = Encoding.Unicode.GetString(buffer, 0, effectiveBytes);
            return raw.TrimEnd('\0');
        }
        finally
        {
            _ = RegCloseKey(hKey);
        }
    }

    public bool SetEnabled(bool enabled, string? executablePath = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        if (enabled)
        {
            string? resolvedExe = string.IsNullOrWhiteSpace(executablePath)
                ? Environment.ProcessPath
                : executablePath;

            if (string.IsNullOrWhiteSpace(resolvedExe))
            {
                return false;
            }

            string command = FormatStartupCommand(resolvedExe);
            int createStatus = RegCreateKeyExW(
                HkeyCurrentUser,
                _registrySubKey,
                0,
                null,
                0,
                KeySetValue,
                0,
                out nint hKey,
                out _);

            if (createStatus != ErrorSuccess || hKey == 0)
            {
                return false;
            }

            try
            {
                byte[] utf16Bytes = Encoding.Unicode.GetBytes(command + "\0");
                int setStatus = RegSetValueExW(hKey, _valueName, 0, RegSz, utf16Bytes, (uint)utf16Bytes.Length);
                return setStatus == ErrorSuccess;
            }
            finally
            {
                _ = RegCloseKey(hKey);
            }
        }
        else
        {
            int openStatus = RegOpenKeyExW(HkeyCurrentUser, _registrySubKey, 0, KeySetValue, out nint hKey);
            if (openStatus == ErrorFileNotFound)
            {
                return true;
            }

            if (openStatus != ErrorSuccess || hKey == 0)
            {
                return false;
            }

            try
            {
                int deleteStatus = RegDeleteValueW(hKey, _valueName);
                return deleteStatus == ErrorSuccess || deleteStatus == ErrorFileNotFound;
            }
            finally
            {
                _ = RegCloseKey(hKey);
            }
        }
    }

    internal static void DeleteSubKeyTreeForTest(string subKey)
    {
        if (!OperatingSystem.IsWindows() || string.IsNullOrWhiteSpace(subKey))
        {
            return;
        }

        _ = RegDeleteTreeW(HkeyCurrentUser, subKey);
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegOpenKeyExW(
        nint hKey,
        string lpSubKey,
        uint ulOptions,
        uint samDesired,
        out nint phkResult);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegCreateKeyExW(
        nint hKey,
        string lpSubKey,
        uint reserved,
        string? lpClass,
        uint dwOptions,
        uint samDesired,
        nint lpSecurityAttributes,
        out nint phkResult,
        out uint lpdwDisposition);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegQueryValueExW(
        nint hKey,
        string lpValueName,
        nint lpReserved,
        out uint lpType,
        byte[]? lpData,
        ref uint lpcbData);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegSetValueExW(
        nint hKey,
        string lpValueName,
        uint reserved,
        uint dwType,
        byte[] lpData,
        uint cbData);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegDeleteValueW(
        nint hKey,
        string lpValueName);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegDeleteTreeW(
        nint hKey,
        string? lpSubKey);

    [DllImport("advapi32.dll")]
    private static extern int RegCloseKey(nint hKey);
}
