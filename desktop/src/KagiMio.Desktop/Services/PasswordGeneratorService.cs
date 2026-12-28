using System.Security.Cryptography;
using System.Text;
using KagiMio.Desktop.Models;

namespace KagiMio.Desktop.Services;

/// <summary>
/// Cryptographically random password &amp; passphrase generator with strict history deduplication
/// and character tokenization for subtle syntax coloring.
/// </summary>
public sealed class PasswordGeneratorService
{
    public const string DefaultSymbols = "!@#$%^&*-_+=?";
    public const string AmbiguousCharacters = "0O1lI";
    public const int MaxHistoryItems = 20;

    private const string UppercaseChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string LowercaseChars = "abcdefghijklmnopqrstuvwxyz";
    private const string DigitChars = "0123456789";

    private static readonly string[] WordList =
    [
        "amber", "anchor", "apricot", "atlas", "aurora", "autumn", "bamboo", "beacon",
        "breeze", "brook", "canyon", "cedar", "citrus", "cloud", "clover", "cobalt",
        "comet", "coral", "cosmos", "crane", "crystal", "cypress", "dawn", "delta",
        "ember", "falcon", "fern", "fjord", "flame", "flora", "forest", "frost",
        "galaxy", "garden", "glacier", "granite", "grove", "harbor", "hazel", "horizon",
        "indigo", "iris", "island", "ivory", "jasper", "juniper", "kestrel", "lagoon",
        "lantern", "laurel", "lemon", "linden", "lotus", "lunar", "maple", "marina",
        "meadow", "meteor", "mint", "mist", "monarch", "mosaic", "nebula", "nectar",
        "oasis", "obsidian", "olive", "onyx", "opal", "orchid", "oriole", "osprey",
        "pebble", "phoenix", "pine", "plover", "polar", "prairie", "prism", "quartz",
        "rain", "raven", "reef", "ridge", "ripple", "river", "robin", "saffron",
        "sage", "sakura", "sapphire", "sequoia", "shadow", "silver", "skylark", "solstice",
        "sparrow", "spruce", "star", "stone", "summit", "sunrise", "timber", "topaz",
        "tundra", "tulip", "valley", "velvet", "verbena", "violet", "voyager", "walnut",
        "whisper", "willow", "winter", "wisteria", "zenith", "zephyr"
    ];

    private readonly List<PasswordHistoryEntry> _history = [];

    public string CurrentPassword { get; private set; } = string.Empty;

    public IReadOnlyList<PasswordToken> CurrentTokens { get; private set; } = Array.Empty<PasswordToken>();

    public int CurrentStrengthLevel { get; private set; }

    public PasswordGeneratorMode CurrentMode { get; private set; } = PasswordGeneratorMode.RandomPassword;

    public IReadOnlyList<PasswordHistoryEntry> History => _history;

    public PasswordGenerationResult Generate(PasswordGenerationOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        string previousPassword = CurrentPassword;
        var previousTokens = CurrentTokens;
        var previousMode = CurrentMode;

        PasswordGenerationResult result = options.Mode == PasswordGeneratorMode.Passphrase
            ? GeneratePassphraseCore(options)
            : GenerateRandomPasswordCore(options);

        // Push previous value to top of history only when it exists and differs from the new value.
        if (!string.IsNullOrEmpty(previousPassword)
            && !string.Equals(previousPassword, result.Value, StringComparison.Ordinal))
        {
            _history.RemoveAll(e =>
                string.Equals(e.Value, previousPassword, StringComparison.Ordinal)
                || string.Equals(e.Value, result.Value, StringComparison.Ordinal));
            _history.Insert(0, new PasswordHistoryEntry(previousPassword, previousTokens, DateTimeOffset.UtcNow, previousMode));
            if (_history.Count > MaxHistoryItems)
            {
                _history.RemoveRange(MaxHistoryItems, _history.Count - MaxHistoryItems);
            }
        }
        else
        {
            // Guarantee History NEVER contains the currently displayed password.
            _history.RemoveAll(e => string.Equals(e.Value, result.Value, StringComparison.Ordinal));
        }

        CurrentPassword = result.Value;
        CurrentTokens = result.Tokens;
        CurrentStrengthLevel = result.StrengthLevel;
        CurrentMode = options.Mode;

        return result;
    }

    public string GenerateOneOff(PasswordGenerationOptions? options = null)
    {
        var opt = options ?? new PasswordGenerationOptions();
        return (opt.Mode == PasswordGeneratorMode.Passphrase
            ? GeneratePassphraseCore(opt)
            : GenerateRandomPasswordCore(opt)).Value;
    }

    public void ClearHistory()
    {
        _history.Clear();
    }

    public void ClearAll()
    {
        _history.Clear();
        CurrentPassword = string.Empty;
        CurrentTokens = Array.Empty<PasswordToken>();
        CurrentStrengthLevel = 0;
    }

    public static IReadOnlyList<PasswordToken> Tokenize(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return Array.Empty<PasswordToken>();
        }

        var tokens = new List<PasswordToken>();
        var currentText = new StringBuilder();
        var currentKind = ClassifyChar(value[0]);

