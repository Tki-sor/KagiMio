using System.Security.Cryptography;

namespace KagiMio.Desktop.Models;

public enum KdfAlgorithmOption
{
    Auto,
    Argon2id,
    Pbkdf2Sha256
}

public sealed record KdfLoginConfig(
    KdfAlgorithmOption Algorithm,
    int Iterations = 0,
    int MemoryMib = 0,
    int Parallelism = 0)
{
    public static KdfLoginConfig Auto { get; } = new(KdfAlgorithmOption.Auto);

    public string? ToKdfJson()
    {
        return Algorithm switch
        {
            KdfAlgorithmOption.Auto => null,
            KdfAlgorithmOption.Pbkdf2Sha256 =>
                FormattableString.Invariant($"{{\"algorithm\":\"pbkdf2\",\"iterations\":{Iterations}}}"),
            KdfAlgorithmOption.Argon2id =>
                FormattableString.Invariant($"{{\"algorithm\":\"argon2id\",\"iterations\":{Iterations},\"memory_mib\":{MemoryMib},\"parallelism\":{Parallelism}}}"),
            _ => null
        };
    }
}

public sealed record ActiveKdfInfo(
    string Algorithm,
    int Iterations,
    int? MemoryMib = null,
    int? Parallelism = null);

public sealed record PreloginInfoResult(
    bool Ok,
    string? Algorithm,
    int? Iterations,
    int? MemoryMib,
    int? Parallelism,
    bool Nested,
    string? ErrorCode = null,
    string? Message = null);

public sealed record CoreStateSnapshot(
    bool Ok,
    CoreVaultState State,
    string? Email,
    string? ServerUrl,
    int ItemCount,
    string Version,
    string? ErrorCode = null,
    string? Message = null,
    ActiveKdfInfo? ActiveKdf = null,
    string? DisplayName = null);

public sealed record CoreOperationResult(
    bool Ok,
    CoreVaultState? State,
    string? Email,
    string? ServerUrl,
    int? ItemCount,
    string? ErrorCode,
    string? Message,
    IReadOnlyList<string> TwoFactorProviders,
    string? ItemId = null,
    uint? AutoLockMinutes = null,
    ActiveKdfInfo? MatchedKdf = null);

public sealed record RedactedVaultItem(
    string Id,
    string Name,
    string? Username,
    IReadOnlyList<string> UriHosts,
    string? FolderId,
    bool Favorite,
    bool HasTotp,
    bool Reprompt,
    string ItemType);

public sealed record RedactedItemListResult(
    bool Ok,
    IReadOnlyList<RedactedVaultItem> Items,
    string? ErrorCode,
    string? Message);

public sealed record CoreVaultItemSummary(
    string Id,
    string Name,
    string? Username,
    IReadOnlyList<string> UriHosts,
    string? FolderId,
    bool Favorite,
    bool HasTotp,
    bool Reprompt,
    string ItemType,
    bool Trashed,
    bool Shared,
    DateTimeOffset? RevisionDate,
    DateTimeOffset? CreationDate,
    string? FolderName = null,
    string? OrganizationId = null,
    string? OrganizationName = null,
    IReadOnlyList<string>? CollectionIds = null,
    bool CanEdit = true,
    bool CanViewPassword = true);

public sealed record VaultItemListResult(
    bool Ok,
    IReadOnlyList<CoreVaultItemSummary> Items,
    string? ErrorCode,
    string? Message);

public sealed record CoreUriEntry(
    string Uri,
    string MatchMode = "default");

public sealed record CoreCardDetail(
    string? CardholderName,
    string? Number,
    string? ExpMonth,
    string? ExpYear,
    string? Code,
    string? Brand);

public sealed record CoreItemDetail(
    string Id,
    string ItemType,
    string Name,
    bool Favorite,
    bool Trashed,
    bool Shared,
    string? Notes,
    string? Username,
    string? Password,
    string? TotpUri,
    string? TotpCode,
    ulong? TotpPeriod,
    ulong? TotpRemaining,
    IReadOnlyList<CoreUriEntry> Uris,
    CoreCardDetail? Card,
    DateTimeOffset? RevisionDate,
    DateTimeOffset? CreationDate,
    string? FolderId = null,
    string? FolderName = null,
    string? OrganizationId = null,
    string? OrganizationName = null,
    IReadOnlyList<string>? CollectionIds = null,
    bool CanEdit = true,
    bool CanViewPassword = true);

