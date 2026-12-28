using System.Collections.ObjectModel;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;

namespace KagiMio.Desktop.Models;

public sealed partial class VaultFolderTreeNode : ObservableObject
{
    public string Id { get; init; } = string.Empty;

    public bool IsVirtual { get; init; }

    public string Name { get; init; } = string.Empty;

    public string FullPath { get; init; } = string.Empty;

    public string TreeKey => FullPath;

    public int Depth { get; init; }

    public double IndentLeft => Depth * 14.0;

    public Thickness IndentMargin => new(Depth * 14.0, 0, 0, 0);

    [ObservableProperty]
    private int _itemCount;

    [ObservableProperty]
    private bool _hasChildren;

    [ObservableProperty]
    private bool _isExpanded = true;

    [ObservableProperty]
    private bool _isSelected;

    public IReadOnlyList<string> DescendantFolderIds { get; init; } = Array.Empty<string>();
}

public sealed partial class VaultCollectionTreeNode : ObservableObject
{
    public string Id { get; init; } = string.Empty;

    public bool IsVirtual { get; init; }

    public string Name { get; init; } = string.Empty;

    public string FullPath { get; init; } = string.Empty;

    public string TreeKey => $"{OrganizationId}:{FullPath}";

    public int Depth { get; init; }

    public double IndentLeft => Depth * 14.0;

    public Thickness IndentMargin => new(Depth * 14.0, 0, 0, 0);

    public string OrganizationId { get; init; } = string.Empty;

    public string OrganizationName { get; init; } = string.Empty;

    public bool ReadOnly { get; init; }

    public bool HidePasswords { get; init; }

    public bool Manage { get; init; }

    public bool CanEdit => Manage || !ReadOnly;

    public bool CanViewPassword => Manage || !HidePasswords;

    public bool ShowReadOnlyIcon => !IsVirtual && !CanEdit;

    public bool ShowHiddenPasswordIcon => !IsVirtual && !CanViewPassword;

    public CollectionPermissionLevel PermissionLevel =>
        CoreCollectionInfo.MapPermissionLevel(ReadOnly, HidePasswords, Manage);

    [ObservableProperty]
    private int _itemCount;

    [ObservableProperty]
    private bool _hasChildren;

    [ObservableProperty]
    private bool _isExpanded = true;

    [ObservableProperty]
    private bool _isSelected;

    public IReadOnlyList<string> DescendantCollectionIds { get; init; } = Array.Empty<string>();
}

public sealed partial class VaultOrganizationGroupNode : ObservableObject
{
    public string OrganizationId { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public string Role { get; init; } = "user";

    public bool CanCreateCollections { get; init; }

    public bool CanManageAllCollections { get; init; }

    [ObservableProperty]
    private int _itemCount;

    [ObservableProperty]
    private bool _isExpanded = true;

    [ObservableProperty]
    private bool _isSelected;

    public ObservableCollection<VaultCollectionTreeNode> VisibleCollections { get; } = [];
}

public static class VaultTreeBuilder
{
    public static string CombinePath(string? parentPath, string leafName)
    {
        string[] parentParts = SplitSegments(parentPath);
        string[] leafParts = SplitSegments(leafName);

        if (parentParts.Length == 0 && leafParts.Length == 0)
        {
            return string.Empty;
        }

        if (parentParts.Length == 0)
        {
            return string.Join("/", leafParts);
        }

        if (leafParts.Length == 0)
        {
            return string.Join("/", parentParts);
        }

        return string.Join("/", parentParts.Concat(leafParts));
    }

    public static (string? ParentPath, string LeafName) SplitParentAndLeaf(string fullPath)
    {
        string[] parts = SplitSegments(fullPath);
        if (parts.Length == 0)
        {
            return (null, string.Empty);
        }

        if (parts.Length == 1)
        {
            return (null, parts[0]);
        }

        return (string.Join("/", parts, 0, parts.Length - 1), parts[^1]);
    }

    public static IReadOnlyList<VaultFolderTreeNode> BuildFolderTree(
        IReadOnlyList<CoreFolderInfo> folders,
        IReadOnlyList<VaultItemModel> activeItems,
        ISet<string>? collapsedKeys = null)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(activeItems);

        if (folders.Count == 0)
        {
            return Array.Empty<VaultFolderTreeNode>();
        }

