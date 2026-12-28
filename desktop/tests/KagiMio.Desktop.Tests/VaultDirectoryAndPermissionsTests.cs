using System.Text;
using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;
using KagiMio.Desktop.Services.Platform;
using KagiMio.Desktop.ViewModels;
using Xunit;

namespace KagiMio.Desktop.Tests;

public sealed class VaultDirectoryAndPermissionsTests
{
    [Theory]
    [InlineData(CollectionPermissionLevel.View, true, false, false, false, true)]
    [InlineData(CollectionPermissionLevel.ViewHidePasswords, true, true, false, false, false)]
    [InlineData(CollectionPermissionLevel.Edit, false, false, false, true, true)]
    [InlineData(CollectionPermissionLevel.EditHidePasswords, false, true, false, true, false)]
    [InlineData(CollectionPermissionLevel.Manage, false, false, true, true, true)]
    public void CollectionPermissionLevel_RoundTripsAllFiveLevels(
        CollectionPermissionLevel level,
        bool expectedReadOnly,
        bool expectedHidePasswords,
        bool expectedManage,
        bool expectedCanEdit,
        bool expectedCanViewPassword)
    {
        var user = CoreCollectionAccessUser.FromPermissionLevel("org-user-1", level);
        Assert.Equal("org-user-1", user.Id);
        Assert.Equal(expectedReadOnly, user.ReadOnly);
        Assert.Equal(expectedHidePasswords, user.HidePasswords);
        Assert.Equal(expectedManage, user.Manage);
        Assert.Equal(level, user.ToPermissionLevel());

        var col = new CoreCollectionInfo(
            Id: "col-1",
            Name: "Team",
            Organization: "Org",
            OrganizationId: "org-1",
            ReadOnly: user.ReadOnly,
            HidePasswords: user.HidePasswords,
            Manage: user.Manage);
        Assert.Equal(expectedCanEdit, col.CanEdit);
        Assert.Equal(expectedCanViewPassword, col.CanViewPassword);
        Assert.Equal(level, col.PermissionLevel);
    }

    [Fact]
    public void CoreCollectionInfo_ManageOverridesReadOnlyAndHidePasswords()
    {
        var col = new CoreCollectionInfo(
            Id: "col-mgr",
            Name: "Admin",
            Organization: "Org",
            OrganizationId: "org-1",
            ReadOnly: true,
            HidePasswords: true,
            Manage: true);

        Assert.True(col.CanEdit);
        Assert.True(col.CanViewPassword);
        Assert.Equal(CollectionPermissionLevel.Manage, col.PermissionLevel);
    }

    [Fact]
    public void VaultTreeBuilder_CombineAndSplitPaths_HandlesSlashesAndWhitespace()
    {
        Assert.Equal("Work/Cloud/AWS", VaultTreeBuilder.CombinePath(" /Work/Cloud/ ", " /AWS/ "));
        Assert.Equal("Leaf", VaultTreeBuilder.CombinePath(null, "  /Leaf/ "));
        Assert.Equal("Parent", VaultTreeBuilder.CombinePath("Parent", "   "));

        var (p1, l1) = VaultTreeBuilder.SplitParentAndLeaf("默认共享文件夹/共享");
        Assert.Equal("默认共享文件夹", p1);
        Assert.Equal("共享", l1);

        var (p2, l2) = VaultTreeBuilder.SplitParentAndLeaf("Single");
        Assert.Null(p2);
        Assert.Equal("Single", l2);

        var (p3, l3) = VaultTreeBuilder.SplitParentAndLeaf(" /A / B / C/ ");
        Assert.Equal("A/B", p3);
        Assert.Equal("C", l3);
    }

