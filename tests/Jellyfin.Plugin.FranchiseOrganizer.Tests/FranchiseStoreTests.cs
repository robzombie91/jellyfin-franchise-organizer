using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

public sealed class FranchiseStoreTests : IDisposable
{
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

    private Task<StoredFranchise> Create(string name = "Dragon Ball") => _w.Create(name, _w.Series("Kai " + name, name + "1"), _w.Series("Super " + name, name + "2"));

    private static async Task<FranchiseError> Refusal(Func<Task> action) => (await Assert.ThrowsAsync<FranchiseException>(action)).Error;

    /// <summary>F-0: the flat presentation and its overrides survive a reload.</summary>
    [Fact]
    public async Task FlatViewWithOverridesRoundTrips()
    {
        var draft = _w.Draft("Dragon Ball", _w.Series("Kai", "1"), _w.Series("Super", "2"));
        var view = draft.Views[0];
        var overrides = new List<SectionOverride>
        {
            new() { Key = new SectionKey(view.Nodes[1].Id, 1), DisplayName = "God of Destruction", DisplayNumber = 8, Position = 7.5, Hidden = false },
            new() { Key = new SectionKey(view.Nodes[0].Id, 0), Hidden = true }
        };
        var created = await _w.Store.CreateAsync(draft with { Views = [view with { Presentation = Presentation.Flat, SectionOverrides = overrides }] });

        var loaded = await _w.NewStore().GetAsync(draft.Id);

        Assert.NotNull(loaded);
        Assert.Equal(created.ETag, loaded.ETag);
        Assert.Equal(Presentation.Flat, loaded.Document.Views[0].Presentation);
        Assert.Equal(overrides, loaded.Document.Views[0].SectionOverrides);
        Assert.All(loaded.Document.Views[0].Nodes, n => Assert.IsType<SeriesNode>(n));
        Assert.Equal("1", loaded.Document.Sources[0].Ref.ProviderIds["Tvdb"]);
    }

    [Fact]
    public async Task UpdateRequiresACurrentETag()
    {
        var first = await Create();
        var id = first.Document.Id;

        Assert.Equal(FranchiseError.PreconditionRequired, await Refusal(() => _w.Store.UpdateAsync(id, null, d => d)));
        var second = await _w.Store.UpdateAsync(id, first.ETag, d => d with { Name = "Second" });
        Assert.Equal(FranchiseError.PreconditionFailed, await Refusal(() => _w.Store.UpdateAsync(id, first.ETag, d => d with { Name = "Stale" })));
        Assert.Equal(FranchiseError.PreconditionFailed, await Refusal(() => _w.Store.UpdateAsync(id, "*", d => d)));

        Assert.Equal(2, second.Document.Revision);
        Assert.NotEqual(first.ETag, second.ETag);
        Assert.Equal("Second", (await _w.Store.GetAsync(id))!.Document.Name);
    }

    /// <summary>SG-5.</summary>
    [Fact]
    public async Task ParallelWritersProduceExactlyOneSuccess()
    {
        var first = await Create();
        var attempts = Enumerable.Range(0, 20).Select(i => Task.Run(async () =>
        {
            try
            {
                await _w.Store.UpdateAsync(first.Document.Id, first.ETag, d => d with { Name = $"writer {i}" });
                return true;
            }
            catch (FranchiseException ex) when (ex.Error == FranchiseError.PreconditionFailed)
            {
                return false;
            }
        }));

        var results = await Task.WhenAll(attempts);

        Assert.Single(results, r => r);
        Assert.Equal(2, (await _w.Store.GetAsync(first.Document.Id))!.Document.Revision);
    }

    [Fact]
    public async Task DeleteRequiresACurrentETagAndKeepsACopy()
    {
        var stored = await Create();
        var id = stored.Document.Id;

        Assert.Equal(FranchiseError.PreconditionRequired, await Refusal(() => _w.Store.DeleteAsync(id, "")));
        Assert.Equal(FranchiseError.PreconditionFailed, await Refusal(() => _w.Store.DeleteAsync(id, "\"r9-0\"")));
        await _w.Store.DeleteAsync(id, stored.ETag);

        Assert.Null(await _w.Store.GetAsync(id));
        Assert.Single(Directory.GetFiles(Path.Combine(_w.Root, "deleted")));
        Assert.Equal(FranchiseError.NotFound, await Refusal(() => _w.Store.UpdateAsync(id, stored.ETag, d => d)));
    }