        var itemsByFolderId = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in activeItems)
        {
            if (item.IsTrashed || string.IsNullOrWhiteSpace(item.FolderId) || string.IsNullOrWhiteSpace(item.Id))
            {
                continue;
            }

            if (!itemsByFolderId.TryGetValue(item.FolderId, out var set))
            {
                set = new HashSet<string>(StringComparer.Ordinal);
                itemsByFolderId[item.FolderId] = set;
            }

            set.Add(item.Id);
        }

        var root = new FolderTrieNode(string.Empty, string.Empty, depth: -1);
        foreach (var folder in folders)
        {
            string[] segments = SplitSegmentsOrFallback(folder.Name);
            FolderTrieNode current = root;
            for (int i = 0; i < segments.Length; i++)
            {
                string seg = segments[i];
                string fullPath = i == 0 ? seg : $"{current.FullPath}/{seg}";
                if (!current.Children.TryGetValue(seg, out var child))
                {
                    child = new FolderTrieNode(seg, fullPath, i);
                    current.Children[seg] = child;
                }

                current = child;
            }

            // Prefer the real folder's exact leaf casing when attaching to an existing virtual segment.
            current.SegmentName = segments[^1];
            if (!current.RealFolderIds.Contains(folder.Id, StringComparer.OrdinalIgnoreCase))
            {
                current.RealFolderIds.Add(folder.Id);
            }
        }

        ComputeFolderAggregates(root, itemsByFolderId);

