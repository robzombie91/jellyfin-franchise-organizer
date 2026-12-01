using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Interrupted writes, export and import (R-6).</summary>
public sealed class RecoveryTests : IDisposable
{
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

    private async Task<StoredFranchise> Create(string name, string key)
        => await _w.Create(name, _w.Series("Kai " + key, key + "1"), _w.Series("Super " + key, key + "2"));

    [Fact]
    public async Task LostMainFileIsRestoredFromBackup()
    {
        // The state left by an interruption between quarantine and restore.
        var stored = await Create("A", "a");
        File.Delete(_w.MainFile(stored.Document.Id));

        var loaded = Assert.Single(await _w.NewStore().ListAsync());

        Assert.Equal(stored.ETag, loaded.ETag);
        Assert.True(File.Exists(_w.MainFile(stored.Document.Id)));
    }

    [Fact]
    public async Task DeletedFranchiseIsNotResurrected()
    {
        var stored = await Create("A", "a");
        await _w.Store.DeleteAsync(stored.Document.Id, stored.ETag);
        var store = _w.NewStore();
        Assert.Empty(store.ListIds());
        Assert.Null(await store.GetAsync(stored.Document.Id));
    }

    [Fact]
    public async Task TruncatedFileAndLeftoverTemporaryFileAreRecovered()
    {
        var stored = await Create("A", "a");
        var main = _w.MainFile(stored.Document.Id);
        var temp = Path.Combine(Path.GetDirectoryName(main)!, $".{Path.GetFileName(main)}.interrupted.tmp");
        File.WriteAllText(temp, "{\"schema");
        File.WriteAllBytes(main, File.ReadAllBytes(main)[..40]);

        var loaded = Assert.Single(await _w.NewStore().ListAsync());

        Assert.Equal(stored.ETag, loaded.ETag);
        Assert.False(File.Exists(temp));
    }

    [Fact]
    public async Task ExportWipeImportRestoresIdentically()
    {
        var first = await Create("A", "a");
        first = await _w.Store.UpdateAsync(first.Document.Id, first.ETag, d => d with { Name = "A edited" });
        var second = await Create("B", "b");
        await _w.Projector.SyncAsync(second.Document.Id);
        var before = await _w.Store.ListAsync();
        var export = await new BackupService(_w.Store).ExportAsync();
        foreach (var directory in Directory.GetDirectories(_w.Root))
        {
            Directory.Delete(directory, true);
        }

        var result = await new BackupService(_w.Store).ImportAsync(export);

        Assert.Equal(2, result.Restored.Count);
        Assert.Empty(result.Skipped);
        Assert.Equal(before.Select(f => f.ETag), (await _w.Store.ListAsync()).Select(f => f.ETag));
    }

    [Fact]
    public async Task ImportNeverOverwritesAnExistingFranchise()
    {
        var stored = await Create("A", "a");
        var backup = new BackupService(_w.Store);
        var export = await backup.ExportAsync();
        var newer = await _w.Store.UpdateAsync(stored.Document.Id, stored.ETag, d => d with { Name = "Newer" });

        var result = await backup.ImportAsync(export);

        Assert.Equal([stored.Document.Id], result.Skipped);
        Assert.Equal(newer.ETag, (await _w.Store.GetAsync(stored.Document.Id))!.ETag);
    }

    [Fact]
    public async Task ImportReplacesAFranchiseDamagedBeyondRecovery()
    {
        var stored = await Create("A", "a");
        var id = stored.Document.Id;
        var backup = new BackupService(_w.Store);
        var export = await backup.ExportAsync();
        var backups = Path.Combine(_w.Root, "backups", id.ToString("N"));
        File.WriteAllText(_w.MainFile(id), "garbage");
        for (var revision = 100; revision < 100 + FranchiseStore.BackupsKept; revision++)
        {
            File.WriteAllText(Path.Combine(backups, $"{revision:D12}.json"), "garbage");
        }

        File.Delete(Path.Combine(backups, "000000000001.json"));

        var result = await backup.ImportAsync(export);

        Assert.Equal([id], result.Restored);
        Assert.Equal(stored.ETag, (await _w.Store.GetAsync(id))!.ETag);
        Assert.Single(Directory.GetFiles(backups));
        Assert.True(Directory.GetFiles(Path.Combine(_w.Root, "quarantine")).Length > FranchiseStore.BackupsKept);
    }

    [Fact]
    public async Task ImportLeavesANewerSchemaUntouched()
    {
        var stored = await Create("A", "a");
        var backup = new BackupService(_w.Store);
        var export = await backup.ExportAsync();
        var newer = File.ReadAllText(_w.MainFile(stored.Document.Id)).Replace("\"schemaVersion\": 3", "\"schemaVersion\": 4");
        File.WriteAllText(_w.MainFile(stored.Document.Id), newer);

        var result = await backup.ImportAsync(export);

        Assert.Equal([stored.Document.Id], result.Skipped);
        Assert.Equal(newer, File.ReadAllText(_w.MainFile(stored.Document.Id)));
    }

    [Fact]
    public async Task DeletionDuringAScanIsNotReportedAsDamage()
    {
        for (var round = 0; round < 20; round++)
        {
            var stored = await Create($"R{round}", $"r{round}");
            var scan = Task.Run(() => _w.Store.ScanAsync());
            await _w.Store.DeleteAsync(stored.Document.Id, stored.ETag);
            Assert.Empty((await scan).Unreadable);
        }
    }

    [Fact]
    public async Task CleanupReportsUnreadableFranchisesAndDeletesNothingForThem()
    {
        var stored = await Create("A", "a");
        var id = stored.Document.Id;
        await _w.Projector.SyncAsync(id);
        Directory.Delete(Path.Combine(_w.Root, "backups"), true);
        File.WriteAllText(_w.MainFile(id), "garbage");
        Directory.CreateDirectory(Path.Combine(_w.Root, "backups", id.ToString("N")));

        var result = Assert.Single(await _w.Projector.CleanupAsync());

        Assert.Equal((id, Projection.CleanupOutcome.Failed), (result.FranchiseId, result.Outcome));
        Assert.Single(_w.Collections.Sets);
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"exportVersion\":2,\"franchises\":[]}")]
    [InlineData("{\"exportVersion\":1,\"franchises\":[null]}")]
    public async Task InvalidImportIsRefused(string json)
    {
        var refusal = await Assert.ThrowsAsync<FranchiseException>(() => new BackupService(_w.Store).ImportAsync(json));
        Assert.Equal(FranchiseError.Invalid, refusal.Error);
    }

    [Fact]
    public async Task OneInvalidEntryImportsNothing()
    {
        await Create("A", "a");
        await Create("B", "b");
        var backup = new BackupService(_w.Store);
        var export = (await backup.ExportAsync()).Replace("\"name\": \"B\"", "\"name\": \" \"");
        foreach (var directory in Directory.GetDirectories(_w.Root))
        {
            Directory.Delete(directory, true);
        }

        await Assert.ThrowsAsync<FranchiseException>(() => backup.ImportAsync(export));

        Assert.Empty(_w.Store.ListIds());
    }
}
