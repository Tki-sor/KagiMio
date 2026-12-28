namespace KagiMio.Desktop.Models;

public enum CoreVaultState
{
    LoggedOut,
    Locked,
    Unlocked
}

public enum ThemePreference
{
    System,
    Light,
    Dark
}

public enum VisualStyle
{
    Fluent,
    StarlightMio,
    LauncherAstral
}

public enum VaultItemCategory
{
    Login,
    Card,
    Note
}

public enum VaultFilterCategory
{
    All,
    Favorites,
    Login,
    Card,
    Note,
    Shared,
    Trash,
    PersonalVault,
    UnassignedFolder,
    Folder,
    Organization,
    Collection
}

public enum CollectionPermissionLevel
{
    View,
    ViewHidePasswords,
    Edit,
    EditHidePasswords,
    Manage
}

public enum MatchMode
{
    Standard,
    StartsWith,
    Exact,
    Contains,
    Regex,
    Never
}

public enum AutofillStrategy
{
    SmartAutofill,
    ProtectedCopy,
    ManualOnly
}

public enum ServerType
{
    BitwardenOfficialUs,
    BitwardenOfficialEu,
    SelfHostedVaultwarden
}

public enum MainNavSection
{
    Vault,
    Generator,
    DesktopAutofill,
    Settings
}

public enum SettingsGroup
{
    General,
    Security,
    Sync,
    About
}

public enum PasswordGeneratorMode
{
    RandomPassword,
    Passphrase
}

public enum PasswordTokenKind
{
    Letter,
    Digit,
    Symbol
}

public enum StartupWindowMode
{
    Auth,
    Background,
    Main,
    PreviewPopupLight,
    PreviewPopupDark
}