        var flat = new List<VaultFolderTreeNode>();
        FlattenFolderChildren(root, collapsedKeys, flat);
        return flat;
    }

    public static IReadOnlyList<VaultOrganizationGroupNode> BuildOrganizationGroups(
        IReadOnlyList<CoreOrganizationInfo> orgs,
        IReadOnlyList<CoreCollectionInfo> collections,
        IReadOnlyList<VaultItemModel> activeItems,
        ISet<string>? collapsedOrgIds = null,
        ISet<string>? collapsedColKeys = null)
    {
        ArgumentNullException.ThrowIfNull(orgs);
        ArgumentNullException.ThrowIfNull(collections);
        ArgumentNullException.ThrowIfNull(activeItems);

        var orgMap = new Dictionary<string, CoreOrganizationInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var org in orgs)
        {
            if (!string.IsNullOrWhiteSpace(org.Id))
            {
                orgMap[org.Id] = org;
            }
        }

        var colsByOrg = new Dictionary<string, List<CoreCollectionInfo>>(StringComparer.OrdinalIgnoreCase);
        foreach (var col in collections)
        {
            string orgId = col.OrganizationId;
            if (string.IsNullOrWhiteSpace(orgId))
            {
                continue;
            }

            if (!colsByOrg.TryGetValue(orgId, out var list))
            {
                list = [];
                colsByOrg[orgId] = list;
            }

            list.Add(col);

            if (!orgMap.ContainsKey(orgId))
            {
                orgMap[orgId] = new CoreOrganizationInfo(
                    Id: orgId,
                    Name: string.IsNullOrWhiteSpace(col.Organization) ? orgId : col.Organization,
                    Role: "user",
                    Enabled: true,
                    CanCreateCollections: false,
                    CanManageAllCollections: false);
            }
        }

        if (orgMap.Count == 0)
        {
            return Array.Empty<VaultOrganizationGroupNode>();
        }

        var itemsByCollectionId = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var itemsByOrgId = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var item in activeItems)
        {
            if (item.IsTrashed || string.IsNullOrWhiteSpace(item.Id))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(item.OrganizationId))
            {
                if (!itemsByOrgId.TryGetValue(item.OrganizationId, out var orgSet))
                {
                    orgSet = new HashSet<string>(StringComparer.Ordinal);
                    itemsByOrgId[item.OrganizationId] = orgSet;
                }

                orgSet.Add(item.Id);
            }

            foreach (var colId in item.CollectionIds)
            {
                if (string.IsNullOrWhiteSpace(colId))
                {
                    continue;
                }

                if (!itemsByCollectionId.TryGetValue(colId, out var colSet))
                {
                    colSet = new HashSet<string>(StringComparer.Ordinal);
                    itemsByCollectionId[colId] = colSet;
                }

                colSet.Add(item.Id);
            }
        }

        var sortedOrgs = orgMap.Values
            .OrderBy(o => o.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(o => o.Id, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var groups = new List<VaultOrganizationGroupNode>(sortedOrgs.Count);

        foreach (var org in sortedOrgs)
        {
            colsByOrg.TryGetValue(org.Id, out var orgCollections);
            orgCollections ??= [];

            var root = new CollectionTrieNode(string.Empty, string.Empty, depth: -1);
            foreach (var col in orgCollections)
            {
                string[] segments = SplitSegmentsOrFallback(col.Name);
                CollectionTrieNode current = root;
                for (int i = 0; i < segments.Length; i++)
                {
                    string seg = segments[i];
                    string fullPath = i == 0 ? seg : $"{current.FullPath}/{seg}";
                    if (!current.Children.TryGetValue(seg, out var child))
                    {
                        child = new CollectionTrieNode(seg, fullPath, i);
                        current.Children[seg] = child;
                    }

                    current = child;
                }

                current.SegmentName = segments[^1];
                current.PrimaryCollection ??= col;
                if (!current.RealCollectionIds.Contains(col.Id, StringComparer.OrdinalIgnoreCase))
                {
                    current.RealCollectionIds.Add(col.Id);
                }
            }

            ComputeCollectionAggregates(root, itemsByCollectionId);

            var orgItemSet = new HashSet<string>(StringComparer.Ordinal);
            if (itemsByOrgId.TryGetValue(org.Id, out var directOrgItems))
            {
                orgItemSet.UnionWith(directOrgItems);
            }

            orgItemSet.UnionWith(root.SubtreeItemIds);

            bool orgExpanded = collapsedOrgIds is null || !collapsedOrgIds.Contains(org.Id);
            var group = new VaultOrganizationGroupNode
            {
                OrganizationId = org.Id,
                Name = org.Name,
                Role = org.Role,
                CanCreateCollections = org.CanCreateCollections,
                CanManageAllCollections = org.CanManageAllCollections,
                ItemCount = orgItemSet.Count,
                IsExpanded = orgExpanded
            };

            if (orgExpanded)
            {
                var visibleCols = new List<VaultCollectionTreeNode>();
                FlattenCollectionChildren(root, org, collapsedColKeys, visibleCols);
                foreach (var node in visibleCols)
                {
                    group.VisibleCollections.Add(node);
                }
            }

            groups.Add(group);
        }

        return groups;
    }

    private static string[] SplitSegments(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return Array.Empty<string>();
        }

        return path.Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    }

    private static string[] SplitSegmentsOrFallback(string? path)
    {
        string[] segments = SplitSegments(path);
        if (segments.Length > 0)
        {
            return segments;
        }

        string trimmed = (path ?? string.Empty).Trim();
        return [string.IsNullOrEmpty(trimmed) ? "(Unnamed)" : trimmed];
    }

    private static void ComputeFolderAggregates(
        FolderTrieNode node,
        Dictionary<string, HashSet<string>> itemsByFolderId)
    {
        foreach (string folderId in node.RealFolderIds)
        {
            node.DescendantFolderIds.Add(folderId);
            if (itemsByFolderId.TryGetValue(folderId, out var itemIds))
            {
                node.SubtreeItemIds.UnionWith(itemIds);
            }
        }

        foreach (var child in node.Children.Values)
        {
            ComputeFolderAggregates(child, itemsByFolderId);
            node.SubtreeItemIds.UnionWith(child.SubtreeItemIds);
            foreach (string childFolderId in child.DescendantFolderIds)
            {
                if (!node.DescendantFolderIds.Contains(childFolderId, StringComparer.OrdinalIgnoreCase))
                {
                    node.DescendantFolderIds.Add(childFolderId);
                }
            }
        }
    }

    private static void FlattenFolderChildren(
        FolderTrieNode parent,
        ISet<string>? collapsedKeys,
        List<VaultFolderTreeNode> output)
    {
        var ordered = parent.Children.Values
            .OrderBy(c => c.SegmentName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.FullPath, StringComparer.OrdinalIgnoreCase);

        foreach (var child in ordered)
        {
            bool isVirtual = child.RealFolderIds.Count == 0;
            string nodeId = isVirtual ? $"virtual:{child.FullPath}" : child.RealFolderIds[0];
            bool hasChildren = child.Children.Count > 0;
            bool isCollapsed = collapsedKeys is not null
                && (collapsedKeys.Contains(child.FullPath) || collapsedKeys.Contains(nodeId));
            bool isExpanded = !isCollapsed;

            output.Add(new VaultFolderTreeNode
            {
                Id = nodeId,
                IsVirtual = isVirtual,
                Name = child.SegmentName,
                FullPath = child.FullPath,
                Depth = child.Depth,
                ItemCount = child.SubtreeItemIds.Count,
                HasChildren = hasChildren,
                IsExpanded = isExpanded,
                DescendantFolderIds = child.DescendantFolderIds.ToArray()
            });

            if (hasChildren && isExpanded)
            {
                FlattenFolderChildren(child, collapsedKeys, output);
            }
        }
    }

    private static void ComputeCollectionAggregates(
        CollectionTrieNode node,
        Dictionary<string, HashSet<string>> itemsByCollectionId)
    {
        foreach (string colId in node.RealCollectionIds)
        {
            node.DescendantCollectionIds.Add(colId);
            if (itemsByCollectionId.TryGetValue(colId, out var itemIds))
            {
                node.SubtreeItemIds.UnionWith(itemIds);
            }
        }

        foreach (var child in node.Children.Values)
        {
            ComputeCollectionAggregates(child, itemsByCollectionId);
            node.SubtreeItemIds.UnionWith(child.SubtreeItemIds);
            foreach (string childColId in child.DescendantCollectionIds)
            {
                if (!node.DescendantCollectionIds.Contains(childColId, StringComparer.OrdinalIgnoreCase))
                {
                    node.DescendantCollectionIds.Add(childColId);
                }
            }
        }
    }

    private static void FlattenCollectionChildren(
        CollectionTrieNode parent,
        CoreOrganizationInfo org,
        ISet<string>? collapsedColKeys,
        List<VaultCollectionTreeNode> output)
    {
        var ordered = parent.Children.Values
            .OrderBy(c => c.SegmentName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(c => c.FullPath, StringComparer.OrdinalIgnoreCase);

        foreach (var child in ordered)
        {
            bool isVirtual = child.PrimaryCollection is null;
            string nodeId = isVirtual ? $"virtual:{org.Id}:{child.FullPath}" : child.PrimaryCollection!.Id;
            string treeKey = $"{org.Id}:{child.FullPath}";
            bool hasChildren = child.Children.Count > 0;
            bool isCollapsed = collapsedColKeys is not null
                && (collapsedColKeys.Contains(treeKey)
                    || collapsedColKeys.Contains(nodeId)
                    || collapsedColKeys.Contains(child.FullPath));
            bool isExpanded = !isCollapsed;

            output.Add(new VaultCollectionTreeNode
            {
                Id = nodeId,
                IsVirtual = isVirtual,
                Name = child.SegmentName,
                FullPath = child.FullPath,
                Depth = child.Depth,
                OrganizationId = org.Id,
                OrganizationName = org.Name,
                ReadOnly = isVirtual ? true : child.PrimaryCollection!.ReadOnly,
                HidePasswords = isVirtual ? false : child.PrimaryCollection!.HidePasswords,
                Manage = isVirtual ? false : child.PrimaryCollection!.Manage,
                ItemCount = child.SubtreeItemIds.Count,
                HasChildren = hasChildren,
                IsExpanded = isExpanded,
                DescendantCollectionIds = child.DescendantCollectionIds.ToArray()
            });

            if (hasChildren && isExpanded)
            {
                FlattenCollectionChildren(child, org, collapsedColKeys, output);
            }
        }
    }

    private sealed class FolderTrieNode
    {
        public FolderTrieNode(string segmentName, string fullPath, int depth)
        {
            SegmentName = segmentName;
            FullPath = fullPath;
            Depth = depth;
        }

        public string SegmentName { get; set; }

        public string FullPath { get; }

        public int Depth { get; }

        public List<string> RealFolderIds { get; } = [];

        public Dictionary<string, FolderTrieNode> Children { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> SubtreeItemIds { get; } = new(StringComparer.Ordinal);

        public List<string> DescendantFolderIds { get; } = [];
    }

    private sealed class CollectionTrieNode
    {
        public CollectionTrieNode(string segmentName, string fullPath, int depth)
        {
            SegmentName = segmentName;
            FullPath = fullPath;
            Depth = depth;
        }

        public string SegmentName { get; set; }

        public string FullPath { get; }

        public int Depth { get; }

        public CoreCollectionInfo? PrimaryCollection { get; set; }

        public List<string> RealCollectionIds { get; } = [];

        public Dictionary<string, CollectionTrieNode> Children { get; } = new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> SubtreeItemIds { get; } = new(StringComparer.Ordinal);

        public List<string> DescendantCollectionIds { get; } = [];
    }
}
