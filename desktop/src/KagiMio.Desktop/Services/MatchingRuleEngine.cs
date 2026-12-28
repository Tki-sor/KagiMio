using System.Text.RegularExpressions;
using KagiMio.Desktop.Models;

namespace KagiMio.Desktop.Services;

public sealed record RegexValidationResult(bool IsValid, string? ErrorMessage, bool IsEmpty = false);

public sealed record RuleTestResult(bool IsValid, bool IsMatch, string? ErrorMessage);

public sealed record DesktopAppRuleTestResult(
    bool IsValid,
    bool IsMatch,
    bool MatchedProcess,
    bool MatchedWindowTitle,
    string? ErrorMessage);

/// <summary>
/// Safe matching engine for URL rules, desktop process/window title rules (with ReDoS timeout),
/// and bidirectional credential-to-desktop-app binding.
/// </summary>
public sealed class MatchingRuleEngine
{
    public static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(100);

    public RegexValidationResult ValidateRegex(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern))
        {
            return new RegexValidationResult(false, "Pattern cannot be empty", IsEmpty: true);
        }

        try
        {
            _ = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
            return new RegexValidationResult(true, null, IsEmpty: false);
        }
        catch (ArgumentException ex)
        {
            return new RegexValidationResult(false, ex.Message, IsEmpty: false);
        }
    }

    public RuleTestResult TestRule(MatchMode mode, string? pattern, string? sampleInput)
    {
        if (mode == MatchMode.Never)
        {
            return new RuleTestResult(true, false, null);
        }

        string cleanPattern = (pattern ?? string.Empty).Trim();
        string cleanSample = (sampleInput ?? string.Empty).Trim();

        if (mode == MatchMode.Regex)
        {
            var validation = ValidateRegex(cleanPattern);
            if (!validation.IsValid)
            {
                return new RuleTestResult(false, false, validation.ErrorMessage);
            }

            if (string.IsNullOrEmpty(cleanSample))
            {
                return new RuleTestResult(true, false, null);
            }

            try
            {
                bool matched = Regex.IsMatch(
                    cleanSample,
                    cleanPattern,
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                    RegexTimeout);
                return new RuleTestResult(true, matched, null);
            }
            catch (RegexMatchTimeoutException)
            {
                return new RuleTestResult(false, false, "Regular expression evaluation timed out");
            }
        }

        if (string.IsNullOrEmpty(cleanPattern) || string.IsNullOrEmpty(cleanSample))
        {
            return new RuleTestResult(true, false, null);
        }

        bool isMatch = mode switch
        {
            MatchMode.Exact => string.Equals(cleanSample, cleanPattern, StringComparison.OrdinalIgnoreCase),
            MatchMode.StartsWith => cleanSample.StartsWith(cleanPattern, StringComparison.OrdinalIgnoreCase),
            MatchMode.Contains => cleanSample.Contains(cleanPattern, StringComparison.OrdinalIgnoreCase),
            MatchMode.Standard => EvaluateStandardMatch(cleanPattern, cleanSample),
            _ => false
        };

        return new RuleTestResult(true, isMatch, null);
    }

    public bool MatchesDesktopApp(DesktopAppRuleModel rule, string? processName, string? windowTitle)
    {
        ArgumentNullException.ThrowIfNull(rule);

        string cleanProc = (processName ?? string.Empty).Trim();
        string cleanTitle = (windowTitle ?? string.Empty).Trim();

        IReadOnlyList<AppMatchRuleItem> allRules = rule.GetEffectiveMatchRules();
        bool hasProcessRules = false;
        bool processMatched = false;
        bool hasTitleRules = false;
        bool titleMatched = false;

        foreach (AppMatchRuleItem item in allRules)
        {
            if (item is null || item.MatchMode == MatchMode.Never || string.IsNullOrWhiteSpace(item.Pattern))
            {
                continue;
            }

            if (item.Target == AppRuleTarget.ProcessName)
            {
                hasProcessRules = true;
                if (!processMatched)
                {
                    RuleTestResult res = TestRule(item.MatchMode, item.Pattern, cleanProc);
                    if (res.IsValid && res.IsMatch)
                    {
                        processMatched = true;
                    }
                }
            }
            else if (item.Target == AppRuleTarget.WindowTitle)
            {
                hasTitleRules = true;
                if (!titleMatched)
                {
                    RuleTestResult res = TestRule(item.MatchMode, item.Pattern, cleanTitle);
                    if (res.IsValid && res.IsMatch)
                    {
                        titleMatched = true;
                    }
                }
            }
        }

        if (!hasProcessRules && !hasTitleRules)
        {
            return false;
        }

        if (hasProcessRules && !processMatched)
        {
            return false;
        }

        if (hasTitleRules && !titleMatched)
        {
            return false;
        }

        return true;
    }

    public DesktopAppRuleTestResult TestDesktopAppRule(DesktopAppRuleModel rule, string? sampleInput)
    {
        ArgumentNullException.ThrowIfNull(rule);

        IReadOnlyList<AppMatchRuleItem> allRules = rule.GetEffectiveMatchRules();
        bool matchedProcess = false;
        bool matchedTitle = false;

        foreach (AppMatchRuleItem item in allRules)
        {
            if (item is null || item.MatchMode == MatchMode.Never)
            {
                continue;
            }

            if (item.MatchMode != MatchMode.Regex && string.IsNullOrWhiteSpace(item.Pattern))
            {
                continue;
            }

            RuleTestResult res = TestRule(item.MatchMode, item.Pattern, sampleInput);
            if (!res.IsValid)
            {
                return new DesktopAppRuleTestResult(false, false, false, false, res.ErrorMessage);
            }

            if (res.IsMatch)
            {
                if (item.Target == AppRuleTarget.ProcessName)
                {
                    matchedProcess = true;
                }
                else
                {
                    matchedTitle = true;
                }
            }
        }

        bool matched = matchedProcess || matchedTitle;
        return new DesktopAppRuleTestResult(true, matched, matchedProcess, matchedTitle, null);
    }

    public IReadOnlyList<VaultItemModel> GetLinkedItemsForApp(IEnumerable<VaultItemModel> items, string appId)
    {
        if (string.IsNullOrWhiteSpace(appId))
        {
            return Array.Empty<VaultItemModel>();
        }

        return items
            .Where(item => !item.IsTrashed && item.BoundAppIds.Contains(appId, StringComparer.OrdinalIgnoreCase))
            .ToList();
    }

    public IReadOnlyList<VaultItemModel> GetSuggestedUnlinkedItemsForApp(
        IEnumerable<VaultItemModel> items,
        DesktopAppRuleModel? app,
        int maxResults = 3)
    {
        if (app is null || maxResults <= 0)
        {
            return Array.Empty<VaultItemModel>();
        }

        HashSet<string> keywords = BuildSuggestionKeywords(app);
        if (keywords.Count == 0)
        {
            return Array.Empty<VaultItemModel>();
        }

        var scored = new List<(VaultItemModel Item, int Score)>();
        foreach (VaultItemModel item in items)
        {
            if (item is null
                || item.IsTrashed
                || item.Category != VaultItemCategory.Login
                || item.BoundAppIds.Contains(app.Id, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            int score = ScoreItemSuggestionMatch(item, keywords);
            if (score > 0)
            {
                scored.Add((item, score));
            }
        }

        return scored
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Item.IsFavorite)
            .ThenBy(x => x.Item.Name, StringComparer.OrdinalIgnoreCase)
            .Take(maxResults)
            .Select(x => x.Item)
            .ToList();
    }

    private static readonly IReadOnlyDictionary<string, string[]> KnownAppCompanionKeywords =
        new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["qq"] = ["qq", "qq.com", "im.qq.com", "qzone.qq.com"],
            ["steam"] = ["steam", "steampowered", "steamcommunity"],
            ["wechat"] = ["wechat", "weixin", "wx.qq.com"],
            ["weixin"] = ["wechat", "weixin", "wx.qq.com"],
            ["github"] = ["github", "github.com"],
            ["githubdesktop"] = ["github", "github.com"],
            ["notion"] = ["notion", "notion.so"],
            ["discord"] = ["discord", "discord.com"],
            ["telegram"] = ["telegram", "t.me"]
        };

    private static HashSet<string> BuildSuggestionKeywords(DesktopAppRuleModel app)
    {
        var keywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddToken(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }

            string trimmed = raw.Trim();
            if (trimmed.Length >= 2)
            {
                keywords.Add(trimmed);
                if (KnownAppCompanionKeywords.TryGetValue(trimmed, out string[]? extras))
                {
                    foreach (string extra in extras)
                    {
                        keywords.Add(extra);
                    }
                }
            }
        }

        AddToken(app.Id);
        AddToken(app.Name);

        foreach (string part in app.Name.Split([' ', '-', '_', '/', '(', ')'], StringSplitOptions.RemoveEmptyEntries))
        {
            AddToken(part);
        }

        AddProcessStem(app.ProcessName, AddToken);
        foreach (AppMatchRuleItem rule in app.GetEffectiveMatchRules())
        {
            if (rule is not null && rule.Target == AppRuleTarget.ProcessName && rule.MatchMode != MatchMode.Never)
            {
                AddProcessStem(rule.Pattern, AddToken);
            }
        }

        return keywords;
    }

    private static void AddProcessStem(string? processPattern, Action<string?> addToken)
    {
        if (string.IsNullOrWhiteSpace(processPattern))
        {
            return;
        }

        string clean = processPattern.Trim().Trim('^', '$');
        if (clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            clean = clean[..^4];
        }
        else if (clean.EndsWith("\\.exe", StringComparison.OrdinalIgnoreCase))
        {
            clean = clean[..^5];
        }

        clean = clean.Replace(".*", string.Empty, StringComparison.Ordinal).Trim();
        addToken(clean);
    }

    private static int ScoreItemSuggestionMatch(VaultItemModel item, HashSet<string> keywords)
    {
        int best = 0;

        foreach (string kw in keywords)
        {
            if (ContainsKeyword(item.Name, kw) || (!string.IsNullOrEmpty(item.NameEn) && ContainsKeyword(item.NameEn, kw)))
            {
                best = Math.Max(best, 3);
            }

            foreach (UriRuleModel uri in item.UriRules)
            {
                if (uri is not null && !string.IsNullOrWhiteSpace(uri.Pattern) && ContainsKeyword(uri.Pattern, kw))
                {
                    best = Math.Max(best, 2);
                }
            }

            if (kw.Contains('.', StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(item.Username)
                && item.Username.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                best = Math.Max(best, 1);
            }
        }

        return best;
    }

    private static bool ContainsKeyword(string? text, string keyword)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(keyword))
        {
            return false;
        }

        if (keyword.Length >= 3)
        {
            return text.Contains(keyword, StringComparison.OrdinalIgnoreCase);
        }

        // For short 2-letter stems like "qq", avoid accidental substring matches inside unrelated ASCII words.
        int searchIndex = 0;
        while (searchIndex <= text.Length - keyword.Length)
        {
            int found = text.IndexOf(keyword, searchIndex, StringComparison.OrdinalIgnoreCase);
            if (found < 0)
            {
                return false;
            }

            bool leftOk = found == 0 || !char.IsAsciiLetter(text[found - 1]);
            int after = found + keyword.Length;
            bool rightOk = after >= text.Length || !char.IsAsciiLetter(text[after]);
            if (leftOk && rightOk)
            {
                return true;
            }

            searchIndex = found + 1;
        }

        return false;
    }

    public IReadOnlyList<DesktopAppRuleModel> GetLinkedAppsForItem(IEnumerable<DesktopAppRuleModel> apps, VaultItemModel item)
    {
        ArgumentNullException.ThrowIfNull(item);

        if (item.BoundAppIds.Count == 0)
        {
            return Array.Empty<DesktopAppRuleModel>();
        }

        return apps
            .Where(app => item.BoundAppIds.Contains(app.Id, StringComparer.OrdinalIgnoreCase))
            .ToList();
    }

    public bool BindItemToApp(IEnumerable<VaultItemModel> items, string itemId, string appId)
    {
        if (string.IsNullOrWhiteSpace(itemId) || string.IsNullOrWhiteSpace(appId))
        {
            return false;
        }

        var item = items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        if (item is null || item.BoundAppIds.Contains(appId, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        item.BoundAppIds.Add(appId);
        return true;
    }

    public bool UnbindItemFromApp(IEnumerable<VaultItemModel> items, string itemId, string appId)
    {
        if (string.IsNullOrWhiteSpace(itemId) || string.IsNullOrWhiteSpace(appId))
        {
            return false;
        }

        var item = items.FirstOrDefault(i => string.Equals(i.Id, itemId, StringComparison.Ordinal));
        if (item is null)
        {
            return false;
        }

        var existing = item.BoundAppIds.FirstOrDefault(id => string.Equals(id, appId, StringComparison.OrdinalIgnoreCase));
        if (existing is null)
        {
            return false;
        }

        item.BoundAppIds.Remove(existing);
        return true;
    }

    private static bool EvaluateStandardMatch(string pattern, string sample)
    {
        if (TryExtractHost(pattern, out var patternHost) && TryExtractHost(sample, out var sampleHost))
        {
            return string.Equals(patternHost, sampleHost, StringComparison.OrdinalIgnoreCase)
                || sampleHost.EndsWith("." + patternHost, StringComparison.OrdinalIgnoreCase)
                || patternHost.EndsWith("." + sampleHost, StringComparison.OrdinalIgnoreCase);
        }

        return sample.Contains(pattern, StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryExtractHost(string value, out string host)
    {
        host = string.Empty;
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && !string.IsNullOrWhiteSpace(uri.Host))
        {
            host = uri.Host;
            return true;
        }

        if (!value.Contains("://", StringComparison.Ordinal)
            && value.Contains('.', StringComparison.Ordinal)
            && !value.Contains(' ', StringComparison.Ordinal)
            && Uri.TryCreate("https://" + value, UriKind.Absolute, out var inferred)
            && !string.IsNullOrWhiteSpace(inferred.Host))
        {
            host = inferred.Host;
            return true;
        }

        return false;
    }
}
