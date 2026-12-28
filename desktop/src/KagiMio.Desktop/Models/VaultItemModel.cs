using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace KagiMio.Desktop.Models;

public sealed partial class UriRuleModel : ObservableObject
{
    [ObservableProperty]
    private string _pattern = string.Empty;

    [ObservableProperty]
    private MatchMode _matchMode = MatchMode.Standard;
}

public sealed partial class VaultItemModel : ObservableObject
{
    [ObservableProperty]
    private string _id = string.Empty;

    [ObservableProperty]
    private VaultItemCategory _category = VaultItemCategory.Login;

    [ObservableProperty]
    private string _name = string.Empty;

    [ObservableProperty]
    private string? _nameEn;

    [ObservableProperty]
    private string _username = string.Empty;

    [ObservableProperty]
    private string? _password;

    [ObservableProperty]
    private string? _totpSecret;

    [ObservableProperty]
    private bool _hasTotp;

    [ObservableProperty]
    private string? _cardHolder;

    [ObservableProperty]
    private string? _cardNumber;

    [ObservableProperty]
    private string? _cardExpiration;

    [ObservableProperty]
    private string? _cardCvv;

    [ObservableProperty]
    private string _notes = string.Empty;

    [ObservableProperty]
    private string? _notesEn;

    [ObservableProperty]
    private bool _isFavorite;

    [ObservableProperty]
    private bool _isShared;

    [ObservableProperty]
    private bool _isTrashed;

    [ObservableProperty]
    private bool _isFromNativeCore;

    [ObservableProperty]
    private string? _folderId;

    [ObservableProperty]
    private string? _folderName;

    [ObservableProperty]
    private string? _organizationId;

    [ObservableProperty]
    private string? _organizationName;

    [ObservableProperty]
    private bool _canEdit = true;

    [ObservableProperty]
    private bool _canViewPassword = true;

    [ObservableProperty]
    private DateTimeOffset _createdAt = DateTimeOffset.UtcNow;

    [ObservableProperty]
    private DateTimeOffset _updatedAt = DateTimeOffset.UtcNow;

    public ObservableCollection<string> CollectionIds { get; } = [];

    public ObservableCollection<string> BoundAppIds { get; } = [];

    public ObservableCollection<UriRuleModel> UriRules { get; } = [];

    public bool IsPersonal => string.IsNullOrWhiteSpace(OrganizationId) && !IsShared;

    public string Initial
    {
        get
        {
            var trimmed = Name.Trim();
            return trimmed.Length > 0 ? char.ToUpperInvariant(trimmed[0]).ToString() : "K";
        }
    }

    public string Subtitle => Category switch
    {
        VaultItemCategory.Card => !string.IsNullOrWhiteSpace(CardNumber) ? CardNumber : Username,
        VaultItemCategory.Note => string.IsNullOrWhiteSpace(Notes) ? string.Empty : Notes.Split('\n')[0],
        _ => !string.IsNullOrWhiteSpace(Username)
            ? Username
            : (UriRules.Count > 0 ? UriRules[0].Pattern : string.Empty)
    };

    public string GetDisplayName(string language)
    {
        if (language.StartsWith("en", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(NameEn))
        {
            return NameEn;
        }

        return Name;
    }

    public string GetDisplayNotes(string language)
    {
        if (language.StartsWith("en", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(NotesEn))
        {
            return NotesEn;
        }

        return Notes;
    }

    public void ClearSecrets()
    {
        Password = null;
        TotpSecret = null;
        CardCvv = null;
    }

    partial void OnNameChanged(string value)
    {
        OnPropertyChanged(nameof(Initial));
    }

    partial void OnUsernameChanged(string value)
    {
        OnPropertyChanged(nameof(Subtitle));
    }

    partial void OnCardNumberChanged(string? value)
    {
        OnPropertyChanged(nameof(Subtitle));
    }

    partial void OnNotesChanged(string value)
    {
        OnPropertyChanged(nameof(Subtitle));
    }

    partial void OnOrganizationIdChanged(string? value)
    {
        OnPropertyChanged(nameof(IsPersonal));
    }

    partial void OnIsSharedChanged(bool value)
    {
        OnPropertyChanged(nameof(IsPersonal));
    }
}
