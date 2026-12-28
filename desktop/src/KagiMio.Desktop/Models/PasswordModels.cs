namespace KagiMio.Desktop.Models;

public sealed record PasswordToken(string Text, PasswordTokenKind Kind);

public sealed record PasswordHistoryEntry(
    string Value,
    IReadOnlyList<PasswordToken> Tokens,
    DateTimeOffset CreatedAt,
    PasswordGeneratorMode Mode);

public sealed record PasswordGenerationOptions(
    PasswordGeneratorMode Mode = PasswordGeneratorMode.RandomPassword,
    int Length = 20,
    bool IncludeUppercase = true,
    bool IncludeLowercase = true,
    bool IncludeDigits = true,
    bool IncludeSymbols = true,
    string CustomSymbols = "!@#$%^&*-_+=?",
    bool AvoidAmbiguous = true,
    int WordCount = 5,
    string Separator = "-",
    bool CapitalizeWords = true,
    bool IncludeNumberInPassphrase = true);

public sealed record PasswordGenerationResult(
    string Value,
    IReadOnlyList<PasswordToken> Tokens,
    int StrengthLevel,
    double EntropyBits);
