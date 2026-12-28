using KagiMio.Desktop.Models;
using KagiMio.Desktop.Services;
using KagiMio.Desktop.ViewModels;
using Xunit;

namespace KagiMio.Desktop.Tests;

public sealed class VaultRefreshTests : IDisposable
{
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("kagimio-refresh-");
    private readonly VaultSessionService _session;
    private readonly VaultViewModel _vault;

    public VaultRefreshTests()
    {
        var matching = new MatchingRuleEngine();
        var totp = new TotpService();
        _session = new VaultSessionService(matching, totp, _directory.FullName)
        {
            SessionState = CoreVaultState.Unlocked
        };
        _session.Folders.Add(new CoreFolderInfo("root", "Work"));
        _session.Folders.Add(new CoreFolderInfo("child", "Work/Mail"));
        _session.Organizations.Add(new CoreOrganizationInfo("team", "Team", "user", true, false, false));
        _session.Items.Add(new VaultItemModel { Id = "one", Name = "First" });
        _session.Items.Add(new VaultItemModel
        {
            Id = "two", Name = "邮件", NameEn = "Mailbox", FolderId = "child", IsFavorite = true
        });
        _session.Items.Add(new VaultItemModel
        {
            Id = "three", Name = "Another", UriRules = { new UriRuleModel { Pattern = "https://mail.example.test" } }
        });
        _session.Items.Add(new VaultItemModel { Id = "trashed", Name = "Mail", IsTrashed = true });
        _vault = new VaultViewModel(_session, matching, new PasswordGeneratorService(), totp, new LocalizationService());
    }

    [Fact]
    public void TypingKeepsIdenticalRowsAndSelectionUntilResultsChange()
    {
        _vault.SelectedItem = _session.Items[2];
        int resets = 0;
        _vault.FilteredItems.CollectionChanged += (_, _) => resets++;

        _vault.SearchQuery = "m";
        _vault.SearchQuery = "ma";
        _vault.SearchQuery = " MAiL ";
        Assert.Equal(1, resets);
        Assert.Equal(new[] { "two", "three" }, _vault.FilteredItems.Select(i => i.Id));
        Assert.Same(_session.Items[2], _vault.SelectedItem);

        _vault.SearchQuery = "mailbox";
        Assert.Equal(2, resets);
        Assert.Same(_session.Items[1], _vault.SelectedItem);

        _vault.SearchQuery = "mailbox missing";
        _vault.SearchQuery = "mailbox missing 2";
        Assert.Equal(3, resets);
        Assert.Null(_vault.SelectedItem);
        Assert.True(_vault.ShowSearchEmptyState);
    }

    [Fact]
    public void SameIdWithNewInstanceReplacesSelectionAndClearsReveal()
    {
        _vault.SearchQuery = "mailbox";
        _vault.IsPasswordRevealed = true;
        _vault.RevealedPassword = "test";
        var replacement = new VaultItemModel { Id = "two", Name = "Mailbox", CanViewPassword = false };
        _session.Items[1] = replacement;

        _vault.SearchQuery = "Mailbox";

        Assert.Same(replacement, Assert.Single(_vault.FilteredItems));
        Assert.Same(replacement, _vault.SelectedItem);
        Assert.False(_vault.CanViewSelectedPassword);
        Assert.False(_vault.IsPasswordRevealed);
        Assert.Null(_vault.RevealedPassword);
    }

    [Fact]
    public void DirectoryNavigationFiltersOnceAndSelectsTheRequestedRowDirectly()
    {
        int resets = 0;
        _vault.FilteredItems.CollectionChanged += (_, _) => resets++;
        var root = _vault.VisibleFolderNodes.Single(n => n.Id == "root");
        _vault.SelectFolderNodeCommand.Execute(root);
        Assert.Equal(1, resets);
        Assert.Same(_session.Items[1], _vault.SelectedItem);

        var organization = Assert.Single(_vault.OrganizationGroups);
        _vault.ToggleFolderExpandCommand.Execute(root);
        Assert.Same(organization, Assert.Single(_vault.OrganizationGroups));

        _vault.SearchQuery = "no match";
        var selections = new List<string?>();
        _vault.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(VaultViewModel.SelectedItem)) selections.Add(_vault.SelectedItem?.Id);
        };
        _vault.SelectItem("three");
        Assert.Equal(3, resets);
        Assert.Equal("three", Assert.Single(selections));
        Assert.Equal(VaultFilterCategory.All, _vault.SelectedCategory);
        Assert.Empty(_vault.SearchQuery);
    }

    [Fact]
    public async Task RemovingFavoriteRefreshesTheListAndFolderCountsOnce()
    {
        _vault.SelectedCategory = VaultFilterCategory.Favorites;
        int listChanges = 0, folderChanges = 0;
        _vault.FilteredItems.CollectionChanged += (_, _) => listChanges++;
        _vault.VisibleFolderNodes.CollectionChanged += (_, _) => folderChanges++;

        await _vault.ToggleFavoriteCommand.ExecuteAsync(null);

        Assert.Equal(1, listChanges);
        Assert.Equal(1, folderChanges);
        Assert.Equal(0, _vault.FavoritesCount);
        Assert.Equal(1, _vault.TrashCount);
        Assert.Empty(_vault.FilteredItems);
    }

    public void Dispose()
    {
        _session.Dispose();
        _directory.Delete(recursive: true);
    }
}
