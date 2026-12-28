using CommunityToolkit.Mvvm.ComponentModel;
using KagiMio.Desktop.Models;

namespace KagiMio.Desktop.ViewModels;

public enum TransferWizardMode
{
    ShareToOrganization,
    OrganizeToMyFolder,
    CloneToPersonal,
    AdjustCollections
}

public sealed class FolderChoiceItem
{
    public FolderChoiceItem(string? folderId, string displayName, string fullPath)
    {
        FolderId = folderId;
        DisplayName = displayName;
        FullPath = fullPath;
    }

    public string? FolderId { get; }

    public string DisplayName { get; }

    public string FullPath { get; }

    public override string ToString() => DisplayName;
}

public sealed class OrgChoiceItem
{
    public OrgChoiceItem(string organizationId, string name, bool canCreateCollections, bool canManageAllCollections)
    {
        OrganizationId = organizationId;
        Name = name;
        CanCreateCollections = canCreateCollections;
        CanManageAllCollections = canManageAllCollections;
    }

    public string OrganizationId { get; }

    public string Name { get; }

    public bool CanCreateCollections { get; }

    public bool CanManageAllCollections { get; }

    public bool IsPersonal => string.IsNullOrWhiteSpace(OrganizationId);

    public override string ToString() => Name;
}

public sealed class CollectionParentChoiceItem
{
    public CollectionParentChoiceItem(string? collectionId, string displayName, string? fullPath)
    {
        CollectionId = collectionId;
        DisplayName = displayName;
        FullPath = fullPath;
    }

    public string? CollectionId { get; }

    public string DisplayName { get; }

    public string? FullPath { get; }

    public override string ToString() => DisplayName;
}

public sealed partial class CollectionCheckItem : ObservableObject
{
    public CollectionCheckItem(
        string collectionId,
        string organizationId,
        string fullPath,
        string permissionLabel,
        bool canEdit,
        bool isSelected)
    {
        CollectionId = collectionId;
        OrganizationId = organizationId;
        FullPath = fullPath;
        PermissionLabel = permissionLabel;
        CanEdit = canEdit;
        _isSelected = isSelected;
    }

    public string CollectionId { get; }

    public string OrganizationId { get; }

    public string FullPath { get; }

    public string PermissionLabel { get; }

    public bool CanEdit { get; }

    [ObservableProperty]
    private bool _isSelected;
}

public sealed class PermissionLevelOption
{
    public PermissionLevelOption(CollectionPermissionLevel level, string label)
    {
        Level = level;
        Label = label;
    }

    public CollectionPermissionLevel Level { get; }

    public string Label { get; }

    public override string ToString() => Label;
}

public sealed class OrgMemberChoiceItem
{
    public OrgMemberChoiceItem(string orgUserId, string displayName, string email, string label)
    {
        OrgUserId = orgUserId;
        DisplayName = displayName;
        Email = email;
        Label = label;
    }

    public string OrgUserId { get; }

    public string DisplayName { get; }

    public string Email { get; }

    public string Label { get; }

    public override string ToString() => Label;
}

public sealed partial class CollectionMemberRowViewModel : ObservableObject
{
    private static readonly CollectionPermissionLevel[] OrderedLevels =
    [
        CollectionPermissionLevel.View,
        CollectionPermissionLevel.ViewHidePasswords,
        CollectionPermissionLevel.Edit,
        CollectionPermissionLevel.EditHidePasswords,
        CollectionPermissionLevel.Manage
    ];

    public CollectionMemberRowViewModel(
        string orgUserId,
        string displayName,
        string email,
        CollectionPermissionLevel permission)
    {
        OrgUserId = orgUserId;
        DisplayName = string.IsNullOrWhiteSpace(displayName) ? email : displayName;
        Email = email;
        _permission = permission;
    }

    public string OrgUserId { get; }

    public string DisplayName { get; }

    public string Email { get; }

    public bool HasDistinctEmail =>
        !string.IsNullOrWhiteSpace(Email)
        && !string.Equals(DisplayName, Email, StringComparison.OrdinalIgnoreCase);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PermissionIndex))]
    private CollectionPermissionLevel _permission;

    public int PermissionIndex
    {
        get
        {
            int idx = Array.IndexOf(OrderedLevels, Permission);
            return idx >= 0 ? idx : 0;
        }
        set
        {
            if (value >= 0 && value < OrderedLevels.Length)
            {
                Permission = OrderedLevels[value];
            }
        }
    }
}
