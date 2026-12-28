using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;

namespace KagiMio.Desktop.ViewModels;

public sealed partial class VaultViewModel
{
    private readonly HashSet<string> _collapsedFolderKeys = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _collapsedOrgIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _collapsedCollectionKeys = new(StringComparer.OrdinalIgnoreCase);

    private HashSet<string> _selectedFolderSubtreeIds = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string> _selectedCollectionSubtreeIds = new(StringComparer.OrdinalIgnoreCase);
    private string _selectedFolderFullPath = string.Empty;
    private string _selectedOrganizationName = string.Empty;
    private string _selectedCollectionFullPath = string.Empty;

    private List<CoreOrgUserInfo> _cachedOrgUsers = [];
    private List<string> _transferItemIds = [];
    private string? _transferSourceFolderId;
    private string _transferSourceOrgId = string.Empty;
    private string _transferSourceCollectionPath = string.Empty;
    private List<string> _transferSourceSubtreeCollectionIds = [];

    // -------------------------------------------------------------------------
    // Left Tree Navigation State
    // -------------------------------------------------------------------------

    [ObservableProperty]
    private bool _isTypeFiltersExpanded;

    [ObservableProperty]
    private int _personalCount;

    [ObservableProperty]
    private int _unassignedCount;

    [ObservableProperty]
    private string? _selectedFolderId;

    [ObservableProperty]
    private string? _selectedOrganizationId;

    [ObservableProperty]
    private string? _selectedCollectionId;

    public BulkObservableCollection<VaultFolderTreeNode> VisibleFolderNodes { get; } = [];

    public BulkObservableCollection<VaultOrganizationGroupNode> OrganizationGroups { get; } = [];

    public bool HasFolders => _session.Folders.Count > 0;

    public bool HasOrganizations => OrganizationGroups.Count > 0;

    public bool HasWritableOrganizations
    {
        get
        {
            if (_session.Organizations.Count == 0) return false;
            if (_session.Organizations.Any(o => o.CanCreateCollections)) return true;
            var writableIds = GetWritableCollectionOrgIds();
            return _session.Organizations.Any(o => writableIds.Contains(o.Id));
        }
    }

    public bool HasFolderBreadcrumb => SelectedCategory is
        VaultFilterCategory.PersonalVault
        or VaultFilterCategory.UnassignedFolder
        or VaultFilterCategory.Folder
        or VaultFilterCategory.Shared
        or VaultFilterCategory.Organization
        or VaultFilterCategory.Collection;

    public string ActiveBreadcrumbText => SelectedCategory switch
    {
        VaultFilterCategory.PersonalVault => Loc["vault.catPersonal"],
        VaultFilterCategory.UnassignedFolder => Loc["vault.catUnassigned"],
        VaultFilterCategory.Shared => Loc["vault.allSharedLabel"],
        VaultFilterCategory.Folder => string.IsNullOrWhiteSpace(_selectedFolderFullPath) ? Loc["vault.catMyFolders"] : _selectedFolderFullPath,
        VaultFilterCategory.Organization => string.IsNullOrWhiteSpace(_selectedOrganizationName) ? Loc["vault.secShared"] : _selectedOrganizationName,
        VaultFilterCategory.Collection => string.IsNullOrWhiteSpace(_selectedCollectionFullPath)
            ? _selectedOrganizationName
            : (string.IsNullOrWhiteSpace(_selectedOrganizationName)
                ? _selectedCollectionFullPath
                : $"{_selectedOrganizationName} · {_selectedCollectionFullPath}"),
        _ => string.Empty
    };

    public string ActiveBreadcrumbSubtext => SelectedCategory switch
    {
        VaultFilterCategory.PersonalVault => Loc["vault.secPersonal"],
        VaultFilterCategory.UnassignedFolder => Loc["vault.secPersonal"],
        VaultFilterCategory.Shared => Loc["vault.secShared"],
        VaultFilterCategory.Folder => Loc["vault.catMyFolders"],
        VaultFilterCategory.Organization => Loc["vault.orgAllItems"],
        VaultFilterCategory.Collection => Loc["vault.secShared"],
        _ => string.Empty
    };

    // -------------------------------------------------------------------------
    // Selected Item Ownership & Permission State
    // -------------------------------------------------------------------------

    public bool CanEditSelectedItem => SelectedItem is { IsTrashed: false, CanEdit: true };

    public bool IsSelectedItemReadOnly => SelectedItem is { IsTrashed: false, CanEdit: false };

    public bool CanViewSelectedPassword => SelectedItem is null || SelectedItem.CanViewPassword;

    public bool IsSelectedPasswordHidden => SelectedItem is { CanViewPassword: false };

    public bool ShowSelectedItemTotp => SelectedItem is { HasTotp: true, CanViewPassword: true };

    public bool IsSelectedItemPersonal => SelectedItem is { IsPersonal: true };

    public bool IsSelectedItemShared => SelectedItem is { IsPersonal: false };

    public bool CanShareSelectedItem => SelectedItem is { IsTrashed: false, IsPersonal: true } && HasWritableOrganizations;

    public bool CanAdjustSelectedItemCollections => SelectedItem is { IsTrashed: false, IsPersonal: false, CanEdit: true }
        && !string.IsNullOrWhiteSpace(SelectedItem.OrganizationId);

    public bool CanCloneSelectedItemToPersonal => SelectedItem is { IsTrashed: false, IsPersonal: false, CanViewPassword: true };

    public bool CanDuplicateSelectedItem => SelectedItem is { IsTrashed: false, CanViewPassword: true };

    public bool CanRestoreOrDeleteSelectedTrashedItem => SelectedItem is { IsTrashed: true, CanEdit: true };