    [Fact]
    public void VaultTreeBuilder_BuildFolderTree_BuildsNestedAndVirtualNodesWithDeduplicatedCounts()
    {
        var folders = new List<CoreFolderInfo>
        {
            new("f-cloud-aws", "Work/Cloud/AWS"),
            new("f-cloud-gcp", "Work/Cloud/GCP"),
            new("f-work", "Work"),
            new("f-personal", "Personal")
        };

        var items = new List<VaultItemModel>
        {
            new() { Id = "i-1", Name = "AWS Prod", FolderId = "f-cloud-aws" },
            new() { Id = "i-2", Name = "AWS Dev", FolderId = "f-cloud-aws" },
            new() { Id = "i-3", Name = "GCP Main", FolderId = "f-cloud-gcp" },
            new() { Id = "i-4", Name = "Work Root", FolderId = "f-work" },
            new() { Id = "i-5", Name = "Personal Mail", FolderId = "f-personal" },
            new() { Id = "i-trash", Name = "Trashed AWS", FolderId = "f-cloud-aws", IsTrashed = true }
        };

        var expanded = VaultTreeBuilder.BuildFolderTree(folders, items, collapsedKeys: null);

        // Alphabetical top-level: Personal, Work -> Cloud (virtual) -> AWS, GCP
        Assert.Equal(5, expanded.Count);

        Assert.Equal("Personal", expanded[0].Name);
        Assert.False(expanded[0].IsVirtual);
        Assert.Equal(0, expanded[0].Depth);
        Assert.Equal(0.0, expanded[0].IndentLeft);
        Assert.Equal(1, expanded[0].ItemCount);
        Assert.False(expanded[0].HasChildren);

        Assert.Equal("Work", expanded[1].Name);
        Assert.Equal("f-work", expanded[1].Id);
        Assert.False(expanded[1].IsVirtual);
        Assert.True(expanded[1].HasChildren);
        Assert.Equal(4, expanded[1].ItemCount);
        Assert.Equal(3, expanded[1].DescendantFolderIds.Count);
        Assert.Contains("f-work", expanded[1].DescendantFolderIds);
        Assert.Contains("f-cloud-aws", expanded[1].DescendantFolderIds);
        Assert.Contains("f-cloud-gcp", expanded[1].DescendantFolderIds);

        Assert.Equal("Cloud", expanded[2].Name);
        Assert.Equal("Work/Cloud", expanded[2].FullPath);
        Assert.True(expanded[2].IsVirtual);
        Assert.StartsWith("virtual:", expanded[2].Id, StringComparison.Ordinal);
        Assert.Equal(1, expanded[2].Depth);
        Assert.Equal(14.0, expanded[2].IndentLeft);
        Assert.True(expanded[2].HasChildren);
        Assert.Equal(3, expanded[2].ItemCount);
        Assert.Equal(2, expanded[2].DescendantFolderIds.Count);

        Assert.Equal("AWS", expanded[3].Name);
        Assert.Equal(2, expanded[3].Depth);
        Assert.Equal(28.0, expanded[3].IndentLeft);
        Assert.Equal(2, expanded[3].ItemCount);

        Assert.Equal("GCP", expanded[4].Name);
        Assert.Equal(1, expanded[4].ItemCount);

        // Collapse Work/Cloud and verify children AWS & GCP are hidden while count stays 3
        var collapsed = VaultTreeBuilder.BuildFolderTree(
            folders,
            items,
            collapsedKeys: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Work/Cloud" });

        Assert.Equal(3, collapsed.Count);
        Assert.Equal("Cloud", collapsed[2].Name);
        Assert.False(collapsed[2].IsExpanded);
        Assert.True(collapsed[2].HasChildren);
        Assert.Equal(3, collapsed[2].ItemCount);
    }

    [Fact]
    public void VaultTreeBuilder_BuildOrganizationGroups_AggregatesSubtree253ItemsAndDeduplicatesOverlap()
    {
        var orgs = new List<CoreOrganizationInfo>
        {
            new("org-family", "家庭组织", "owner", Enabled: true, CanCreateCollections: true, CanManageAllCollections: true)
        };

        var collections = new List<CoreCollectionInfo>
        {
            new("col-root", "默认共享文件夹", "家庭组织", "org-family", ReadOnly: false, HidePasswords: false, Manage: true),
            new("col-shared", "默认共享文件夹/共享", "家庭组织", "org-family", ReadOnly: false, HidePasswords: false, Manage: false),
            new("col-private", "默认共享文件夹/Private", "家庭组织", "org-family", ReadOnly: true, HidePasswords: true, Manage: false)
        };

        var items = new List<VaultItemModel>();
        for (int i = 0; i < 18; i++)
        {
            var m = new VaultItemModel
            {
                Id = $"shared-{i}",
                Name = $"Shared {i}",
                OrganizationId = "org-family",
                IsShared = true
            };
            m.CollectionIds.Add("col-shared");
            items.Add(m);
        }

        for (int i = 0; i < 235; i++)
        {
            var m = new VaultItemModel
            {
                Id = $"private-{i}",
                Name = $"Private {i}",
                OrganizationId = "org-family",
                IsShared = true
            };
            m.CollectionIds.Add("col-private");
            items.Add(m);
        }

        var groups = VaultTreeBuilder.BuildOrganizationGroups(orgs, collections, items);
        Assert.Single(groups);

        var family = groups[0];
        Assert.Equal("org-family", family.OrganizationId);
        Assert.Equal(253, family.ItemCount);
        Assert.True(family.IsExpanded);
        Assert.Equal(3, family.VisibleCollections.Count);

        var rootCol = family.VisibleCollections[0];
        Assert.Equal("col-root", rootCol.Id);
        Assert.False(rootCol.IsVirtual);
        Assert.Equal("默认共享文件夹", rootCol.Name);
        Assert.Equal(0, rootCol.Depth);
        Assert.True(rootCol.HasChildren);
        Assert.Equal(253, rootCol.ItemCount);
        Assert.Equal(3, rootCol.DescendantCollectionIds.Count);
        Assert.Contains("col-root", rootCol.DescendantCollectionIds);
        Assert.Contains("col-shared", rootCol.DescendantCollectionIds);
        Assert.Contains("col-private", rootCol.DescendantCollectionIds);

        var privateNode = family.VisibleCollections.Single(c => c.Id == "col-private");
        Assert.Equal("Private", privateNode.Name);
        Assert.Equal(1, privateNode.Depth);
        Assert.Equal(14.0, privateNode.IndentLeft);
        Assert.Equal(235, privateNode.ItemCount);
        Assert.False(privateNode.CanEdit);
        Assert.False(privateNode.CanViewPassword);
        Assert.Equal(CollectionPermissionLevel.ViewHidePasswords, privateNode.PermissionLevel);

        var sharedNode = family.VisibleCollections.Single(c => c.Id == "col-shared");
        Assert.Equal("共享", sharedNode.Name);
        Assert.Equal(18, sharedNode.ItemCount);
        Assert.True(sharedNode.CanEdit);
        Assert.True(sharedNode.CanViewPassword);
        Assert.Equal(CollectionPermissionLevel.Edit, sharedNode.PermissionLevel);

        // Add overlap: shared-0 is also placed into col-private and col-root; deduplicated count MUST remain 253!
        items[0].CollectionIds.Add("col-private");
        items[0].CollectionIds.Add("col-root");

        var dedupGroups = VaultTreeBuilder.BuildOrganizationGroups(orgs, collections, items);
        Assert.Equal(253, dedupGroups[0].ItemCount);
        Assert.Equal(253, dedupGroups[0].VisibleCollections[0].ItemCount);
        Assert.Equal(236, dedupGroups[0].VisibleCollections.Single(c => c.Id == "col-private").ItemCount);

        // Collapse root collection: only root node remains visible, count stays 253
        var colCollapsed = VaultTreeBuilder.BuildOrganizationGroups(
            orgs,
            collections,
            items,
            collapsedOrgIds: null,
            collapsedColKeys: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "col-root" });
        Assert.Single(colCollapsed[0].VisibleCollections);
        Assert.False(colCollapsed[0].VisibleCollections[0].IsExpanded);
        Assert.Equal(253, colCollapsed[0].VisibleCollections[0].ItemCount);

        // Collapse org group: VisibleCollections becomes empty while org ItemCount stays 253
        var orgCollapsed = VaultTreeBuilder.BuildOrganizationGroups(
            orgs,
            collections,
            items,
            collapsedOrgIds: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "org-family" });
        Assert.False(orgCollapsed[0].IsExpanded);
        Assert.Empty(orgCollapsed[0].VisibleCollections);
        Assert.Equal(253, orgCollapsed[0].ItemCount);
    }

    [Fact]
    public void NativeCoreBridge_ParseDirectoryResult_ParsesFoldersOrganizationsAndCollections()
    {
        string json = """
            {
              "ok": true,
              "folders": [
                { "id": "f-1", "name": "Work/Infra" }
              ],
              "organizations": [
                {
                  "id": "org-1",
                  "name": "Acme Family",
                  "role": "owner",
                  "enabled": true,
                  "can_create_collections": true,
                  "can_manage_all_collections": true
                }
              ],
              "collections": [
                {
                  "id": "col-1",
                  "name": "Default/Shared",
                  "organization": "Acme Family",
                  "organization_id": "org-1",
                  "read_only": true,
                  "hide_passwords": true,
                  "manage": false
                }
              ]
            }
            """;

        CoreDirectoryResult result = NativeCoreBridge.ParseDirectoryResult(json);
        Assert.True(result.Ok);
        Assert.Single(result.Folders);
        Assert.Equal("f-1", result.Folders[0].Id);
        Assert.Equal("Work/Infra", result.Folders[0].Name);

        Assert.Single(result.Organizations);
        Assert.Equal("org-1", result.Organizations[0].Id);
        Assert.Equal("owner", result.Organizations[0].Role);
        Assert.True(result.Organizations[0].Enabled);
        Assert.True(result.Organizations[0].CanCreateCollections);
        Assert.True(result.Organizations[0].CanManageAllCollections);

        Assert.Single(result.Collections);
        Assert.Equal("col-1", result.Collections[0].Id);
        Assert.Equal("org-1", result.Collections[0].OrganizationId);
        Assert.False(result.Collections[0].CanEdit);
        Assert.False(result.Collections[0].CanViewPassword);
        Assert.Equal(CollectionPermissionLevel.ViewHidePasswords, result.Collections[0].PermissionLevel);
    }

    [Fact]
    public void NativeCoreBridge_ParseVaultItemListAndDetail_ParsesPermissionsAndHiddenPassword()
    {
        string listJson = """
            {
              "ok": true,
              "items": [
                {
                  "id": "item-shared",
                  "name": "Shared Bank",
                  "username": "alice",
                  "uri_hosts": ["bank.example.test"],
                  "folder_id": "f-1",
                  "folder_name": "Finance",
                  "organization_id": "org-1",
                  "organization_name": "Acme",
                  "collection_ids": ["col-1", "col-2"],
                  "can_edit": false,
                  "can_view_password": false,
                  "favorite": true,
                  "has_totp": true,
                  "reprompt": false,
                  "item_type": "login",
                  "trashed": false,
                  "shared": true,
                  "revision_date": null,
                  "creation_date": null
                },
                {
                  "id": "item-legacy",
                  "name": "Legacy Personal",
                  "username": "bob",
                  "uri_hosts": [],
                  "folder_id": null,
                  "favorite": false,
                  "has_totp": false,
                  "reprompt": false,
                  "item_type": "login",
                  "trashed": false,
                  "shared": false
                }
              ]
            }
            """;

        VaultItemListResult list = NativeCoreBridge.ParseVaultItemListResult(listJson);
        Assert.True(list.Ok);
        Assert.Equal(2, list.Items.Count);

        var shared = list.Items[0];
        Assert.Equal("Finance", shared.FolderName);
        Assert.Equal("org-1", shared.OrganizationId);
        Assert.Equal("Acme", shared.OrganizationName);
        Assert.Equal(["col-1", "col-2"], shared.CollectionIds);
        Assert.False(shared.CanEdit);
        Assert.False(shared.CanViewPassword);

        // Missing booleans default safely to true
        var legacy = list.Items[1];
        Assert.True(legacy.CanEdit);
        Assert.True(legacy.CanViewPassword);
        Assert.Empty(legacy.CollectionIds!);

        byte[] detailUtf8 = Encoding.UTF8.GetBytes("""
            {
              "ok": true,
              "item": {
                "id": "item-shared",
                "item_type": "login",
                "name": "Shared Bank",
                "favorite": true,
                "trashed": false,
                "shared": true,
                "folder_id": "f-1",
                "folder_name": "Finance",
                "organization_id": "org-1",
                "organization_name": "Acme",
                "collection_ids": ["col-1"],
                "can_edit": false,
                "can_view_password": false,
                "notes": "visible note",
                "username": "alice",
                "password": null,
                "totp_uri": null,
                "totp_code": null,
                "totp_period": null,
                "totp_remaining": null,
                "uris": [{ "uri": "https://bank.example.test", "match_mode": "default" }]
              }
            }
            """);

        CoreItemDetailResult detailRes = NativeCoreBridge.ParseItemDetailResult(detailUtf8);
        Assert.True(detailRes.Ok);
        Assert.NotNull(detailRes.Item);
        Assert.Equal("f-1", detailRes.Item!.FolderId);
        Assert.Equal("Finance", detailRes.Item.FolderName);
        Assert.Equal("org-1", detailRes.Item.OrganizationId);
        Assert.Equal("Acme", detailRes.Item.OrganizationName);
        Assert.Equal(["col-1"], detailRes.Item.CollectionIds);
        Assert.False(detailRes.Item.CanEdit);
        Assert.False(detailRes.Item.CanViewPassword);
        Assert.Null(detailRes.Item.Password);
        Assert.Null(detailRes.Item.TotpUri);
    }

    [Fact]
    public void NativeCoreBridge_ParseOrgUsersCollectionDetailsAndBatchResults_HandlesValidAndNullNumbers()
    {
        string orgUsersJson = """
            {
              "ok": true,
              "users": [
                {
                  "id": "ou-1",
                  "user_id": "u-1",
                  "name": "Mio",
                  "email": "mio@example.test",
                  "role": "owner",
                  "status": 2
                },
                {
                  "id": "ou-2",
                  "user_id": null,
                  "name": null,
                  "email": "guest@example.test",
                  "role": "user",
                  "status": null
                }
              ]
            }
            """;

        CoreOrgUsersResult usersRes = NativeCoreBridge.ParseOrgUsersResult(orgUsersJson);
        Assert.True(usersRes.Ok);
        Assert.Equal(2, usersRes.Users.Count);
        Assert.Equal("ou-1", usersRes.Users[0].Id);
        Assert.Equal(2, usersRes.Users[0].Status);
        Assert.Null(usersRes.Users[1].UserId);
        Assert.Equal(0, usersRes.Users[1].Status);

        string detailsJson = """
            {
              "ok": true,
              "collection": {
                "id": "col-1",
                "organization_id": "org-1",
                "name": "Shared/Ops",
                "external_id": null,
                "users": [
                  { "id": "ou-1", "read_only": false, "hide_passwords": false, "manage": true },
                  { "id": "ou-2", "read_only": true, "hide_passwords": true, "manage": false }
                ]
              }
            }
            """;

        CoreCollectionDetailsResult detailsRes = NativeCoreBridge.ParseCollectionDetailsResult(detailsJson);
        Assert.True(detailsRes.Ok);
        Assert.NotNull(detailsRes.Collection);
        Assert.Equal("col-1", detailsRes.Collection!.Id);
        Assert.Equal("Shared/Ops", detailsRes.Collection.Name);
        Assert.Null(detailsRes.Collection.ExternalId);
        Assert.Equal(2, detailsRes.Collection.Users.Count);
        Assert.Equal(CollectionPermissionLevel.Manage, detailsRes.Collection.Users[0].ToPermissionLevel());
        Assert.Equal(CollectionPermissionLevel.ViewHidePasswords, detailsRes.Collection.Users[1].ToPermissionLevel());

        CoreBatchOperationResult batchOk = NativeCoreBridge.ParseBatchOperationResult(
            """{"ok":true,"affected_count":14}""");
        Assert.True(batchOk.Ok);
        Assert.Equal(14, batchOk.AffectedCount);

        CoreBatchOperationResult batchNullCount = NativeCoreBridge.ParseBatchOperationResult(
            """{"ok":false,"affected_count":null,"error_code":"KM-PERMISSION-DENIED","message":"denied"}""");
        Assert.False(batchNullCount.Ok);
        Assert.Equal(0, batchNullCount.AffectedCount);
        Assert.Equal("KM-PERMISSION-DENIED", batchNullCount.ErrorCode);
    }

    [Fact]
    public async Task NativeCoreBridge_AllNewDirectoryFfiExports_SafelyRejectWhenLoggedOut()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "kagimio-desktop-dir-ffi-" + Guid.NewGuid().ToString("N"));
        string isolatedDir = Path.Combine(tempRoot, "isolated-dir-profile");
        Directory.CreateDirectory(tempRoot);

        try
        {
            using var bridge = new NativeCoreBridge(isolatedDir);

            Assert.False(bridge.GetDirectory().Ok);
            Assert.False((await bridge.CreateFolderAsync("Work")).Ok);
            Assert.False((await bridge.RenameFolderAsync("f-1", "Work2")).Ok);
            Assert.False((await bridge.DeleteFolderAsync("f-1")).Ok);
            Assert.False((await bridge.MoveItemsToFolderAsync(["item-1"], "f-1")).Ok);
            Assert.False((await bridge.UpdateItemCollectionsAsync("item-1", ["col-1"])).Ok);
            Assert.False((await bridge.ShareItemsAsync(["item-1"], "org-1", ["col-1"])).Ok);
            Assert.False((await bridge.CloneItemsToPersonalAsync(["item-1"], null, false)).Ok);
            Assert.False((await bridge.ListOrganizationUsersAsync("org-1")).Ok);
            Assert.False((await bridge.GetCollectionDetailsAsync("org-1", "col-1")).Ok);
            Assert.False((await bridge.CreateCollectionAsync("org-1", "Team", [])).Ok);
            Assert.False((await bridge.UpdateCollectionAsync("org-1", "col-1", "Team2", [])).Ok);
            Assert.False((await bridge.DeleteCollectionAsync("org-1", "col-1")).Ok);
        }
        finally
        {
            if (Directory.Exists(tempRoot))
            {
                Directory.Delete(tempRoot, recursive: true);
            }
        }
    }

    [Fact]
    public void VaultSessionService_HiddenPasswordItem_NeverRevealsPasswordOrAllowsDuplicate()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "kagimio-hidden-pw-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            using var session = new VaultSessionService(
                new MatchingRuleEngine(),
                new TotpService(),
                dataDirectory: tempDir,
                windowsHelloService: new FakeHelloService(),
                protectedClipboardService: new FakeClipboardService());
            session.SessionState = CoreVaultState.Unlocked;

            var hiddenItem = new VaultItemModel
            {
                Id = "shared-hidden-1",
                Name = "Shared Ops",
                Username = "ops@example.test",
                Password = "SuperSecretHiddenPassword!1",
                TotpSecret = "JBSWY3DPEHPK3PXP",
                HasTotp = true,
                IsShared = true,
                OrganizationId = "org-1",
                CanEdit = false,
                CanViewPassword = false,
                IsFromNativeCore = false
            };
            session.Items.Add(hiddenItem);
            Assert.False(hiddenItem.IsPersonal);

            var secretResult = session.TryTakeLoginSecret(hiddenItem.Id);
            Assert.True(secretResult.Ok);
            Assert.NotNull(secretResult.Lease);
            using (secretResult.Lease!)
            {
                Assert.True(secretResult.Lease.HasUsername);
                Assert.Equal("ops@example.test", secretResult.Lease.ReadUsername());
                Assert.False(secretResult.Lease.HasPassword);
                Assert.Null(secretResult.Lease.ReadPassword());
                Assert.False(secretResult.Lease.HasTotp);
                Assert.Null(secretResult.Lease.ReadTotp());
            }

            Assert.Null(session.DuplicateItem(hiddenItem.Id));
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public void VaultViewModel_TreeFiltering_CoversPersonalUnassignedNestedFolderOrgAndCollectionSubtree()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "kagimio-vm-tree-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var matching = new MatchingRuleEngine();
            var totp = new TotpService();
            var loc = new LocalizationService();
            using var session = new VaultSessionService(
                matching,
                totp,
                dataDirectory: tempDir,
                windowsHelloService: new FakeHelloService(),
                protectedClipboardService: new FakeClipboardService());
            session.SessionState = CoreVaultState.Unlocked;

            session.Folders.Add(new CoreFolderInfo("f-work", "Work"));
            session.Folders.Add(new CoreFolderInfo("f-aws", "Work/Cloud/AWS"));
            session.Folders.Add(new CoreFolderInfo("f-life", "Personal"));

            session.Organizations.Add(new CoreOrganizationInfo(
                Id: "org-family",
                Name: "十娘猫猫",
                Role: "owner",
                Enabled: true,
                CanCreateCollections: true,
                CanManageAllCollections: true));

            session.Collections.Add(new CoreCollectionInfo("col-root", "默认共享文件夹", "十娘猫猫", "org-family", false, false, true));
            session.Collections.Add(new CoreCollectionInfo("col-shared", "默认共享文件夹/共享", "十娘猫猫", "org-family", false, false, false));
            session.Collections.Add(new CoreCollectionInfo("col-private", "默认共享文件夹/Private", "十娘猫猫", "org-family", true, true, false));

            session.Items.Add(new VaultItemModel { Id = "p-unassigned", Name = "Unassigned Personal" });
            session.Items.Add(new VaultItemModel { Id = "p-work", Name = "Work Mail", FolderId = "f-work", FolderName = "Work" });
            session.Items.Add(new VaultItemModel { Id = "p-aws", Name = "AWS Console", FolderId = "f-aws", FolderName = "Work/Cloud/AWS" });
            session.Items.Add(new VaultItemModel { Id = "p-trash", Name = "Old AWS", FolderId = "f-aws", IsTrashed = true });

            var sharedItem = new VaultItemModel
            {
                Id = "s-shared",
                Name = "Shared Netflix",
                IsShared = true,
                OrganizationId = "org-family",
                OrganizationName = "十娘猫猫",
                CanEdit = true,
                CanViewPassword = true
            };
            sharedItem.CollectionIds.Add("col-shared");
            session.Items.Add(sharedItem);

            var privateItem = new VaultItemModel
            {
                Id = "s-private",
                Name = "Private Server",
                IsShared = true,
                OrganizationId = "org-family",
                OrganizationName = "十娘猫猫",
                FolderId = "f-life",
                CanEdit = false,
                CanViewPassword = false
            };
            privateItem.CollectionIds.Add("col-private");
            session.Items.Add(privateItem);

            var vm = new VaultViewModel(session, matching, new PasswordGeneratorService(), totp, loc);

            Assert.Equal(5, vm.AllCount);
            Assert.Equal(3, vm.PersonalCount);
            Assert.Equal(1, vm.UnassignedCount); // p-unassigned only (personal items without folderId)
            Assert.Equal(2, vm.SharedCount);
            Assert.True(vm.HasFolders);
            Assert.True(vm.HasOrganizations);

            // PersonalVault filter
            vm.SelectCategoryCommand.Execute(VaultFilterCategory.PersonalVault);
            Assert.Equal(3, vm.FilteredItems.Count);
            Assert.All(vm.FilteredItems, i => Assert.True(i.IsPersonal));

            // UnassignedFolder filter (scoped to My Space personal items only)
            vm.SelectCategoryCommand.Execute(VaultFilterCategory.UnassignedFolder);
            Assert.Single(vm.FilteredItems);
            Assert.All(vm.FilteredItems, i => Assert.True(i.IsPersonal && string.IsNullOrWhiteSpace(i.FolderId)));

            // Shared filter (all organizations combined)
            vm.SelectCategoryCommand.Execute(VaultFilterCategory.Shared);
            Assert.Equal(2, vm.FilteredItems.Count);
            Assert.All(vm.FilteredItems, i => Assert.True(i.IsShared));
            Assert.True(vm.HasFolderBreadcrumb);

            // Nested Folder subtree filter (Work includes Work + Work/Cloud/AWS)
            var workNode = vm.VisibleFolderNodes.Single(n => n.Id == "f-work");
            vm.SelectFolderNodeCommand.Execute(workNode);
            Assert.Equal(VaultFilterCategory.Folder, vm.SelectedCategory);
            Assert.Equal(2, vm.FilteredItems.Count);
            Assert.True(vm.HasFolderBreadcrumb);
            Assert.Equal("Work", vm.ActiveBreadcrumbText);

            // Collapse Work hides virtual Cloud & AWS children
            vm.ToggleFolderExpandCommand.Execute(workNode);
            Assert.DoesNotContain(vm.VisibleFolderNodes, n => n.Id == "f-aws");
            vm.ToggleFolderExpandCommand.Execute(vm.VisibleFolderNodes.Single(n => n.Id == "f-work"));
            Assert.Contains(vm.VisibleFolderNodes, n => n.Id == "f-aws");

            // Organization filter
            var orgGroup = Assert.Single(vm.OrganizationGroups);
            vm.SelectOrganizationGroupCommand.Execute(orgGroup);
            Assert.Equal(VaultFilterCategory.Organization, vm.SelectedCategory);
            Assert.Equal(2, vm.FilteredItems.Count);

            // Parent Collection subtree aggregation (默认共享文件夹 includes 共享 + Private)
            var rootCol = orgGroup.VisibleCollections.Single(c => c.Id == "col-root");
            vm.SelectCollectionNodeCommand.Execute(rootCol);
            Assert.Equal(VaultFilterCategory.Collection, vm.SelectedCategory);
            Assert.Equal(2, vm.FilteredItems.Count);
            Assert.Contains("默认共享文件夹", vm.ActiveBreadcrumbText, StringComparison.Ordinal);

            // Child Collection filter
            var privateCol = orgGroup.VisibleCollections.Single(c => c.Id == "col-private");
            Assert.True(privateCol.ShowReadOnlyIcon);
            Assert.True(privateCol.ShowHiddenPasswordIcon);
            vm.SelectCollectionNodeCommand.Execute(privateCol);
            Assert.Single(vm.FilteredItems);
            Assert.Equal("s-private", vm.FilteredItems[0].Id);

            // Clear directory selection jumps back to All
            vm.ClearDirectorySelectionCommand.Execute(null);
            Assert.Equal(VaultFilterCategory.All, vm.SelectedCategory);
            Assert.False(vm.HasFolderBreadcrumb);
            Assert.Equal(5, vm.FilteredItems.Count);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task VaultViewModel_PermissionEnforcement_GuardsReadOnlyAndHiddenPasswordItems()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "kagimio-vm-perm-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var matching = new MatchingRuleEngine();
            var totp = new TotpService();
            var loc = new LocalizationService();
            using var session = new VaultSessionService(
                matching,
                totp,
                dataDirectory: tempDir,
                windowsHelloService: new FakeHelloService(),
                protectedClipboardService: new FakeClipboardService());
            session.SessionState = CoreVaultState.Unlocked;

            var readOnlyItem = new VaultItemModel
            {
                Id = "item-ro",
                Name = "Shared ReadOnly",
                Username = "viewer@example.test",
                Password = "ViewablePassword!1",
                TotpSecret = "JBSWY3DPEHPK3PXP",
                HasTotp = true,
                IsShared = true,
                OrganizationId = "org-1",
                CanEdit = false,
                CanViewPassword = true
            };
            var hiddenPwItem = new VaultItemModel
            {
                Id = "item-hidden",
                Name = "Shared HiddenPw",
                Username = "ops@example.test",
                Password = "SecretPassword!2",
                TotpSecret = "JBSWY3DPEHPK3PXP",
                HasTotp = true,
                IsShared = true,
                OrganizationId = "org-1",
                CanEdit = false,
                CanViewPassword = false
            };
            session.Items.Add(readOnlyItem);
            session.Items.Add(hiddenPwItem);

            var vm = new VaultViewModel(session, matching, new PasswordGeneratorService(), totp, loc);

            // 1. Read-only item: cannot edit, trash, or toggle favorite; CAN view/copy password
            vm.SelectItem(readOnlyItem.Id);
            Assert.False(vm.CanEditSelectedItem);
            Assert.True(vm.IsSelectedItemReadOnly);
            Assert.True(vm.CanViewSelectedPassword);
            Assert.True(vm.ShowSelectedItemTotp);
            Assert.True(vm.CanCloneSelectedItemToPersonal);

            await vm.OpenEditItemCommand.ExecuteAsync(null);
            Assert.False(vm.IsEditorOpen);

            await vm.MoveToTrashCommand.ExecuteAsync(null);
            Assert.False(readOnlyItem.IsTrashed);

            await vm.ToggleFavoriteCommand.ExecuteAsync(null);
            Assert.False(readOnlyItem.IsFavorite);

            // 2. Hidden-password item: cannot reveal/copy password or TOTP, cannot duplicate or clone
            vm.SelectItem(hiddenPwItem.Id);
            Assert.False(vm.CanEditSelectedItem);
            Assert.False(vm.CanViewSelectedPassword);
            Assert.True(vm.IsSelectedPasswordHidden);
            Assert.False(vm.ShowSelectedItemTotp);
            Assert.False(vm.CanCloneSelectedItemToPersonal);
            Assert.False(vm.CanDuplicateSelectedItem);

            vm.ToggleRevealPasswordCommand.Execute(null);
            Assert.False(vm.IsPasswordRevealed);
            Assert.Null(vm.RevealedPassword);
            Assert.False(vm.CopyPassword());
            Assert.False(vm.CopyTotp());

            int countBeforeDup = session.Items.Count;
            vm.DuplicateItemCommand.Execute(null);
            Assert.Equal(countBeforeDup, session.Items.Count);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task VaultViewModel_TransferWizardsCollectionAdminAndEditorDirectoryChoices_WorkEndToEnd()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "kagimio-vm-wizard-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);

        try
        {
            var matching = new MatchingRuleEngine();
            var totp = new TotpService();
            var loc = new LocalizationService();
            using var session = new VaultSessionService(
                matching,
                totp,
                dataDirectory: tempDir,
                windowsHelloService: new FakeHelloService(),
                protectedClipboardService: new FakeClipboardService());
            session.SessionState = CoreVaultState.Unlocked;

            session.Folders.Add(new CoreFolderInfo("f-work", "Work"));
            session.Organizations.Add(new CoreOrganizationInfo("org-1", "Team", "owner", true, true, true));
            session.Collections.Add(new CoreCollectionInfo("col-edit", "Team/Dev", "Team", "org-1", false, false, true));
            session.Collections.Add(new CoreCollectionInfo("col-ro", "Team/ReadOnly", "Team", "org-1", true, false, false));

            var personalItem = new VaultItemModel { Id = "p-1", Name = "Personal Key", FolderId = "f-work" };
            var sharedItem = new VaultItemModel
            {
                Id = "s-1",
                Name = "Team Deploy",
                IsShared = true,
                OrganizationId = "org-1",
                OrganizationName = "Team",
                CanEdit = true,
                CanViewPassword = true
            };
            sharedItem.CollectionIds.Add("col-edit");
            session.Items.Add(personalItem);
            session.Items.Add(sharedItem);

            var vm = new VaultViewModel(session, matching, new PasswordGeneratorService(), totp, loc);

            // Mode 1: Share personal folder wizard
            var workNode = vm.VisibleFolderNodes.Single(n => n.Id == "f-work");
            vm.OpenShareFolderWizardCommand.Execute(workNode);
            Assert.True(vm.IsTransferDialogOpen);
            Assert.Equal(TransferWizardMode.ShareToOrganization, vm.TransferMode);
            Assert.True(vm.IsTransferFolderBatch);
            Assert.True(vm.ShowTransferParentColPicker);
            Assert.Single(vm.TransferTargetOrgs);
            Assert.True(vm.DismissOpenModals());
            Assert.False(vm.IsTransferDialogOpen);

            // Mode 2: Organize shared folder wizard + 1-click mirror availability
            var editColNode = vm.OrganizationGroups[0].VisibleCollections.Single(c => c.Id == "col-edit");
            vm.OpenOrganizeCollectionWizardCommand.Execute(editColNode);
            Assert.True(vm.IsTransferDialogOpen);
            Assert.Equal(TransferWizardMode.OrganizeToMyFolder, vm.TransferMode);
            Assert.True(vm.CanMirrorCollectionStructure);
            vm.CloseTransferDialogCommand.Execute(null);

            // Mode 3: Clone shared folder wizard (trash originals enabled when all items editable)
            vm.OpenCloneCollectionWizardCommand.Execute(editColNode);
            Assert.True(vm.IsTransferDialogOpen);
            Assert.Equal(TransferWizardMode.CloneToPersonal, vm.TransferMode);
            Assert.True(vm.CanTransferTrashOriginals);
            vm.CloseTransferDialogCommand.Execute(null);

            // Mode 4: Adjust shared item collections wizard
            vm.SelectItem(sharedItem.Id);
            vm.OpenAdjustItemCollectionsWizardCommand.Execute(null);
            Assert.True(vm.IsTransferDialogOpen);
            Assert.Equal(TransferWizardMode.AdjustCollections, vm.TransferMode);
            Assert.Single(vm.TransferTargetCollections);
            Assert.True(vm.TransferTargetCollections[0].IsSelected);
            vm.CloseTransferDialogCommand.Execute(null);

            // Member 5-level permission row index round-trip
            var memberRow = new CollectionMemberRowViewModel("ou-1", "Mio", "mio@example.test", CollectionPermissionLevel.View);
            foreach (CollectionPermissionLevel level in Enum.GetValues<CollectionPermissionLevel>())
            {
                memberRow.Permission = level;
                int idx = memberRow.PermissionIndex;
                memberRow.PermissionIndex = idx;
                Assert.Equal(level, memberRow.Permission);
            }

            // Editor creates item directly into writable shared collection when selected in org context
            vm.SelectCollectionNodeCommand.Execute(editColNode);
            vm.OpenNewItemCommand.Execute(null);
            Assert.True(vm.IsEditorOpen);
            Assert.True(vm.IsDraftOrganizationSelected);
            Assert.Single(vm.DraftCollectionChoices);
            Assert.True(vm.DraftCollectionChoices[0].IsSelected);

            vm.DraftName = "New Org Secret";
            vm.DraftUsername = "bot@team.test";
            vm.DraftPassword = "OrgSecretPassword!9";
            await vm.SaveItemCommand.ExecuteAsync(null);
            Assert.False(vm.IsEditorOpen);
            var created = Assert.Single(session.Items, i => i.Name == "New Org Secret");
            Assert.Equal("org-1", created.OrganizationId);
            Assert.Contains("col-edit", created.CollectionIds);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private sealed class FakeHelloService : IWindowsHelloService
    {
        public Task<WindowsHelloAvailability> CheckAvailabilityAsync(CancellationToken ct = default) =>
            Task.FromResult(new WindowsHelloAvailability(false, DeviceUnlockProtectionTier.Unavailable, "Unavailable"));

        public Task<WindowsHelloEnrollResult> EnrollAsync(string accountKey, nint ownerHwnd = 0, CancellationToken ct = default) =>
            Task.FromResult(new WindowsHelloEnrollResult(false, null, null, DeviceUnlockProtectionTier.Unavailable, DeviceUnlockFailureReason.Unavailable, "Unavailable"));

        public Task<WindowsHelloUnlockResult> UnlockAsync(string accountKey, byte[] handle, nint ownerHwnd = 0, CancellationToken ct = default) =>
            Task.FromResult(new WindowsHelloUnlockResult(false, null, DeviceUnlockProtectionTier.Unavailable, DeviceUnlockFailureReason.Unavailable, "Unavailable"));

        public Task RemoveCredentialAsync(string accountKey, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeClipboardService : IProtectedClipboardService
    {
        public int ActiveClearRemainingSeconds => 0;

        public event EventHandler<int>? ClearCountdownChanged
        {
            add { }
            remove { }
        }

        public bool CopyText(string text, bool isSensitive, bool excludeFromHistory, int autoClearSeconds) => true;

        public bool CopySecret(ReadOnlySpan<char> secret, bool excludeFromHistory, int autoClearSeconds) => true;

        public bool ClearNowIfOwned() => false;

        public void Dispose()
        {
        }
    }
}