public sealed record CoreItemDetailResult(
    bool Ok,
    CoreItemDetail? Item,
    string? ErrorCode,
    string? Message);

public sealed record CoreCardPayload(
    string? CardholderName = null,
    string? Number = null,
    string? ExpMonth = null,
    string? ExpYear = null,
    string? Code = null,
    string? Brand = null);

public sealed record CoreItemCreatePayload(
    string ItemType,
    string Name,
    string? Username = null,
    string? Password = null,
    string? Totp = null,
    IReadOnlyList<CoreUriEntry>? Uris = null,
    string? Notes = null,
    bool Favorite = false,
    bool Reprompt = false,
    string? Folder = null,
    CoreCardPayload? Card = null,
    string? FolderId = null,
    string? OrganizationId = null,
    IReadOnlyList<string>? CollectionIds = null);

public sealed record CoreItemUpdatePayload(
    string? Name = null,
    string? Username = null,
    bool IncludeUsername = false,
    string? Password = null,
    bool IncludePassword = false,
    string? Totp = null,
    bool IncludeTotp = false,
    string? Notes = null,
    bool IncludeNotes = false,
    bool? Favorite = null,
    bool? Reprompt = null,
    string? Folder = null,
    bool IncludeFolder = false,
    IReadOnlyList<CoreUriEntry>? Uris = null,
    bool IncludeUris = false,
    CoreCardPayload? Card = null,
    bool IncludeCard = false,
    string? FolderId = null,
    bool SetFolder = false,
    IReadOnlyList<string>? CollectionIds = null,
    bool IncludeCollections = false);

public sealed record CoreFolderInfo(
    string Id,
    string Name);

public sealed record CoreOrganizationInfo(
    string Id,
    string Name,
    string Role,
    bool Enabled,
    bool CanCreateCollections,
    bool CanManageAllCollections);

public sealed record CoreCollectionInfo(
    string Id,
    string Name,
    string? Organization,
    string OrganizationId,
    bool ReadOnly,
    bool HidePasswords,
    bool Manage)
{
    public bool CanEdit => Manage || !ReadOnly;

    public bool CanViewPassword => Manage || !HidePasswords;

    public CollectionPermissionLevel PermissionLevel => MapPermissionLevel(ReadOnly, HidePasswords, Manage);

    public static CollectionPermissionLevel MapPermissionLevel(bool readOnly, bool hidePasswords, bool manage)
    {
        if (manage)
        {
            return CollectionPermissionLevel.Manage;
        }

        if (readOnly)
        {
            return hidePasswords
                ? CollectionPermissionLevel.ViewHidePasswords
                : CollectionPermissionLevel.View;
        }

        return hidePasswords
            ? CollectionPermissionLevel.EditHidePasswords
            : CollectionPermissionLevel.Edit;
    }
}

public sealed record CoreDirectoryResult(
    bool Ok,
    IReadOnlyList<CoreFolderInfo> Folders,
    IReadOnlyList<CoreOrganizationInfo> Organizations,
    IReadOnlyList<CoreCollectionInfo> Collections,
    string? ErrorCode = null,
    string? Message = null);

public sealed record CoreFolderResult(
    bool Ok,
    CoreFolderInfo? Folder,
    string? ErrorCode = null,
    string? Message = null);

public sealed record CoreCollectionResult(
    bool Ok,
    CoreCollectionInfo? Collection,
    string? ErrorCode = null,
    string? Message = null);

public sealed record CoreBatchOperationResult(
    bool Ok,
    int AffectedCount,
    string? ErrorCode = null,
    string? Message = null);

public sealed record CoreOrgUserInfo(
    string Id,
    string? UserId,
    string? Name,
    string Email,
    string Role,
    int Status);

public sealed record CoreOrgUsersResult(
    bool Ok,
    IReadOnlyList<CoreOrgUserInfo> Users,
    string? ErrorCode = null,
    string? Message = null);