    public string SelectedItemOwnershipText
    {
        get
        {
            if (SelectedItem is null)
            {
                return string.Empty;
            }

            if (SelectedItem.IsPersonal)
            {
                return Loc["vault.personalVaultName"];
            }

            string orgName = !string.IsNullOrWhiteSpace(SelectedItem.OrganizationName)
                ? SelectedItem.OrganizationName
                : _session.Organizations.FirstOrDefault(o =>
                    string.Equals(o.Id, SelectedItem.OrganizationId, StringComparison.OrdinalIgnoreCase))?.Name
                  ?? Loc["vault.secShared"];

            var colNames = SelectedItem.CollectionIds
                .Select(cid => _session.Collections.FirstOrDefault(c =>
                    string.Equals(c.Id, cid, StringComparison.OrdinalIgnoreCase))?.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            return colNames.Count > 0
                ? $"{orgName} · {string.Join("、", colNames)}"
                : orgName;
        }
    }

    public string SelectedItemFolderText
    {
        get
        {
            if (SelectedItem is null || string.IsNullOrWhiteSpace(SelectedItem.FolderId))
            {
                return Loc["vault.unassignedFolder"];
            }

            if (!string.IsNullOrWhiteSpace(SelectedItem.FolderName))
            {
                return SelectedItem.FolderName;
            }

            return _session.Folders.FirstOrDefault(f =>
                string.Equals(f.Id, SelectedItem.FolderId, StringComparison.OrdinalIgnoreCase))?.Name
                ?? Loc["vault.unassignedFolder"];
        }
    }

    // -------------------------------------------------------------------------
    // Editor Drawer Ownership & Folder State
    // -------------------------------------------------------------------------

    public ObservableCollection<FolderChoiceItem> DraftFolderOptions { get; } = [];

    public ObservableCollection<OrgChoiceItem> DraftOrganizationOptions { get; } = [];

    public ObservableCollection<CollectionCheckItem> DraftCollectionChoices { get; } = [];

    [ObservableProperty]
    private FolderChoiceItem? _selectedDraftFolder;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDraftOrganizationSelected))]
    [NotifyPropertyChangedFor(nameof(ShowDraftCollectionSelector))]
    private OrgChoiceItem? _selectedDraftOrganization;

    [ObservableProperty]
    private bool _draftCanViewPassword = true;

    public bool IsDraftOrganizationSelected => SelectedDraftOrganization is { IsPersonal: false };

    public bool ShowDraftCollectionSelector =>
        (IsCreatingNew && IsDraftOrganizationSelected)
        || (!IsCreatingNew && DraftCollectionChoices.Count > 0);

    public bool ShowDraftOrgPicker => IsCreatingNew && DraftOrganizationOptions.Count > 1;

    partial void OnSelectedDraftOrganizationChanged(OrgChoiceItem? value)
    {
        if (IsCreatingNew)
        {
            PopulateDraftCollectionChoices(value?.OrganizationId, preselectedIds: null);
        }

        OnPropertyChanged(nameof(IsDraftOrganizationSelected));
        OnPropertyChanged(nameof(ShowDraftCollectionSelector));
    }

    // -------------------------------------------------------------------------
    // Tree Context Menu State (In-Window Glass Popup)
    // -------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTreeContextMenuOpen))]
    [NotifyPropertyChangedFor(nameof(IsFolderContextMenu))]
    [NotifyPropertyChangedFor(nameof(IsCollectionContextMenu))]
    [NotifyPropertyChangedFor(nameof(CanRenameOrDeleteMenuFolder))]
    [NotifyPropertyChangedFor(nameof(CanShareMenuFolder))]
    [NotifyPropertyChangedFor(nameof(CanCreateSubCollectionInMenu))]
    [NotifyPropertyChangedFor(nameof(CanManageMenuCollection))]
    private VaultFolderTreeNode? _activeMenuFolderNode;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTreeContextMenuOpen))]
    [NotifyPropertyChangedFor(nameof(IsFolderContextMenu))]
    [NotifyPropertyChangedFor(nameof(IsCollectionContextMenu))]
    [NotifyPropertyChangedFor(nameof(CanRenameOrDeleteMenuFolder))]
    [NotifyPropertyChangedFor(nameof(CanShareMenuFolder))]
    [NotifyPropertyChangedFor(nameof(CanCreateSubCollectionInMenu))]
    [NotifyPropertyChangedFor(nameof(CanManageMenuCollection))]
    private VaultCollectionTreeNode? _activeMenuCollectionNode;

    public bool IsTreeContextMenuOpen => ActiveMenuFolderNode is not null || ActiveMenuCollectionNode is not null;

    public bool IsFolderContextMenu => ActiveMenuFolderNode is not null;

    public bool IsCollectionContextMenu => ActiveMenuCollectionNode is not null;

    public bool CanRenameOrDeleteMenuFolder => ActiveMenuFolderNode is { IsVirtual: false };

    public bool CanShareMenuFolder => ActiveMenuFolderNode is { IsVirtual: false } && HasWritableOrganizations;

    public bool CanCreateSubCollectionInMenu =>
        ActiveMenuCollectionNode is not null && CanCreateCollectionsInOrg(ActiveMenuCollectionNode.OrganizationId);

    public bool CanManageMenuCollection =>
        ActiveMenuCollectionNode is { IsVirtual: false } col
        && (col.Manage || CanManageAllCollectionsInOrg(col.OrganizationId));

    public string ActiveMenuTitle => ActiveMenuFolderNode?.FullPath
        ?? ActiveMenuCollectionNode?.FullPath
        ?? string.Empty;

    // -------------------------------------------------------------------------
    // Modal A: Personal Folder Create / Rename / Delete
    // -------------------------------------------------------------------------

    [ObservableProperty]
    private bool _isFolderDialogOpen;

    [ObservableProperty]
    private bool _isFolderDeleteConfirm;

    [ObservableProperty]
    private bool _isRenamingFolder;

    [ObservableProperty]
    private string _folderDialogTitle = string.Empty;

    [ObservableProperty]
    private string _folderDialogTargetId = string.Empty;

    [ObservableProperty]
    private string _folderDialogTargetPath = string.Empty;

    [ObservableProperty]
    private string _folderDialogName = string.Empty;

    [ObservableProperty]
    private FolderChoiceItem? _selectedFolderParent;

    [ObservableProperty]
    private string? _folderDialogError;

    [ObservableProperty]
    private bool _isFolderDialogBusy;

    public ObservableCollection<FolderChoiceItem> FolderParentOptions { get; } = [];

    public bool ShowFolderNameFields => !IsFolderDeleteConfirm;

    // -------------------------------------------------------------------------
    // Modal B: Cross-Space Transfer Wizard (4 Modes)
    // -------------------------------------------------------------------------

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsShareTransferMode))]
    [NotifyPropertyChangedFor(nameof(IsOrganizeTransferMode))]
    [NotifyPropertyChangedFor(nameof(IsCloneTransferMode))]
    [NotifyPropertyChangedFor(nameof(IsAdjustTransferMode))]
    [NotifyPropertyChangedFor(nameof(ShowTransferOrgPicker))]
    [NotifyPropertyChangedFor(nameof(ShowTransferCollectionCheckList))]
    [NotifyPropertyChangedFor(nameof(ShowTransferParentColPicker))]
    [NotifyPropertyChangedFor(nameof(ShowTransferFolderPicker))]
    [NotifyPropertyChangedFor(nameof(ShowTransferFolderBatchOptions))]
    [NotifyPropertyChangedFor(nameof(TransferPrimaryButtonText))]
    private TransferWizardMode _transferMode = TransferWizardMode.OrganizeToMyFolder;

    [ObservableProperty]
    private bool _isTransferDialogOpen;

    [ObservableProperty]
    private string _transferTitle = string.Empty;

    [ObservableProperty]
    private string _transferSubtitle = string.Empty;

    [ObservableProperty]
    private string _transferNoticeText = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTransferCollectionCheckList))]
    [NotifyPropertyChangedFor(nameof(ShowTransferParentColPicker))]
    [NotifyPropertyChangedFor(nameof(ShowTransferFolderBatchOptions))]
    private bool _isTransferFolderBatch;

    [ObservableProperty]
    private bool _isTransferBusy;

    [ObservableProperty]
    private string? _transferErrorMessage;

    [ObservableProperty]
    private OrgChoiceItem? _selectedTransferOrg;

    [ObservableProperty]
    private CollectionParentChoiceItem? _selectedTransferParentCollection;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTransferCollectionCheckList))]
    [NotifyPropertyChangedFor(nameof(ShowTransferParentColPicker))]
    private bool _transferCreateMatchingSubcollection = true;

    [ObservableProperty]
    private bool _transferDeleteSourceFolderIfEmpty;

    [ObservableProperty]
    private FolderChoiceItem? _selectedTransferFolder;

    [ObservableProperty]
    private bool _transferTrashOriginals;

    [ObservableProperty]
    private bool _canTransferTrashOriginals;

    [ObservableProperty]
    private bool _canMirrorCollectionStructure;

    public ObservableCollection<OrgChoiceItem> TransferTargetOrgs { get; } = [];

    public ObservableCollection<CollectionCheckItem> TransferTargetCollections { get; } = [];

    public ObservableCollection<CollectionParentChoiceItem> TransferTargetParentCollections { get; } = [];

    public ObservableCollection<FolderChoiceItem> TransferTargetFolders { get; } = [];

    public bool IsShareTransferMode => TransferMode == TransferWizardMode.ShareToOrganization;

    public bool IsOrganizeTransferMode => TransferMode == TransferWizardMode.OrganizeToMyFolder;

    public bool IsCloneTransferMode => TransferMode == TransferWizardMode.CloneToPersonal;

    public bool IsAdjustTransferMode => TransferMode == TransferWizardMode.AdjustCollections;

    public bool ShowTransferOrgPicker => IsShareTransferMode;

    public bool ShowTransferFolderBatchOptions => IsShareTransferMode && IsTransferFolderBatch;

    public bool ShowTransferParentColPicker => IsShareTransferMode && IsTransferFolderBatch && TransferCreateMatchingSubcollection;

    public bool ShowTransferCollectionCheckList =>
        IsAdjustTransferMode || (IsShareTransferMode && (!IsTransferFolderBatch || !TransferCreateMatchingSubcollection));

    public bool ShowTransferFolderPicker => IsOrganizeTransferMode || IsCloneTransferMode;

    public string TransferPrimaryButtonText => TransferMode switch
    {
        TransferWizardMode.ShareToOrganization => Loc["transfer.shareBtn"],
        TransferWizardMode.OrganizeToMyFolder => Loc["transfer.organizeBtn"],
        TransferWizardMode.CloneToPersonal => Loc["transfer.cloneBtn"],
        TransferWizardMode.AdjustCollections => Loc["transfer.adjustBtn"],
        _ => Loc["common.save"]
    };

    partial void OnSelectedTransferOrgChanged(OrgChoiceItem? value)
    {
        if (IsShareTransferMode)
        {
            PopulateTransferOrgTargets(value?.OrganizationId);
        }
    }

    // -------------------------------------------------------------------------
    // Modal C: Shared Folder Settings & 5-Level Access Permissions
    // -------------------------------------------------------------------------

    [ObservableProperty]
    private bool _isCollectionAdminOpen;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CollectionAdminTitle))]
    [NotifyPropertyChangedFor(nameof(CanDeleteInCollectionAdmin))]
    private bool _isCreatingCollection;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsCollectionDetailsTab))]
    [NotifyPropertyChangedFor(nameof(IsCollectionAccessTab))]
    private int _collectionAdminTabIndex;

    [ObservableProperty]
    private string _collectionAdminOrgId = string.Empty;

    [ObservableProperty]
    private string _collectionAdminOrgName = string.Empty;

    [ObservableProperty]
    private string _collectionAdminId = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CollectionAdminFullPathPreview))]
    private string _collectionAdminName = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CollectionAdminFullPathPreview))]
    private CollectionParentChoiceItem? _selectedCollectionParent;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CollectionAdminItemCountText))]
    private int _collectionAdminItemCount;

    [ObservableProperty]
    private bool _isCollectionAdminLoading;

    [ObservableProperty]
    private bool _isCollectionAdminSaving;

    [ObservableProperty]
    private string? _collectionAdminError;

    [ObservableProperty]
    private bool _isCollectionDeleteConfirmVisible;

    [ObservableProperty]
    private OrgMemberChoiceItem? _selectedMemberToAdd;

    [ObservableProperty]
    private PermissionLevelOption? _selectedPermissionToAdd;

    public ObservableCollection<CollectionParentChoiceItem> CollectionParentOptions { get; } = [];

    public ObservableCollection<PermissionLevelOption> PermissionLevelOptions { get; } = [];

    public ObservableCollection<OrgMemberChoiceItem> AvailableOrgMembers { get; } = [];

    public ObservableCollection<CollectionMemberRowViewModel> CollectionMembers { get; } = [];

    public string CollectionAdminTitle => IsCreatingCollection
        ? Loc["colAdmin.createTitle"]
        : Loc["colAdmin.editTitle"];

    public bool IsCollectionDetailsTab => CollectionAdminTabIndex == 0;

    public bool IsCollectionAccessTab => CollectionAdminTabIndex == 1;

    public bool CanDeleteInCollectionAdmin => !IsCreatingCollection && !string.IsNullOrWhiteSpace(CollectionAdminId);

    public string CollectionAdminItemCountText => Loc.Format("colAdmin.itemCountFmt", CollectionAdminItemCount);

    public string CollectionAdminFullPathPreview =>
        VaultTreeBuilder.CombinePath(SelectedCollectionParent?.FullPath, CollectionAdminName);

    public bool HasCollectionMembers => CollectionMembers.Count > 0;

    public bool HasAvailableOrgMembers => AvailableOrgMembers.Count > 0;

    // -------------------------------------------------------------------------
    // Initialization & Tree Refresh
    // -------------------------------------------------------------------------

    private void InitializeDirectoryAndPermissions()
    {
        RebuildPermissionLevelOptions();
    }

    private void RefreshDirectoryLocalizedLabels()
    {
        RebuildPermissionLevelOptions();
        RaiseBreadcrumbNotifications();
        RaiseSelectedItemPermissionNotifications();
        OnPropertyChanged(nameof(TransferPrimaryButtonText));
        OnPropertyChanged(nameof(CollectionAdminTitle));
        OnPropertyChanged(nameof(CollectionAdminItemCountText));
    }

    private void RebuildPermissionLevelOptions()
    {
        var previousLevel = SelectedPermissionToAdd?.Level ?? CollectionPermissionLevel.View;
        PermissionLevelOptions.Clear();
        PermissionLevelOptions.Add(new PermissionLevelOption(CollectionPermissionLevel.View, Loc["perm.view"]));
        PermissionLevelOptions.Add(new PermissionLevelOption(CollectionPermissionLevel.ViewHidePasswords, Loc["perm.viewHidePw"]));
        PermissionLevelOptions.Add(new PermissionLevelOption(CollectionPermissionLevel.Edit, Loc["perm.edit"]));
        PermissionLevelOptions.Add(new PermissionLevelOption(CollectionPermissionLevel.EditHidePasswords, Loc["perm.editHidePw"]));
        PermissionLevelOptions.Add(new PermissionLevelOption(CollectionPermissionLevel.Manage, Loc["perm.manage"]));
        SelectedPermissionToAdd = PermissionLevelOptions.FirstOrDefault(p => p.Level == previousLevel)
            ?? PermissionLevelOptions.FirstOrDefault();
    }

    private void RebuildDirectoryTrees()
    {
        RebuildFolderTree();
        RebuildOrganizationGroups();
        OnPropertyChanged(nameof(HasFolders));
        OnPropertyChanged(nameof(HasOrganizations));
        OnPropertyChanged(nameof(HasWritableOrganizations));
        RaiseBreadcrumbNotifications();
        RaiseSelectedItemPermissionNotifications();
    }

    private void RebuildFolderTree()
    {
        // Both tree builders already ignore trashed items.
        var folderNodes = VaultTreeBuilder.BuildFolderTree(_session.Folders, _session.Items, _collapsedFolderKeys);
        foreach (var node in folderNodes)
        {
            node.IsSelected = SelectedCategory == VaultFilterCategory.Folder
                && string.Equals(node.Id, SelectedFolderId, StringComparison.OrdinalIgnoreCase);
            if (node.IsSelected)
            {
                _selectedFolderSubtreeIds = new HashSet<string>(node.DescendantFolderIds, StringComparer.OrdinalIgnoreCase);
                _selectedFolderFullPath = node.FullPath;
            }
        }

        VisibleFolderNodes.ReplaceAll(folderNodes);
    }

    private void RebuildOrganizationGroups()
    {
        var orgGroups = VaultTreeBuilder.BuildOrganizationGroups(
            _session.Organizations,
            _session.Collections,
            _session.Items,
            _collapsedOrgIds,
            _collapsedCollectionKeys);

        foreach (var group in orgGroups)
        {
            group.IsSelected = SelectedCategory == VaultFilterCategory.Organization
                && string.Equals(group.OrganizationId, SelectedOrganizationId, StringComparison.OrdinalIgnoreCase);
            if (group.IsSelected)
            {
                _selectedOrganizationName = group.Name;
            }

            foreach (var col in group.VisibleCollections)
            {
                col.IsSelected = SelectedCategory == VaultFilterCategory.Collection
                    && string.Equals(col.Id, SelectedCollectionId, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(col.OrganizationId, SelectedOrganizationId, StringComparison.OrdinalIgnoreCase);
                if (col.IsSelected)
                {
                    _selectedCollectionSubtreeIds = new HashSet<string>(col.DescendantCollectionIds, StringComparer.OrdinalIgnoreCase);
                    _selectedCollectionFullPath = col.FullPath;
                    _selectedOrganizationName = col.OrganizationName;
                }
            }
        }

        OrganizationGroups.ReplaceAll(orgGroups);
    }

    private void UpdateTreeSelectionVisuals()
    {
        foreach (var node in VisibleFolderNodes)
        {
            node.IsSelected = SelectedCategory == VaultFilterCategory.Folder
                && string.Equals(node.Id, SelectedFolderId, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var group in OrganizationGroups)
        {
            group.IsSelected = SelectedCategory == VaultFilterCategory.Organization
                && string.Equals(group.OrganizationId, SelectedOrganizationId, StringComparison.OrdinalIgnoreCase);
            foreach (var col in group.VisibleCollections)
            {
                col.IsSelected = SelectedCategory == VaultFilterCategory.Collection
                    && string.Equals(col.Id, SelectedCollectionId, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(col.OrganizationId, SelectedOrganizationId, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    private void RaiseBreadcrumbNotifications()
    {
        OnPropertyChanged(nameof(HasFolderBreadcrumb));
        OnPropertyChanged(nameof(ActiveBreadcrumbText));
        OnPropertyChanged(nameof(ActiveBreadcrumbSubtext));
    }

    private void RaiseSelectedItemPermissionNotifications()
    {
        OnPropertyChanged(nameof(CanEditSelectedItem));
        OnPropertyChanged(nameof(IsSelectedItemReadOnly));
        OnPropertyChanged(nameof(CanViewSelectedPassword));
        OnPropertyChanged(nameof(IsSelectedPasswordHidden));
        OnPropertyChanged(nameof(ShowSelectedItemTotp));
        OnPropertyChanged(nameof(IsSelectedItemPersonal));
        OnPropertyChanged(nameof(IsSelectedItemShared));
        OnPropertyChanged(nameof(CanShareSelectedItem));
        OnPropertyChanged(nameof(CanAdjustSelectedItemCollections));
        OnPropertyChanged(nameof(CanCloneSelectedItemToPersonal));
        OnPropertyChanged(nameof(CanDuplicateSelectedItem));
        OnPropertyChanged(nameof(CanRestoreOrDeleteSelectedTrashedItem));
        OnPropertyChanged(nameof(SelectedItemOwnershipText));
        OnPropertyChanged(nameof(SelectedItemFolderText));
    }

    private bool DismissDirectoryModals()
    {
        if (IsTreeContextMenuOpen)
        {
            CloseTreeContextMenu();
            return true;
        }

        if (IsCollectionAdminOpen)
        {
            CloseCollectionAdmin();
            return true;
        }

        if (IsTransferDialogOpen)
        {
            CloseTransferDialog();
            return true;
        }

        if (IsFolderDialogOpen)
        {
            CloseFolderDialog();
            return true;
        }

        return false;
    }

    private void ClearDirectoryModalState()
    {
        CloseTreeContextMenu();
        IsFolderDialogOpen = false;
        IsTransferDialogOpen = false;
        IsCollectionAdminOpen = false;
        VisibleFolderNodes.Clear();
        OrganizationGroups.Clear();
        DraftFolderOptions.Clear();
        DraftOrganizationOptions.Clear();
        DraftCollectionChoices.Clear();
        TransferTargetOrgs.Clear();
        TransferTargetCollections.Clear();
        TransferTargetParentCollections.Clear();
        TransferTargetFolders.Clear();
        CollectionMembers.Clear();
        AvailableOrgMembers.Clear();
        SelectedFolderId = null;
        SelectedOrganizationId = null;
        SelectedCollectionId = null;
        _selectedFolderSubtreeIds.Clear();
        _selectedCollectionSubtreeIds.Clear();
        OnPropertyChanged(nameof(HasFolders));
        OnPropertyChanged(nameof(HasOrganizations));
        OnPropertyChanged(nameof(HasWritableOrganizations));
        RaiseBreadcrumbNotifications();
        RaiseSelectedItemPermissionNotifications();
    }

    // -------------------------------------------------------------------------
    // Left Tree Navigation Commands
    // -------------------------------------------------------------------------

    [RelayCommand]
    private void ToggleTypeFilters()
    {
        IsTypeFiltersExpanded = !IsTypeFiltersExpanded;
    }

    [RelayCommand]
    private void ClearDirectorySelection()
    {
        SelectedFolderId = null;
        SelectedOrganizationId = null;
        SelectedCollectionId = null;
        _selectedFolderSubtreeIds.Clear();
        _selectedCollectionSubtreeIds.Clear();
        _selectedFolderFullPath = string.Empty;
        _selectedOrganizationName = string.Empty;
        _selectedCollectionFullPath = string.Empty;
        SelectDirectoryCategory(VaultFilterCategory.All);
    }

    private void SelectDirectoryCategory(VaultFilterCategory category)
    {
        if (SelectedCategory != category)
        {
            // The generated property setter runs the same updates in OnSelectedCategoryChanged.
            SelectedCategory = category;
            return;
        }

        UpdateTreeSelectionVisuals();
        RaiseBreadcrumbNotifications();
        ApplyFilter();
    }

    [RelayCommand]
    private void SelectFolderNode(VaultFolderTreeNode? node)
    {
        if (node is null)
        {
            return;
        }

        SelectedFolderId = node.Id;
        _selectedFolderFullPath = node.FullPath;
        _selectedFolderSubtreeIds = new HashSet<string>(node.DescendantFolderIds, StringComparer.OrdinalIgnoreCase);

        SelectedOrganizationId = null;
        SelectedCollectionId = null;
        _selectedCollectionSubtreeIds.Clear();
        _selectedOrganizationName = string.Empty;
        _selectedCollectionFullPath = string.Empty;

        SelectDirectoryCategory(VaultFilterCategory.Folder);
    }

    [RelayCommand]
    private void ToggleFolderExpand(VaultFolderTreeNode? node)
    {
        if (node is null || !node.HasChildren)
        {
            return;
        }

        if (!_collapsedFolderKeys.Add(node.TreeKey))
        {
            _collapsedFolderKeys.Remove(node.TreeKey);
        }

        RebuildFolderTree();
    }

    [RelayCommand]
    private void SelectOrganizationGroup(VaultOrganizationGroupNode? org)
    {
        if (org is null)
        {
            return;
        }

        SelectedOrganizationId = org.OrganizationId;
        _selectedOrganizationName = org.Name;
        SelectedCollectionId = null;
        _selectedCollectionSubtreeIds.Clear();
        _selectedCollectionFullPath = string.Empty;

        SelectedFolderId = null;
        _selectedFolderSubtreeIds.Clear();
        _selectedFolderFullPath = string.Empty;

        SelectDirectoryCategory(VaultFilterCategory.Organization);
    }

    [RelayCommand]
    private void ToggleOrganizationExpand(VaultOrganizationGroupNode? org)
    {
        if (org is null)
        {
            return;
        }

        if (!_collapsedOrgIds.Add(org.OrganizationId))
        {
            _collapsedOrgIds.Remove(org.OrganizationId);
        }

        RebuildOrganizationGroups();
    }

    [RelayCommand]
    private void SelectCollectionNode(VaultCollectionTreeNode? col)
    {
        if (col is null)
        {
            return;
        }

        SelectedOrganizationId = col.OrganizationId;
        _selectedOrganizationName = col.OrganizationName;
        SelectedCollectionId = col.Id;
        _selectedCollectionFullPath = col.FullPath;
        _selectedCollectionSubtreeIds = new HashSet<string>(col.DescendantCollectionIds, StringComparer.OrdinalIgnoreCase);

        SelectedFolderId = null;
        _selectedFolderSubtreeIds.Clear();
        _selectedFolderFullPath = string.Empty;

        SelectDirectoryCategory(VaultFilterCategory.Collection);
    }

    [RelayCommand]
    private void ToggleCollectionExpand(VaultCollectionTreeNode? col)
    {
        if (col is null || !col.HasChildren)
        {
            return;
        }

        if (!_collapsedCollectionKeys.Add(col.TreeKey))
        {
            _collapsedCollectionKeys.Remove(col.TreeKey);
        }

        RebuildOrganizationGroups();
    }

    // -------------------------------------------------------------------------
    // Tree Context Menu Commands
    // -------------------------------------------------------------------------

    public void OpenFolderContextMenu(VaultFolderTreeNode node)
    {
        ActiveMenuCollectionNode = null;
        ActiveMenuFolderNode = node;
        OnPropertyChanged(nameof(ActiveMenuTitle));
    }

    public void OpenCollectionContextMenu(VaultCollectionTreeNode node)
    {
        ActiveMenuFolderNode = null;
        ActiveMenuCollectionNode = node;
        OnPropertyChanged(nameof(ActiveMenuTitle));
    }

    [RelayCommand]
    private void CloseTreeContextMenu()
    {
        ActiveMenuFolderNode = null;
        ActiveMenuCollectionNode = null;
        OnPropertyChanged(nameof(ActiveMenuTitle));
    }

    // -------------------------------------------------------------------------
    // Editor Drawer Folder & Ownership Helpers
    // -------------------------------------------------------------------------

    private void PrepareEditorDirectoryChoicesForNew()
    {
        DraftCanViewPassword = true;
        PopulateFolderChoices(DraftFolderOptions, includeUnassigned: true);

        string? preferredFolderId = SelectedCategory == VaultFilterCategory.Folder
            && !string.IsNullOrWhiteSpace(SelectedFolderId)
            && !SelectedFolderId.StartsWith("virtual:", StringComparison.Ordinal)
            ? SelectedFolderId
            : null;
        SelectedDraftFolder = DraftFolderOptions.FirstOrDefault(f =>
                string.Equals(f.FolderId, preferredFolderId, StringComparison.OrdinalIgnoreCase))
            ?? DraftFolderOptions.FirstOrDefault();

        DraftOrganizationOptions.Clear();
        DraftOrganizationOptions.Add(new OrgChoiceItem(string.Empty, Loc["vault.personalVaultName"], false, false));
        foreach (var org in GetWritableOrganizations())
        {
            DraftOrganizationOptions.Add(org);
        }

        OrgChoiceItem? preferredOrg = null;
        IReadOnlyList<string>? preselectedCols = null;

        if (SelectedCategory == VaultFilterCategory.Collection
            && !string.IsNullOrWhiteSpace(SelectedOrganizationId)
            && !string.IsNullOrWhiteSpace(SelectedCollectionId))
        {
            preferredOrg = DraftOrganizationOptions.FirstOrDefault(o =>
                string.Equals(o.OrganizationId, SelectedOrganizationId, StringComparison.OrdinalIgnoreCase));
            var activeCol = _session.Collections.FirstOrDefault(c =>
                string.Equals(c.Id, SelectedCollectionId, StringComparison.OrdinalIgnoreCase) && c.CanEdit);
            if (activeCol is not null)
            {
                preselectedCols = [activeCol.Id];
            }
        }
        else if (SelectedCategory == VaultFilterCategory.Organization
            && !string.IsNullOrWhiteSpace(SelectedOrganizationId))
        {
            preferredOrg = DraftOrganizationOptions.FirstOrDefault(o =>
                string.Equals(o.OrganizationId, SelectedOrganizationId, StringComparison.OrdinalIgnoreCase));
        }

        SelectedDraftOrganization = preferredOrg ?? DraftOrganizationOptions[0];
        PopulateDraftCollectionChoices(SelectedDraftOrganization.OrganizationId, preselectedCols);

        OnPropertyChanged(nameof(ShowDraftOrgPicker));
        OnPropertyChanged(nameof(IsDraftOrganizationSelected));
        OnPropertyChanged(nameof(ShowDraftCollectionSelector));
    }

    private void PrepareEditorDirectoryChoicesForEdit(VaultItemModel item)
    {
        DraftCanViewPassword = item.CanViewPassword;
        PopulateFolderChoices(DraftFolderOptions, includeUnassigned: true);
        SelectedDraftFolder = DraftFolderOptions.FirstOrDefault(f =>
                string.Equals(f.FolderId, item.FolderId, StringComparison.OrdinalIgnoreCase))
            ?? DraftFolderOptions.FirstOrDefault();

        DraftOrganizationOptions.Clear();
        if (item.IsPersonal)
        {
            DraftOrganizationOptions.Add(new OrgChoiceItem(string.Empty, Loc["vault.personalVaultName"], false, false));
            SelectedDraftOrganization = DraftOrganizationOptions[0];
            DraftCollectionChoices.Clear();
        }
        else
        {
            string orgId = item.OrganizationId ?? string.Empty;
            string orgName = !string.IsNullOrWhiteSpace(item.OrganizationName)
                ? item.OrganizationName
                : _session.Organizations.FirstOrDefault(o =>
                    string.Equals(o.Id, orgId, StringComparison.OrdinalIgnoreCase))?.Name
                  ?? Loc["vault.secShared"];
            DraftOrganizationOptions.Add(new OrgChoiceItem(orgId, orgName, false, false));
            SelectedDraftOrganization = DraftOrganizationOptions[0];
            PopulateDraftCollectionChoices(orgId, item.CollectionIds);
        }

        OnPropertyChanged(nameof(ShowDraftOrgPicker));
        OnPropertyChanged(nameof(IsDraftOrganizationSelected));
        OnPropertyChanged(nameof(ShowDraftCollectionSelector));
    }

    private void PopulateDraftCollectionChoices(string? organizationId, IReadOnlyList<string>? preselectedIds)
    {
        DraftCollectionChoices.Clear();
        if (string.IsNullOrWhiteSpace(organizationId))
        {
            return;
        }

        var selectedSet = preselectedIds is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(preselectedIds, StringComparer.OrdinalIgnoreCase);

        var cols = _session.Collections
            .Where(c => string.Equals(c.OrganizationId, organizationId, StringComparison.OrdinalIgnoreCase) && c.CanEdit)
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var col in cols)
        {
            bool selected = selectedSet.Contains(col.Id);
            DraftCollectionChoices.Add(new CollectionCheckItem(
                col.Id,
                col.OrganizationId,
                col.Name,
                GetPermissionLabel(col.PermissionLevel),
                col.CanEdit,
                selected));
        }

        if (IsCreatingNew && DraftCollectionChoices.Count == 1 && !DraftCollectionChoices[0].IsSelected)
        {
            DraftCollectionChoices[0].IsSelected = true;
        }
    }

    // -------------------------------------------------------------------------
    // Modal A: Personal Folder CRUD Commands
    // -------------------------------------------------------------------------

    [RelayCommand]
    private void OpenCreateFolderDialog()
    {
        CloseTreeContextMenu();
        OpenCreateFolderWithParent(null);
    }

    [RelayCommand]
    private void OpenCreateSubfolderDialog(VaultFolderTreeNode? parentNode)
    {
        var node = parentNode ?? ActiveMenuFolderNode;
        CloseTreeContextMenu();
        OpenCreateFolderWithParent(node?.FullPath);
    }

    private void OpenCreateFolderWithParent(string? parentFullPath)
    {
        IsFolderDeleteConfirm = false;
        IsRenamingFolder = false;
        FolderDialogTitle = Loc["folder.createTitle"];
        FolderDialogTargetId = string.Empty;
        FolderDialogTargetPath = string.Empty;
        FolderDialogName = string.Empty;
        FolderDialogError = null;
        IsFolderDialogBusy = false;

        PopulateFolderParentOptions(excludeFolderPathPrefix: null);
        SelectedFolderParent = string.IsNullOrWhiteSpace(parentFullPath)
            ? FolderParentOptions.FirstOrDefault()
            : FolderParentOptions.FirstOrDefault(p =>
                string.Equals(p.FullPath, parentFullPath, StringComparison.OrdinalIgnoreCase))
              ?? new FolderChoiceItem(null, parentFullPath, parentFullPath);

        if (SelectedFolderParent is not null && !FolderParentOptions.Contains(SelectedFolderParent))
        {
            FolderParentOptions.Add(SelectedFolderParent);
        }

        OnPropertyChanged(nameof(ShowFolderNameFields));
        IsFolderDialogOpen = true;
    }

    [RelayCommand]
    private void OpenRenameFolderDialog(VaultFolderTreeNode? nodeArg)
    {
        var node = nodeArg ?? ActiveMenuFolderNode;
        CloseTreeContextMenu();
        if (node is null || node.IsVirtual)
        {
            return;
        }

        IsFolderDeleteConfirm = false;
        IsRenamingFolder = true;
        FolderDialogTitle = Loc["folder.renameTitle"];
        FolderDialogTargetId = node.Id;
        FolderDialogTargetPath = node.FullPath;
        FolderDialogError = null;
        IsFolderDialogBusy = false;

        var (parentPath, leaf) = VaultTreeBuilder.SplitParentAndLeaf(node.FullPath);
        FolderDialogName = leaf;

        PopulateFolderParentOptions(excludeFolderPathPrefix: node.FullPath);
        SelectedFolderParent = string.IsNullOrWhiteSpace(parentPath)
            ? FolderParentOptions.FirstOrDefault()
            : FolderParentOptions.FirstOrDefault(p =>
                string.Equals(p.FullPath, parentPath, StringComparison.OrdinalIgnoreCase))
              ?? FolderParentOptions.FirstOrDefault();

        OnPropertyChanged(nameof(ShowFolderNameFields));
        IsFolderDialogOpen = true;
    }

    [RelayCommand]
    private void OpenDeleteFolderDialog(VaultFolderTreeNode? nodeArg)
    {
        var node = nodeArg ?? ActiveMenuFolderNode;
        CloseTreeContextMenu();
        if (node is null || node.IsVirtual)
        {
            return;
        }

        IsFolderDeleteConfirm = true;
        IsRenamingFolder = false;
        FolderDialogTitle = Loc["folder.deleteTitle"];
        FolderDialogTargetId = node.Id;
        FolderDialogTargetPath = node.FullPath;
        FolderDialogName = node.Name;
        FolderDialogError = null;
        IsFolderDialogBusy = false;

        OnPropertyChanged(nameof(ShowFolderNameFields));
        IsFolderDialogOpen = true;
    }

    [RelayCommand]
    private void CloseFolderDialog()
    {
        IsFolderDialogOpen = false;
        FolderDialogError = null;
        IsFolderDialogBusy = false;
    }

    [RelayCommand]
    private async Task ConfirmFolderDialogAsync()
    {
        if (IsFolderDialogBusy)
        {
            return;
        }

        FolderDialogError = null;

        if (IsFolderDeleteConfirm)
        {
            IsFolderDialogBusy = true;
            try
            {
                var delRes = await _session.DeleteFolderAsync(FolderDialogTargetId);
                if (!delRes.Ok)
                {
                    FolderDialogError = MapFriendlyDirectoryError(delRes.ErrorCode, "vault.errActionFailed");
                    return;
                }

                if (string.Equals(SelectedFolderId, FolderDialogTargetId, StringComparison.OrdinalIgnoreCase))
                {
                    ClearDirectorySelection();
                }

                IsFolderDialogOpen = false;
                NotifyToast(Loc["toast.folderDeleted"]);
            }
            finally
            {
                IsFolderDialogBusy = false;
            }

            return;
        }

        string combined = VaultTreeBuilder.CombinePath(SelectedFolderParent?.FullPath, FolderDialogName);
        if (string.IsNullOrWhiteSpace(combined))
        {
            FolderDialogError = Loc["folder.errEmptyName"];
            return;
        }

        IsFolderDialogBusy = true;
        try
        {
            if (IsRenamingFolder)
            {
                var res = await _session.RenameFolderAsync(FolderDialogTargetId, combined);
                if (!res.Ok)
                {
                    FolderDialogError = MapFriendlyDirectoryError(res.ErrorCode, "vault.errActionFailed");
                    return;
                }

                IsFolderDialogOpen = false;
                NotifyToast(Loc["toast.folderRenamed"]);
            }
            else
            {
                var res = await _session.CreateFolderAsync(combined);
                if (!res.Ok)
                {
                    FolderDialogError = MapFriendlyDirectoryError(res.ErrorCode, "vault.errActionFailed");
                    return;
                }

                IsFolderDialogOpen = false;
                NotifyToast(Loc["toast.folderCreated"]);
            }
        }
        finally
        {
            IsFolderDialogBusy = false;
        }
    }

    private void PopulateFolderParentOptions(string? excludeFolderPathPrefix)
    {
        FolderParentOptions.Clear();
        FolderParentOptions.Add(new FolderChoiceItem(null, Loc["folder.parentNone"], string.Empty));

        string? normExclude = string.IsNullOrWhiteSpace(excludeFolderPathPrefix)
            ? null
            : VaultTreeBuilder.CombinePath(null, excludeFolderPathPrefix);
        string? excludeChildPrefix = normExclude is null ? null : normExclude + "/";

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in _session.Folders.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            string norm = VaultTreeBuilder.CombinePath(null, folder.Name);
            if (string.IsNullOrWhiteSpace(norm) || !seen.Add(norm))
            {
                continue;
            }

            if (normExclude is not null
                && (string.Equals(norm, normExclude, StringComparison.OrdinalIgnoreCase)
                    || norm.StartsWith(excludeChildPrefix!, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            FolderParentOptions.Add(new FolderChoiceItem(folder.Id, norm, norm));
        }
    }

    // -------------------------------------------------------------------------
    // Modal B: 4-Mode Cross-Space Transfer Wizard Commands
    // -------------------------------------------------------------------------

    [RelayCommand]
    private void OpenShareFolderWizard(VaultFolderTreeNode? nodeArg)
    {
        var node = nodeArg ?? ActiveMenuFolderNode;
        CloseTreeContextMenu();
        if (node is null || node.IsVirtual)
        {
            return;
        }

        var writableOrgs = GetWritableOrganizations();
        if (writableOrgs.Count == 0)
        {
            NotifyToast(Loc["transfer.errNoTargetOrg"]);
            return;
        }

        var subtreeSet = new HashSet<string>(node.DescendantFolderIds, StringComparer.OrdinalIgnoreCase);
        var personalIds = _session.Items
            .Where(i => !i.IsTrashed
                && i.IsPersonal
                && !string.IsNullOrWhiteSpace(i.FolderId)
                && subtreeSet.Contains(i.FolderId))
            .Select(i => i.Id)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        TransferMode = TransferWizardMode.ShareToOrganization;
        IsTransferFolderBatch = true;
        _transferSourceFolderId = node.Id;
        _transferItemIds = personalIds;
        _transferSourceOrgId = string.Empty;
        _transferSourceCollectionPath = string.Empty;
        _transferSourceSubtreeCollectionIds.Clear();

        TransferTitle = Loc["transfer.shareTitle"];
        TransferSubtitle = $"{node.FullPath} · {Loc.Format("transfer.summaryItemsFmt", personalIds.Count)}";
        TransferNoticeText = Loc["transfer.shareFolderNotice"];
        TransferErrorMessage = null;
        TransferCreateMatchingSubcollection = true;
        TransferDeleteSourceFolderIfEmpty = false;
        CanTransferTrashOriginals = false;
        CanMirrorCollectionStructure = false;

        TransferTargetOrgs.Clear();
        foreach (var org in writableOrgs)
        {
            TransferTargetOrgs.Add(org);
        }

        SelectedTransferOrg = TransferTargetOrgs.FirstOrDefault();
        PopulateTransferOrgTargets(SelectedTransferOrg?.OrganizationId);
        IsTransferDialogOpen = true;
    }

    [RelayCommand]
    private void OpenShareItemWizard()
    {
        if (SelectedItem is null || SelectedItem.IsTrashed || !SelectedItem.IsPersonal)
        {
            return;
        }

        var writableOrgs = GetWritableOrganizations();
        if (writableOrgs.Count == 0)
        {
            NotifyToast(Loc["transfer.errNoTargetOrg"]);
            return;
        }

        TransferMode = TransferWizardMode.ShareToOrganization;
        IsTransferFolderBatch = false;
        _transferSourceFolderId = null;
        _transferItemIds = [SelectedItem.Id];
        _transferSourceOrgId = string.Empty;
        _transferSourceCollectionPath = string.Empty;
        _transferSourceSubtreeCollectionIds.Clear();

        TransferTitle = Loc["transfer.shareTitle"];
        TransferSubtitle = SelectedItem.Name;
        TransferNoticeText = Loc["transfer.shareItemNotice"];
        TransferErrorMessage = null;
        TransferCreateMatchingSubcollection = false;
        TransferDeleteSourceFolderIfEmpty = false;
        CanTransferTrashOriginals = false;
        CanMirrorCollectionStructure = false;

        TransferTargetOrgs.Clear();
        foreach (var org in writableOrgs)
        {
            TransferTargetOrgs.Add(org);
        }

        SelectedTransferOrg = TransferTargetOrgs.FirstOrDefault();
        PopulateTransferOrgTargets(SelectedTransferOrg?.OrganizationId);
        IsTransferDialogOpen = true;
    }

    [RelayCommand]
    private void OpenOrganizeCollectionWizard(VaultCollectionTreeNode? nodeArg)
    {
        var node = nodeArg ?? ActiveMenuCollectionNode;
        CloseTreeContextMenu();
        if (node is null)
        {
            return;
        }

        var colSet = new HashSet<string>(node.DescendantCollectionIds, StringComparer.OrdinalIgnoreCase);
        var itemIds = _session.Items
            .Where(i => !i.IsTrashed && i.CollectionIds.Any(cid => colSet.Contains(cid)))
            .Select(i => i.Id)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        TransferMode = TransferWizardMode.OrganizeToMyFolder;
        IsTransferFolderBatch = true;
        _transferSourceFolderId = null;
        _transferItemIds = itemIds;
        _transferSourceOrgId = node.OrganizationId;
        _transferSourceCollectionPath = node.FullPath;
        _transferSourceSubtreeCollectionIds = node.DescendantCollectionIds.ToList();

        TransferTitle = Loc["transfer.organizeTitle"];
        TransferSubtitle = $"{node.FullPath} · {Loc.Format("transfer.summaryItemsFmt", itemIds.Count)}";
        TransferNoticeText = Loc["transfer.organizeNotice"];
        TransferErrorMessage = null;
        CanTransferTrashOriginals = false;
        CanMirrorCollectionStructure = node.DescendantCollectionIds.Count > 0;

        PopulateFolderChoices(TransferTargetFolders, includeUnassigned: true);
        SelectedTransferFolder = TransferTargetFolders.FirstOrDefault();
        IsTransferDialogOpen = true;
    }

    [RelayCommand]
    private void OpenOrganizeItemWizard()
    {
        if (SelectedItem is null || SelectedItem.IsTrashed)
        {
            return;
        }

        TransferMode = TransferWizardMode.OrganizeToMyFolder;
        IsTransferFolderBatch = false;
        _transferSourceFolderId = null;
        _transferItemIds = [SelectedItem.Id];
        _transferSourceOrgId = string.Empty;
        _transferSourceCollectionPath = string.Empty;
        _transferSourceSubtreeCollectionIds.Clear();

        TransferTitle = Loc["transfer.organizeTitle"];
        TransferSubtitle = SelectedItem.Name;
        TransferNoticeText = Loc["transfer.organizeNotice"];
        TransferErrorMessage = null;
        CanTransferTrashOriginals = false;
        CanMirrorCollectionStructure = false;

        PopulateFolderChoices(TransferTargetFolders, includeUnassigned: true);
        SelectedTransferFolder = TransferTargetFolders.FirstOrDefault(f =>
                string.Equals(f.FolderId, SelectedItem.FolderId, StringComparison.OrdinalIgnoreCase))
            ?? TransferTargetFolders.FirstOrDefault();
        IsTransferDialogOpen = true;
    }

    [RelayCommand]
    private void OpenCloneCollectionWizard(VaultCollectionTreeNode? nodeArg)
    {
        var node = nodeArg ?? ActiveMenuCollectionNode;
        CloseTreeContextMenu();
        if (node is null)
        {
            return;
        }

        var colSet = new HashSet<string>(node.DescendantCollectionIds, StringComparer.OrdinalIgnoreCase);
        var eligible = _session.Items
            .Where(i => !i.IsTrashed
                && !i.IsPersonal
                && i.CanViewPassword
                && i.CollectionIds.Any(cid => colSet.Contains(cid)))
            .ToList();

        if (eligible.Count == 0)
        {
            NotifyToast(Loc["perm.hiddenPwNotice"]);
            return;
        }

        TransferMode = TransferWizardMode.CloneToPersonal;
        IsTransferFolderBatch = true;
        _transferSourceFolderId = null;
        _transferItemIds = eligible.Select(i => i.Id).Distinct(StringComparer.Ordinal).ToList();
        _transferSourceOrgId = node.OrganizationId;
        _transferSourceCollectionPath = node.FullPath;
        _transferSourceSubtreeCollectionIds = node.DescendantCollectionIds.ToList();

        TransferTitle = Loc["transfer.cloneTitle"];
        TransferSubtitle = $"{node.FullPath} · {Loc.Format("transfer.summaryItemsFmt", _transferItemIds.Count)}";
        TransferNoticeText = Loc["transfer.cloneNotice"];
        TransferErrorMessage = null;
        TransferTrashOriginals = false;
        CanTransferTrashOriginals = eligible.All(i => i.CanEdit);
        CanMirrorCollectionStructure = false;

        PopulateFolderChoices(TransferTargetFolders, includeUnassigned: true);
        SelectedTransferFolder = TransferTargetFolders.FirstOrDefault();
        IsTransferDialogOpen = true;
    }

    [RelayCommand]
    private void OpenCloneItemWizard()
    {
        if (SelectedItem is null || SelectedItem.IsTrashed || SelectedItem.IsPersonal)
        {
            return;
        }

        if (!SelectedItem.CanViewPassword)
        {
            NotifyToast(Loc["perm.hiddenPwNotice"]);
            return;
        }

        TransferMode = TransferWizardMode.CloneToPersonal;
        IsTransferFolderBatch = false;
        _transferSourceFolderId = null;
        _transferItemIds = [SelectedItem.Id];
        _transferSourceOrgId = SelectedItem.OrganizationId ?? string.Empty;
        _transferSourceCollectionPath = string.Empty;
        _transferSourceSubtreeCollectionIds.Clear();

        TransferTitle = Loc["transfer.cloneTitle"];
        TransferSubtitle = SelectedItem.Name;
        TransferNoticeText = Loc["transfer.cloneNotice"];
        TransferErrorMessage = null;
        TransferTrashOriginals = false;
        CanTransferTrashOriginals = SelectedItem.CanEdit;
        CanMirrorCollectionStructure = false;

        PopulateFolderChoices(TransferTargetFolders, includeUnassigned: true);
        SelectedTransferFolder = TransferTargetFolders.FirstOrDefault(f =>
                string.Equals(f.FolderId, SelectedItem.FolderId, StringComparison.OrdinalIgnoreCase))
            ?? TransferTargetFolders.FirstOrDefault();
        IsTransferDialogOpen = true;
    }

    [RelayCommand]
    private void OpenAdjustItemCollectionsWizard()
    {
        if (SelectedItem is null
            || SelectedItem.IsTrashed
            || SelectedItem.IsPersonal
            || string.IsNullOrWhiteSpace(SelectedItem.OrganizationId))
        {
            return;
        }

        if (!SelectedItem.CanEdit)
        {
            NotifyToast(Loc["err.permissionDenied"]);
            return;
        }

        TransferMode = TransferWizardMode.AdjustCollections;
        IsTransferFolderBatch = false;
        _transferSourceFolderId = null;
        _transferItemIds = [SelectedItem.Id];
        _transferSourceOrgId = SelectedItem.OrganizationId;
        _transferSourceCollectionPath = string.Empty;
        _transferSourceSubtreeCollectionIds.Clear();

        TransferTitle = Loc["transfer.adjustTitle"];
        TransferSubtitle = SelectedItem.Name;
        TransferNoticeText = Loc["transfer.adjustNotice"];
        TransferErrorMessage = null;
        CanTransferTrashOriginals = false;
        CanMirrorCollectionStructure = false;

        var selectedSet = new HashSet<string>(SelectedItem.CollectionIds, StringComparer.OrdinalIgnoreCase);
        TransferTargetCollections.Clear();
        foreach (var col in _session.Collections
            .Where(c => string.Equals(c.OrganizationId, SelectedItem.OrganizationId, StringComparison.OrdinalIgnoreCase) && c.CanEdit)
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            TransferTargetCollections.Add(new CollectionCheckItem(
                col.Id,
                col.OrganizationId,
                col.Name,
                GetPermissionLabel(col.PermissionLevel),
                col.CanEdit,
                selectedSet.Contains(col.Id)));
        }

        IsTransferDialogOpen = true;
    }

    [RelayCommand]
    private async Task MirrorCollectionDirectAsync(VaultCollectionTreeNode? nodeArg)
    {
        var node = nodeArg ?? ActiveMenuCollectionNode;
        CloseTreeContextMenu();
        if (node is null || node.DescendantCollectionIds.Count == 0)
        {
            return;
        }

        var res = await _session.MirrorCollectionSubtreeToFoldersAsync(
            node.OrganizationId,
            node.FullPath,
            node.DescendantCollectionIds);

        NotifyToast(res.Ok
            ? Loc["toast.mirroredToFolders"]
            : MapFriendlyDirectoryError(res.ErrorCode, "vault.errActionFailed"));
    }

    [RelayCommand]
    private async Task MirrorCollectionStructureAsync()
    {
        if (IsTransferBusy || _transferSourceSubtreeCollectionIds.Count == 0)
        {
            return;
        }

        TransferErrorMessage = null;
        IsTransferBusy = true;
        try
        {
            var res = await _session.MirrorCollectionSubtreeToFoldersAsync(
                _transferSourceOrgId,
                _transferSourceCollectionPath,
                _transferSourceSubtreeCollectionIds);
            if (!res.Ok)
            {
                TransferErrorMessage = MapFriendlyDirectoryError(res.ErrorCode, "vault.errActionFailed");
                return;
            }

            IsTransferDialogOpen = false;
            NotifyToast(Loc["toast.mirroredToFolders"]);
        }
        finally
        {
            IsTransferBusy = false;
        }
    }

    [RelayCommand]
    private void CloseTransferDialog()
    {
        IsTransferDialogOpen = false;
        TransferErrorMessage = null;
        IsTransferBusy = false;
    }

    [RelayCommand]
    private async Task ExecuteTransferAsync()
    {
        if (IsTransferBusy)
        {
            return;
        }

        TransferErrorMessage = null;
        IsTransferBusy = true;
        try
        {
            switch (TransferMode)
            {
                case TransferWizardMode.ShareToOrganization:
                    await ExecuteShareToOrganizationAsync();
                    break;

                case TransferWizardMode.OrganizeToMyFolder:
                    await ExecuteOrganizeToMyFolderAsync();
                    break;

                case TransferWizardMode.CloneToPersonal:
                    await ExecuteCloneToPersonalAsync();
                    break;

                case TransferWizardMode.AdjustCollections:
                    await ExecuteAdjustCollectionsAsync();
                    break;
            }
        }
        finally
        {
            IsTransferBusy = false;
        }
    }

    private async Task ExecuteShareToOrganizationAsync()
    {
        if (SelectedTransferOrg is null || string.IsNullOrWhiteSpace(SelectedTransferOrg.OrganizationId))
        {
            TransferErrorMessage = Loc["transfer.errNoTargetOrg"];
            return;
        }

        if (IsTransferFolderBatch && !string.IsNullOrWhiteSpace(_transferSourceFolderId))
        {
            if (TransferCreateMatchingSubcollection)
            {
                var res = await _session.ShareFolderToOrganizationAsync(
                    _transferSourceFolderId,
                    SelectedTransferOrg.OrganizationId,
                    SelectedTransferParentCollection?.CollectionId,
                    createMatchingSubcollection: true,
                    deleteSourceFolderIfEmpty: TransferDeleteSourceFolderIfEmpty);

                if (!res.Ok)
                {
                    TransferErrorMessage = MapFriendlyDirectoryError(res.ErrorCode, "vault.errActionFailed");
                    return;
                }

                IsTransferDialogOpen = false;
                NotifyToast(Loc["toast.sharedToOrg"]);
                return;
            }

            var chosenColIds = TransferTargetCollections
                .Where(c => c.IsSelected)
                .Select(c => c.CollectionId)
                .ToList();

            if (chosenColIds.Count == 0)
            {
                TransferErrorMessage = Loc["transfer.errSelectCollection"];
                return;
            }

            if (_transferItemIds.Count > 0)
            {
                var shareRes = await _session.ShareItemsToOrganizationAsync(
                    _transferItemIds,
                    SelectedTransferOrg.OrganizationId,
                    chosenColIds);
                if (!shareRes.Ok)
                {
                    TransferErrorMessage = MapFriendlyDirectoryError(shareRes.ErrorCode, "vault.errActionFailed");
                    return;
                }
            }

            if (TransferDeleteSourceFolderIfEmpty)
            {
                bool stillUsed = _session.Items.Any(i =>
                    string.Equals(i.FolderId, _transferSourceFolderId, StringComparison.OrdinalIgnoreCase));
                if (!stillUsed)
                {
                    _ = await _session.DeleteFolderAsync(_transferSourceFolderId);
                }
            }

            IsTransferDialogOpen = false;
            NotifyToast(Loc["toast.sharedToOrg"]);
            return;
        }

        if (_transferItemIds.Count == 0)
        {
            TransferErrorMessage = Loc["transfer.errNoEligibleItems"];
            return;
        }

        var selectedCols = TransferTargetCollections
            .Where(c => c.IsSelected)
            .Select(c => c.CollectionId)
            .ToList();
        if (selectedCols.Count == 0)
        {
            TransferErrorMessage = Loc["transfer.errSelectCollection"];
            return;
        }

        var itemShareRes = await _session.ShareItemsToOrganizationAsync(
            _transferItemIds,
            SelectedTransferOrg.OrganizationId,
            selectedCols);
        if (!itemShareRes.Ok)
        {
            TransferErrorMessage = MapFriendlyDirectoryError(itemShareRes.ErrorCode, "vault.errActionFailed");
            return;
        }

        IsTransferDialogOpen = false;
        NotifyToast(Loc["toast.sharedToOrg"]);
    }

    private async Task ExecuteOrganizeToMyFolderAsync()
    {
        if (_transferItemIds.Count == 0)
        {
            TransferErrorMessage = Loc["transfer.errNoEligibleItems"];
            return;
        }

        var res = await _session.MoveItemsToFolderAsync(_transferItemIds, SelectedTransferFolder?.FolderId);
        if (!res.Ok)
        {
            TransferErrorMessage = MapFriendlyDirectoryError(res.ErrorCode, "vault.errActionFailed");
            return;
        }

        IsTransferDialogOpen = false;
        NotifyToast(Loc["toast.movedToFolder"]);
    }

    private async Task ExecuteCloneToPersonalAsync()
    {
        if (_transferItemIds.Count == 0)
        {
            TransferErrorMessage = Loc["transfer.errNoEligibleItems"];
            return;
        }

        var res = await _session.CloneItemsToPersonalAsync(
            _transferItemIds,
            SelectedTransferFolder?.FolderId,
            trashOriginals: TransferTrashOriginals && CanTransferTrashOriginals);
        if (!res.Ok)
        {
            TransferErrorMessage = MapFriendlyDirectoryError(res.ErrorCode, "vault.errActionFailed");
            return;
        }

        IsTransferDialogOpen = false;
        NotifyToast(Loc["toast.clonedToPersonal"]);
    }

    private async Task ExecuteAdjustCollectionsAsync()
    {
        if (_transferItemIds.Count == 0)
        {
            TransferErrorMessage = Loc["transfer.errNoEligibleItems"];
            return;
        }

        var selectedCols = TransferTargetCollections
            .Where(c => c.IsSelected)
            .Select(c => c.CollectionId)
            .ToList();
        if (selectedCols.Count == 0)
        {
            TransferErrorMessage = Loc["transfer.errSelectCollection"];
            return;
        }

        var res = await _session.UpdateItemCollectionsAsync(_transferItemIds[0], selectedCols);
        if (!res.Ok)
        {
            TransferErrorMessage = MapFriendlyDirectoryError(res.ErrorCode, "vault.errActionFailed");
            return;
        }

        IsTransferDialogOpen = false;
        NotifyToast(Loc["toast.collectionsUpdated"]);
    }

    private void PopulateTransferOrgTargets(string? organizationId)
    {
        TransferTargetCollections.Clear();
        TransferTargetParentCollections.Clear();
        TransferTargetParentCollections.Add(new CollectionParentChoiceItem(null, Loc["colAdmin.parentNone"], null));

        if (string.IsNullOrWhiteSpace(organizationId))
        {
            SelectedTransferParentCollection = TransferTargetParentCollections.FirstOrDefault();
            return;
        }

        var orgCols = _session.Collections
            .Where(c => string.Equals(c.OrganizationId, organizationId, StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var col in orgCols)
        {
            TransferTargetParentCollections.Add(new CollectionParentChoiceItem(col.Id, col.Name, col.Name));
            if (col.CanEdit)
            {
                TransferTargetCollections.Add(new CollectionCheckItem(
                    col.Id,
                    col.OrganizationId,
                    col.Name,
                    GetPermissionLabel(col.PermissionLevel),
                    col.CanEdit,
                    isSelected: false));
            }
        }

        if (TransferTargetCollections.Count == 1)
        {
            TransferTargetCollections[0].IsSelected = true;
        }

        SelectedTransferParentCollection = TransferTargetParentCollections.FirstOrDefault();
    }

    // -------------------------------------------------------------------------
    // Modal C: Shared Folder Settings & 5-Level Access Permissions Commands
    // -------------------------------------------------------------------------

    [RelayCommand]
    private async Task OpenCreateCollectionForOrgAsync(VaultOrganizationGroupNode? org)
    {
        CloseTreeContextMenu();
        if (org is null)
        {
            return;
        }

        await OpenCollectionAdminInternalAsync(
            org.OrganizationId,
            org.Name,
            existingCollection: null,
            initialParentPath: null);
    }

    [RelayCommand]
    private async Task OpenCreateSubCollectionAsync(VaultCollectionTreeNode? parentArg)
    {
        var parent = parentArg ?? ActiveMenuCollectionNode;
        CloseTreeContextMenu();
        if (parent is null)
        {
            return;
        }

        await OpenCollectionAdminInternalAsync(
            parent.OrganizationId,
            parent.OrganizationName,
            existingCollection: null,
            initialParentPath: parent.FullPath);
    }

    [RelayCommand]
    private async Task OpenEditCollectionDialogAsync(VaultCollectionTreeNode? colArg)
    {
        var col = colArg ?? ActiveMenuCollectionNode;
        CloseTreeContextMenu();
        if (col is null || col.IsVirtual)
        {
            return;
        }

        await OpenCollectionAdminInternalAsync(
            col.OrganizationId,
            col.OrganizationName,
            existingCollection: col,
            initialParentPath: null);
    }

    [RelayCommand]
    private async Task OpenDeleteCollectionDirectAsync(VaultCollectionTreeNode? colArg)
    {
        var col = colArg ?? ActiveMenuCollectionNode;
        CloseTreeContextMenu();
        if (col is null || col.IsVirtual)
        {
            return;
        }

        await OpenCollectionAdminInternalAsync(
            col.OrganizationId,
            col.OrganizationName,
            existingCollection: col,
            initialParentPath: null,
            startWithDeleteConfirm: true);
    }

    private async Task OpenCollectionAdminInternalAsync(
        string organizationId,
        string organizationName,
        VaultCollectionTreeNode? existingCollection,
        string? initialParentPath,
        bool startWithDeleteConfirm = false)
    {
        IsCreatingCollection = existingCollection is null;
        CollectionAdminTabIndex = 0;
        CollectionAdminOrgId = organizationId;
        CollectionAdminOrgName = organizationName;
        CollectionAdminId = existingCollection?.Id ?? string.Empty;
        CollectionAdminItemCount = existingCollection?.ItemCount ?? 0;
        CollectionAdminError = null;
        IsCollectionDeleteConfirmVisible = startWithDeleteConfirm && existingCollection is not null;
        IsCollectionAdminSaving = false;
        _cachedOrgUsers.Clear();
        CollectionMembers.Clear();
        AvailableOrgMembers.Clear();
        RebuildPermissionLevelOptions();

        string? parentPath;
        if (existingCollection is not null)
        {
            (parentPath, string leaf) = VaultTreeBuilder.SplitParentAndLeaf(existingCollection.FullPath);
            CollectionAdminName = leaf;
            PopulateCollectionParentOptions(organizationId, excludePathPrefix: existingCollection.FullPath);
        }
        else
        {
            parentPath = initialParentPath;
            CollectionAdminName = string.Empty;
            PopulateCollectionParentOptions(organizationId, excludePathPrefix: null);
        }

        SelectedCollectionParent = string.IsNullOrWhiteSpace(parentPath)
            ? CollectionParentOptions.FirstOrDefault()
            : CollectionParentOptions.FirstOrDefault(p =>
                string.Equals(p.FullPath, parentPath, StringComparison.OrdinalIgnoreCase))
              ?? new CollectionParentChoiceItem(null, parentPath, parentPath);

        if (SelectedCollectionParent is not null && !CollectionParentOptions.Contains(SelectedCollectionParent))
        {
            CollectionParentOptions.Add(SelectedCollectionParent);
        }

        OnPropertyChanged(nameof(HasCollectionMembers));
        OnPropertyChanged(nameof(HasAvailableOrgMembers));
        OnPropertyChanged(nameof(CollectionAdminFullPathPreview));
        IsCollectionAdminOpen = true;
        IsCollectionAdminLoading = true;

        try
        {
            var usersTask = _session.ListOrganizationUsersAsync(organizationId);
            Task<CoreCollectionDetailsResult>? detailsTask = existingCollection is not null
                ? _session.GetCollectionDetailsAsync(organizationId, existingCollection.Id)
                : null;

            var usersRes = await usersTask;
            if (usersRes.Ok)
            {
                _cachedOrgUsers = usersRes.Users.ToList();
            }

            if (detailsTask is not null)
            {
                var detailsRes = await detailsTask;
                if (detailsRes.Ok && detailsRes.Collection is not null)
                {
                    var (detParent, detLeaf) = VaultTreeBuilder.SplitParentAndLeaf(detailsRes.Collection.Name);
                    CollectionAdminName = detLeaf;
                    SelectedCollectionParent = string.IsNullOrWhiteSpace(detParent)
                        ? CollectionParentOptions.FirstOrDefault()
                        : CollectionParentOptions.FirstOrDefault(p =>
                            string.Equals(p.FullPath, detParent, StringComparison.OrdinalIgnoreCase))
                          ?? SelectedCollectionParent;

                    foreach (var accessUser in detailsRes.Collection.Users)
                    {
                        var matched = _cachedOrgUsers.FirstOrDefault(u =>
                            string.Equals(u.Id, accessUser.Id, StringComparison.OrdinalIgnoreCase));
                        string disp = !string.IsNullOrWhiteSpace(matched?.Name)
                            ? matched.Name!
                            : (matched?.Email ?? accessUser.Id);
                        string email = matched?.Email ?? string.Empty;
                        CollectionMembers.Add(new CollectionMemberRowViewModel(
                            accessUser.Id,
                            disp,
                            email,
                            accessUser.ToPermissionLevel()));
                    }
                }
                else if (!detailsRes.Ok)
                {
                    CollectionAdminError = MapFriendlyDirectoryError(detailsRes.ErrorCode, "vault.errActionFailed");
                }
            }
            else if (!string.IsNullOrWhiteSpace(_session.CurrentEmail))
            {
                var selfUser = _cachedOrgUsers.FirstOrDefault(u =>
                    string.Equals(u.Email, _session.CurrentEmail, StringComparison.OrdinalIgnoreCase));
                if (selfUser is not null)
                {
                    CollectionMembers.Add(new CollectionMemberRowViewModel(
                        selfUser.Id,
                        !string.IsNullOrWhiteSpace(selfUser.Name) ? selfUser.Name! : selfUser.Email,
                        selfUser.Email,
                        CollectionPermissionLevel.Manage));
                }
            }

            RebuildAvailableOrgMembers();
        }
        finally
        {
            IsCollectionAdminLoading = false;
            OnPropertyChanged(nameof(HasCollectionMembers));
            OnPropertyChanged(nameof(HasAvailableOrgMembers));
        }
    }

    [RelayCommand]
    private void SwitchCollectionAdminTab(string? tabIndexStr)
    {
        if (int.TryParse(tabIndexStr, out int idx) && idx is 0 or 1)
        {
            CollectionAdminTabIndex = idx;
        }
    }

    [RelayCommand]
    private void AddCollectionMember()
    {
        if (SelectedMemberToAdd is null)
        {
            return;
        }

        var level = SelectedPermissionToAdd?.Level ?? CollectionPermissionLevel.View;
        if (CollectionMembers.Any(m => string.Equals(m.OrgUserId, SelectedMemberToAdd.OrgUserId, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        CollectionMembers.Add(new CollectionMemberRowViewModel(
            SelectedMemberToAdd.OrgUserId,
            SelectedMemberToAdd.DisplayName,
            SelectedMemberToAdd.Email,
            level));

        RebuildAvailableOrgMembers();
        OnPropertyChanged(nameof(HasCollectionMembers));
        OnPropertyChanged(nameof(HasAvailableOrgMembers));
    }

    [RelayCommand]
    private void RemoveCollectionMember(CollectionMemberRowViewModel? row)
    {
        if (row is null)
        {
            return;
        }

        CollectionMembers.Remove(row);
        RebuildAvailableOrgMembers();
        OnPropertyChanged(nameof(HasCollectionMembers));
        OnPropertyChanged(nameof(HasAvailableOrgMembers));
    }

    [RelayCommand]
    private void RequestDeleteCollection()
    {
        if (!IsCreatingCollection)
        {
            IsCollectionDeleteConfirmVisible = true;
        }
    }

    [RelayCommand]
    private void CancelDeleteCollection()
    {
        IsCollectionDeleteConfirmVisible = false;
    }

    [RelayCommand]
    private async Task ConfirmDeleteCollectionAsync()
    {
        if (IsCollectionAdminSaving || IsCreatingCollection || string.IsNullOrWhiteSpace(CollectionAdminId))
        {
            return;
        }

        CollectionAdminError = null;
        IsCollectionAdminSaving = true;
        try
        {
            var res = await _session.DeleteCollectionAsync(CollectionAdminOrgId, CollectionAdminId);
            if (!res.Ok)
            {
                CollectionAdminError = MapFriendlyDirectoryError(res.ErrorCode, "vault.errActionFailed");
                return;
            }

            if (string.Equals(SelectedCollectionId, CollectionAdminId, StringComparison.OrdinalIgnoreCase))
            {
                ClearDirectorySelection();
            }

            IsCollectionAdminOpen = false;
            NotifyToast(Loc["toast.collectionDeleted"]);
        }
        finally
        {
            IsCollectionAdminSaving = false;
        }
    }

    [RelayCommand]
    private async Task SaveCollectionAdminAsync()
    {
        if (IsCollectionAdminSaving)
        {
            return;
        }

        CollectionAdminError = null;
        string combinedName = VaultTreeBuilder.CombinePath(SelectedCollectionParent?.FullPath, CollectionAdminName);
        if (string.IsNullOrWhiteSpace(combinedName))
        {
            CollectionAdminError = Loc["colAdmin.errEmptyName"];
            CollectionAdminTabIndex = 0;
            return;
        }

        var accessUsers = CollectionMembers
            .Select(m => CoreCollectionAccessUser.FromPermissionLevel(m.OrgUserId, m.Permission))
            .ToList();

        IsCollectionAdminSaving = true;
        try
        {
            if (IsCreatingCollection)
            {
                var res = await _session.CreateCollectionAsync(CollectionAdminOrgId, combinedName, accessUsers);
                if (!res.Ok)
                {
                    CollectionAdminError = MapFriendlyDirectoryError(res.ErrorCode, "vault.errActionFailed");
                    return;
                }

                IsCollectionAdminOpen = false;
                NotifyToast(Loc["toast.collectionCreated"]);
            }
            else
            {
                var res = await _session.UpdateCollectionAsync(
                    CollectionAdminOrgId,
                    CollectionAdminId,
                    combinedName,
                    accessUsers);
                if (!res.Ok)
                {
                    CollectionAdminError = MapFriendlyDirectoryError(res.ErrorCode, "vault.errActionFailed");
                    return;
                }

                IsCollectionAdminOpen = false;
                NotifyToast(Loc["toast.collectionUpdated"]);
            }
        }
        finally
        {
            IsCollectionAdminSaving = false;
        }
    }

    [RelayCommand]
    private void CloseCollectionAdmin()
    {
        IsCollectionAdminOpen = false;
        IsCollectionDeleteConfirmVisible = false;
        CollectionAdminError = null;
        IsCollectionAdminLoading = false;
        IsCollectionAdminSaving = false;
    }

    private void PopulateCollectionParentOptions(string organizationId, string? excludePathPrefix)
    {
        CollectionParentOptions.Clear();
        CollectionParentOptions.Add(new CollectionParentChoiceItem(null, Loc["colAdmin.parentNone"], null));

        string? normExclude = string.IsNullOrWhiteSpace(excludePathPrefix)
            ? null
            : VaultTreeBuilder.CombinePath(null, excludePathPrefix);
        string? excludeChildPrefix = normExclude is null ? null : normExclude + "/";

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var col in _session.Collections
            .Where(c => string.Equals(c.OrganizationId, organizationId, StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            string norm = VaultTreeBuilder.CombinePath(null, col.Name);
            if (string.IsNullOrWhiteSpace(norm) || !seen.Add(norm))
            {
                continue;
            }

            if (normExclude is not null
                && (string.Equals(norm, normExclude, StringComparison.OrdinalIgnoreCase)
                    || norm.StartsWith(excludeChildPrefix!, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            CollectionParentOptions.Add(new CollectionParentChoiceItem(col.Id, norm, norm));
        }
    }

    private void RebuildAvailableOrgMembers()
    {
        var existingIds = new HashSet<string>(
            CollectionMembers.Select(m => m.OrgUserId),
            StringComparer.OrdinalIgnoreCase);

        AvailableOrgMembers.Clear();
        foreach (var user in _cachedOrgUsers
            .Where(u => !string.IsNullOrWhiteSpace(u.Id) && !existingIds.Contains(u.Id))
            .OrderBy(u => string.IsNullOrWhiteSpace(u.Name) ? u.Email : u.Name, StringComparer.OrdinalIgnoreCase))
        {
            string display = !string.IsNullOrWhiteSpace(user.Name) ? user.Name! : user.Email;
            string label = !string.IsNullOrWhiteSpace(user.Name) && !string.Equals(user.Name, user.Email, StringComparison.OrdinalIgnoreCase)
                ? $"{user.Name} ({user.Email})"
                : user.Email;
            AvailableOrgMembers.Add(new OrgMemberChoiceItem(user.Id, display, user.Email, label));
        }

        SelectedMemberToAdd = AvailableOrgMembers.FirstOrDefault();
    }

    // -------------------------------------------------------------------------
    // Shared Helpers
    // -------------------------------------------------------------------------

    private void PopulateFolderChoices(ObservableCollection<FolderChoiceItem> target, bool includeUnassigned)
    {
        target.Clear();
        if (includeUnassigned)
        {
            target.Add(new FolderChoiceItem(null, Loc["vault.unassignedFolder"], string.Empty));
        }

        foreach (var folder in _session.Folders.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            string norm = VaultTreeBuilder.CombinePath(null, folder.Name);
            target.Add(new FolderChoiceItem(folder.Id, norm, norm));
        }
    }

    private HashSet<string> GetWritableCollectionOrgIds() =>
        _session.Collections.Where(c => c.CanEdit)
            .Select(c => c.OrganizationId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private List<OrgChoiceItem> GetWritableOrganizations()
    {
        var writableOrgIds = GetWritableCollectionOrgIds();
        var result = new List<OrgChoiceItem>();
        foreach (var org in _session.Organizations.OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (writableOrgIds.Contains(org.Id) || org.CanCreateCollections)
            {
                result.Add(new OrgChoiceItem(org.Id, org.Name, org.CanCreateCollections, org.CanManageAllCollections));
            }
        }

        return result;
    }

    private bool CanCreateCollectionsInOrg(string organizationId) =>
        _session.Organizations.Any(o =>
            string.Equals(o.Id, organizationId, StringComparison.OrdinalIgnoreCase) && o.CanCreateCollections);

    private bool CanManageAllCollectionsInOrg(string organizationId) =>
        _session.Organizations.Any(o =>
            string.Equals(o.Id, organizationId, StringComparison.OrdinalIgnoreCase) && o.CanManageAllCollections);

    private string GetPermissionLabel(CollectionPermissionLevel level) => level switch
    {
        CollectionPermissionLevel.View => Loc["perm.view"],
        CollectionPermissionLevel.ViewHidePasswords => Loc["perm.viewHidePw"],
        CollectionPermissionLevel.Edit => Loc["perm.edit"],
        CollectionPermissionLevel.EditHidePasswords => Loc["perm.editHidePw"],
        CollectionPermissionLevel.Manage => Loc["perm.manage"],
        _ => Loc["perm.view"]
    };

    public string MapFriendlyDirectoryError(string? errorCode, string fallbackKey)
    {
        if (string.IsNullOrWhiteSpace(errorCode))
        {
            return Loc[fallbackKey];
        }

        if (errorCode.Contains("PERMISSION", StringComparison.OrdinalIgnoreCase)
            || errorCode.Contains("FORBIDDEN", StringComparison.OrdinalIgnoreCase)
            || errorCode.Contains("403", StringComparison.OrdinalIgnoreCase))
        {
            return Loc["err.permissionDenied"];
        }

        if (errorCode.Contains("ATTACHMENT", StringComparison.OrdinalIgnoreCase))
        {
            return Loc["err.attachmentsUnsupported"];
        }

        if (errorCode.Contains("EXISTS", StringComparison.OrdinalIgnoreCase)
            || errorCode.Contains("DUPLICATE", StringComparison.OrdinalIgnoreCase))
        {
            return Loc["err.alreadyExists"];
        }

        return Loc[fallbackKey];
    }
}