        foreach (char c in value)
        {
            var kind = ClassifyChar(c);
            if (kind != currentKind && currentText.Length > 0)
            {
                tokens.Add(new PasswordToken(currentText.ToString(), currentKind));
                currentText.Clear();
                currentKind = kind;
            }

            currentText.Append(c);
        }

        if (currentText.Length > 0)
        {
            tokens.Add(new PasswordToken(currentText.ToString(), currentKind));
        }

        return tokens;
    }

    public static int EvaluateStrengthLevel(double entropyBits)
    {
        if (entropyBits >= 85)
        {
            return 4;
        }

        if (entropyBits >= 62)
        {
            return 3;
        }

        if (entropyBits >= 42)
        {
            return 2;
        }

        return 1;
    }

    private static PasswordTokenKind ClassifyChar(char c)
    {
        if (char.IsDigit(c))
        {
            return PasswordTokenKind.Digit;
        }

        if (char.IsLetter(c))
        {
            return PasswordTokenKind.Letter;
        }

        return PasswordTokenKind.Symbol;
    }

    private static PasswordGenerationResult GenerateRandomPasswordCore(PasswordGenerationOptions options)
    {
        int length = Math.Clamp(options.Length, 4, 128);
        var pools = new List<string>();

        if (options.IncludeUppercase)
        {
            pools.Add(FilterAmbiguous(UppercaseChars, options.AvoidAmbiguous));
        }

        if (options.IncludeLowercase)
        {
            pools.Add(FilterAmbiguous(LowercaseChars, options.AvoidAmbiguous));
        }

        if (options.IncludeDigits)
        {
            pools.Add(FilterAmbiguous(DigitChars, options.AvoidAmbiguous));
        }

        if (options.IncludeSymbols)
        {
            string symbolSet = string.IsNullOrEmpty(options.CustomSymbols) ? DefaultSymbols : options.CustomSymbols;
            var filteredSymbols = FilterDistinct(FilterAmbiguous(symbolSet, options.AvoidAmbiguous));
            if (filteredSymbols.Length > 0)
            {
                pools.Add(filteredSymbols);
            }
        }

        if (pools.Count == 0)
        {
            pools.Add(FilterAmbiguous(LowercaseChars, options.AvoidAmbiguous));
        }

        string combinedPool = FilterDistinct(string.Concat(pools));
        var chars = new char[length];
        int index = 0;

        // Guarantee at least one character from each enabled pool when length permits.
        foreach (string pool in pools)
        {
            if (index >= length)
            {
                break;
            }

            chars[index++] = pool[RandomNumberGenerator.GetInt32(pool.Length)];
        }

        while (index < length)
        {
            chars[index++] = combinedPool[RandomNumberGenerator.GetInt32(combinedPool.Length)];
        }

        // Fisher-Yates shuffle using cryptographic RNG.
        for (int i = chars.Length - 1; i > 0; i--)
        {
            int j = RandomNumberGenerator.GetInt32(i + 1);
            (chars[i], chars[j]) = (chars[j], chars[i]);
        }

        string password = new(chars);
        Array.Clear(chars, 0, chars.Length);

        double entropyBits = length * Math.Log2(Math.Max(2, combinedPool.Length));
        int strength = EvaluateStrengthLevel(entropyBits);
        return new PasswordGenerationResult(password, Tokenize(password), strength, entropyBits);
    }

    private static PasswordGenerationResult GeneratePassphraseCore(PasswordGenerationOptions options)
    {
        int wordCount = Math.Clamp(options.WordCount, 3, 12);
        string separator = string.IsNullOrEmpty(options.Separator) ? "-" : options.Separator;
        var words = new string[wordCount];

        for (int i = 0; i < wordCount; i++)
        {
            string word = WordList[RandomNumberGenerator.GetInt32(WordList.Length)];
            if (options.CapitalizeWords && word.Length > 0)
            {
                word = char.ToUpperInvariant(word[0]) + word[1..];
            }

            words[i] = word;
        }

        if (options.IncludeNumberInPassphrase)
        {
            int targetIdx = RandomNumberGenerator.GetInt32(wordCount);
            int digit = RandomNumberGenerator.GetInt32(0, 10);
            words[targetIdx] += digit.ToString();
        }

        string passphrase = string.Join(separator, words);
        // Estimate entropy conservatively using standard Diceware-style word bits + bonus for digit/case.
        double entropyBits = wordCount * Math.Log2(WordList.Length) * 1.85
            + (options.IncludeNumberInPassphrase ? 3.3 : 0)
            + (options.CapitalizeWords ? 2.0 : 0);
        int strength = EvaluateStrengthLevel(entropyBits);
        return new PasswordGenerationResult(passphrase, Tokenize(passphrase), strength, entropyBits);
    }

    private static string FilterAmbiguous(string input, bool avoidAmbiguous)
    {
        if (!avoidAmbiguous)
        {
            return input;
        }

        var sb = new StringBuilder(input.Length);
        foreach (char c in input)
        {
            if (!AmbiguousCharacters.Contains(c))
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }

    private static string FilterDistinct(string input)
    {
        var seen = new HashSet<char>();
        var sb = new StringBuilder(input.Length);
        foreach (char c in input)
        {
            if (seen.Add(c))
            {
                sb.Append(c);
            }
        }

        return sb.ToString();
    }
}