public sealed record CoreCollectionAccessUser(
    string Id,
    bool ReadOnly,
    bool HidePasswords,
    bool Manage)
{
    public static CoreCollectionAccessUser FromPermissionLevel(string id, CollectionPermissionLevel level)
    {
        return level switch
        {
            CollectionPermissionLevel.View => new CoreCollectionAccessUser(id, ReadOnly: true, HidePasswords: false, Manage: false),
            CollectionPermissionLevel.ViewHidePasswords => new CoreCollectionAccessUser(id, ReadOnly: true, HidePasswords: true, Manage: false),
            CollectionPermissionLevel.Edit => new CoreCollectionAccessUser(id, ReadOnly: false, HidePasswords: false, Manage: false),
            CollectionPermissionLevel.EditHidePasswords => new CoreCollectionAccessUser(id, ReadOnly: false, HidePasswords: true, Manage: false),
            CollectionPermissionLevel.Manage => new CoreCollectionAccessUser(id, ReadOnly: false, HidePasswords: false, Manage: true),
            _ => new CoreCollectionAccessUser(id, ReadOnly: true, HidePasswords: false, Manage: false)
        };
    }

    public CollectionPermissionLevel ToPermissionLevel()
    {
        return CoreCollectionInfo.MapPermissionLevel(ReadOnly, HidePasswords, Manage);
    }
}

public sealed record CoreCollectionDetailsInfo(
    string Id,
    string OrganizationId,
    string Name,
    string? ExternalId,
    IReadOnlyList<CoreCollectionAccessUser> Users);

public sealed record CoreCollectionDetailsResult(
    bool Ok,
    CoreCollectionDetailsInfo? Collection,
    string? ErrorCode = null,
    string? Message = null);

/// <summary>
/// Single-shot credential lease backed by mutable <see cref="char"/> buffers that are
/// deterministically zeroized on <see cref="Dispose"/>.
/// </summary>
public sealed class LoginSecretLease : IDisposable
{
    private char[]? _username;
    private char[]? _password;
    private char[]? _totpCode;
    private bool _disposed;

    public LoginSecretLease(char[]? username, char[]? password, char[]? totpCode)
    {
        _username = username;
        _password = password;
        _totpCode = totpCode;
    }

    public bool IsDisposed => _disposed;

    public bool HasUsername => !_disposed && _username is { Length: > 0 };

    public bool HasPassword => !_disposed && _password is { Length: > 0 };

    public bool HasTotp => !_disposed && _totpCode is { Length: > 0 };

    public ReadOnlySpan<char> UsernameSpan
    {
        get
        {
            ThrowIfDisposed();
            return _username is null ? ReadOnlySpan<char>.Empty : _username.AsSpan();
        }
    }

    public ReadOnlySpan<char> PasswordSpan
    {
        get
        {
            ThrowIfDisposed();
            return _password is null ? ReadOnlySpan<char>.Empty : _password.AsSpan();
        }
    }

    public ReadOnlySpan<char> TotpSpan
    {
        get
        {
            ThrowIfDisposed();
            return _totpCode is null ? ReadOnlySpan<char>.Empty : _totpCode.AsSpan();
        }
    }

    public char[]? CopyUsernameChars()
    {
        ThrowIfDisposed();
        return _username is null ? null : (char[])_username.Clone();
    }

    public char[]? CopyPasswordChars()
    {
        ThrowIfDisposed();
        return _password is null ? null : (char[])_password.Clone();
    }

    public string? ReadUsername()
    {
        ThrowIfDisposed();
        return _username is null ? null : new string(_username);
    }

    public string? ReadPassword()
    {
        ThrowIfDisposed();
        return _password is null ? null : new string(_password);
    }

    public string? ReadTotp()
    {
        ThrowIfDisposed();
        return _totpCode is null ? null : new string(_totpCode);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        ZeroizeCharBuffer(ref _username);
        ZeroizeCharBuffer(ref _password);
        ZeroizeCharBuffer(ref _totpCode);

        _disposed = true;
    }

    private static void ZeroizeCharBuffer(ref char[]? buffer)
    {
        if (buffer is null)
        {
            return;
        }

        CryptographicOperations.ZeroMemory(System.Runtime.InteropServices.MemoryMarshal.AsBytes(buffer.AsSpan()));
        Array.Clear(buffer, 0, buffer.Length);
        buffer = null;
    }

    private void ThrowIfDisposed()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
    }
}

public sealed record LoginSecretResult(
    bool Ok,
    LoginSecretLease? Lease,
    string? ErrorCode,
    string? Message);