    /// <summary>PoC-8.</summary>
    [Theory]
    [InlineData("{ not json")]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("""{"schemaVersion":1}""")]
    public async Task CorruptFileIsQuarantinedAndRestoredWhileOthersKeepLoading(string content)
    {
        var broken = await Create("A");
        var latest = await _w.Store.UpdateAsync(broken.Document.Id, broken.ETag, d => d with { Name = "A2" });
        var healthy = await Create("B");
        File.WriteAllText(_w.MainFile(broken.Document.Id), content);

        var all = await _w.NewStore().ListAsync();

        Assert.Equal(["A2", "B"], all.Select(f => f.Document.Name));
        Assert.Equal(latest.ETag, all[0].ETag);
        Assert.Equal(healthy.ETag, all[1].ETag);
        var quarantined = Assert.Single(Directory.GetFiles(Path.Combine(_w.Root, "quarantine")));
        Assert.Equal(content, File.ReadAllText(quarantined));
    }

    [Fact]
    public async Task UnknownPropertyIsNotSilentlyDropped()
    {
        var stored = await Create();
        var file = _w.MainFile(stored.Document.Id);
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"revision\"", "\"extra\": 1, \"revision\""));

        Assert.NotNull(await _w.Store.GetAsync(stored.Document.Id));

        Assert.Contains("extra", File.ReadAllText(Assert.Single(Directory.GetFiles(Path.Combine(_w.Root, "quarantine")))));
    }

    [Fact]
    public async Task CorruptWithoutBackupIsUnavailableButPreserved()
    {
        var stored = await Create();
        Directory.Delete(Path.Combine(_w.Root, "backups"), true);
        File.WriteAllText(_w.MainFile(stored.Document.Id), "garbage");

        Assert.Null(await _w.Store.GetAsync(stored.Document.Id));
        Assert.Single(Directory.GetFiles(Path.Combine(_w.Root, "quarantine")));
        // Still reported on later scans and after a restart.
        Assert.Equal([stored.Document.Id], (await _w.NewStore().ScanAsync()).Unreadable);
        Assert.Equal([stored.Document.Id], (await _w.NewStore().ScanAsync()).Unreadable);
    }

    [Fact]
    public async Task NewerSchemaIsLeftUntouched()
    {
        var stored = await Create();
        var file = _w.MainFile(stored.Document.Id);
        var newer = File.ReadAllText(file).Replace("\"schemaVersion\": 1", "\"schemaVersion\": 5");
        File.WriteAllText(file, newer);

        Assert.Empty(await _w.Store.ListAsync());
        Assert.Equal(FranchiseError.Conflict, await Refusal(() => _w.Store.UpdateAsync(stored.Document.Id, stored.ETag, d => d)));
        Assert.Equal(newer, File.ReadAllText(file));
        Assert.False(Directory.Exists(Path.Combine(_w.Root, "quarantine")));
    }

    [Fact]
    public async Task InvalidEditLeavesTheFileUnchanged()
    {
        var stored = await Create();
        var before = File.ReadAllText(_w.MainFile(stored.Document.Id));

        Assert.Equal(FranchiseError.Invalid, await Refusal(() => _w.Store.UpdateAsync(stored.Document.Id, stored.ETag, d => d with { Sources = [] })));

        Assert.Equal(before, File.ReadAllText(_w.MainFile(stored.Document.Id)));
    }

    [Fact]
    public async Task BackupsArePrunedAndNoTemporaryFilesRemain()
    {
        var stored = await Create();
        for (var i = 0; i < FranchiseStore.BackupsKept + 5; i++)
        {
            stored = await _w.Store.UpdateAsync(stored.Document.Id, stored.ETag, d => d);
        }

        var backups = Directory.GetFiles(Path.Combine(_w.Root, "backups", stored.Document.Id.ToString("N")));
        Assert.Equal(FranchiseStore.BackupsKept, backups.Length);
        Assert.Empty(Directory.GetFiles(_w.Root, "*.tmp", SearchOption.AllDirectories));
    }

    /// <summary>L-4: a failed backup keeps the edit, is reported, and clears after the next good backup.</summary>
    [Fact]
    public async Task FailedBackupIsReportedUntilTheNextGoodBackup()
    {
        var stored = await Create();
        var backups = Path.Combine(_w.Root, "backups", stored.Document.Id.ToString("N"));
        Directory.Delete(backups, true);
        File.WriteAllText(backups, "not a folder"); // the backup folder cannot be created

        stored = await _w.Store.UpdateAsync(stored.Document.Id, stored.ETag, d => d with { Name = "Renamed" });

        Assert.Equal("Renamed", (await _w.NewStore().GetAsync(stored.Document.Id))!.Document.Name);
        var problem = Assert.Single(_w.Store.BackupProblems);
        Assert.Equal(stored.Document.Id, problem.Id);
        Assert.Equal("Renamed", problem.Name);

        File.Delete(backups);
        await _w.Store.UpdateAsync(stored.Document.Id, stored.ETag, d => d);

        Assert.Empty(_w.Store.BackupProblems);
        Assert.Single(Directory.GetFiles(backups));
    }

    [Fact]
    public async Task DeletingAFranchiseClearsItsBackupProblem()
    {
        var stored = await Create();
        var backups = Path.Combine(_w.Root, "backups", stored.Document.Id.ToString("N"));
        Directory.Delete(backups, true);
        File.WriteAllText(backups, "not a folder");
        stored = await _w.Store.UpdateAsync(stored.Document.Id, stored.ETag, d => d);
        Assert.Single(_w.Store.BackupProblems);
        File.Delete(backups);

        await _w.Store.DeleteAsync(stored.Document.Id, stored.ETag);

        Assert.Empty(_w.Store.BackupProblems);
    }
}
