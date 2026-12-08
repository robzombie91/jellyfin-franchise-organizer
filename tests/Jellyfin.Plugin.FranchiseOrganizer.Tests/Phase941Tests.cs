using System.Text.Json;
using Jellyfin.Plugin.FranchiseOrganizer.Api;
using Jellyfin.Plugin.FranchiseOrganizer.Library;
using Jellyfin.Plugin.FranchiseOrganizer.Model;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Phase 9.4.1A: viewing-mode visibility (settings file) and named viewing-order visibility (franchise document).</summary>
public sealed class Phase941Tests : IDisposable
{
    private static readonly Guid User = Guid.NewGuid();
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
    private readonly World _w = new();
    private readonly MediaItem _kai;
    private readonly MediaItem _super;

    public Phase941Tests()
    {
        _kai = _w.Series("Dragon Ball Kai", "1");
        _super = _w.Series("Dragon Ball Super", "2");
        _w.Users.AddSeasons(_kai.Id, 1, 2);
        _w.Users.AddSeasons(_super.Id, 1, 2);
        _w.Users.Names[_kai.Id] = "Dragon Ball Kai";
        _w.Users.Names[_super.Id] = "Dragon Ball Super";
    }

    public void Dispose() => _w.Dispose();

    private async Task<StoredFranchise> Edit(StoredFranchise f, Func<FranchiseDocument, FranchiseDocument> change) => await _w.Store.UpdateAsync(f.Document.Id, f.ETag, change);

    private static Microsoft.AspNetCore.Mvc.ControllerContext Context(Guid user) => new()
    {
        HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
        {
            User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim(ApiRequest.UserIdClaim, user.ToString("N"))], "test"))
        }
    };

    private static FranchiseError Refusal(Action edit) => Assert.Throws<FranchiseException>(edit).Error;

    private async Task<StoredFranchise> WithThreeOrders()
    {
        var f = await _w.Create("Dragon Ball", _kai, _super);
        f = await Edit(f, d => _w.Views.CreateView(d, new CreateViewRequest("Broadcast", null, f.Document.Views[0].Id)));
        return await Edit(f, d => _w.Views.CreateView(d, new CreateViewRequest("Release", null, f.Document.Views[0].Id)));
    }

    // ---- viewing modes

    [Fact]
    public void ModesDefaultToAllShownAndAFranchiseFileIsNotWrittenUntilSomethingChanges()
    {
        var id = Guid.NewGuid();
        var (hidden, def) = _w.Settings.ModesOf(id);
        Assert.Empty(hidden);
        Assert.Null(def);
        var version = _w.Settings.VersionOf(id);
        _w.Settings.Apply(id, new PresentationChange(HiddenModes: []), version);   // nothing to hide: no change, no new version, no file
        Assert.Equal(version, _w.Settings.VersionOf(id));
        Assert.False(File.Exists(Path.Combine(_w.Root, "settings.json")));
    }

    [Fact]
    public void ModesCanBeHiddenAndRestoredWithADefaultAndSurviveARestart()
    {
        var id = Guid.NewGuid();
        var v0 = _w.Settings.VersionOf(id);
        var v1 = _w.Settings.Apply(id, new PresentationChange(HiddenModes: ["grouped", "chronological"], DefaultMode: "manual"), v0);
        Assert.NotEqual(v0, v1);
        var again = new FranchiseSettings(_w.Root, NullLogger<FranchiseSettings>.Instance);   // a restart
        Assert.Equal(new[] { "grouped", "chronological" }, again.ModesOf(id).Hidden.ToArray());
        Assert.Equal("manual", again.ModesOf(id).Default);

        _w.Settings.Apply(id, new PresentationChange(HiddenModes: []), v1);   // restoring keeps the chosen default
        Assert.Empty(_w.Settings.ModesOf(id).Hidden);
        Assert.Equal("manual", _w.Settings.ModesOf(id).Default);
        _w.Settings.Apply(id, new PresentationChange(DefaultMode: ""), _w.Settings.VersionOf(id));
        Assert.Equal(_w.Settings.VersionOf(id), v0);   // back to the unconfigured state, byte for byte
    }

    [Fact]
    public void ModeRulesAreEnforcedTheLastModeAndTheDefaultCannotBeHidden()
    {
        var id = Guid.NewGuid();
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Settings.Apply(id, new PresentationChange(HiddenModes: ["flat", "grouped", "manual", "chronological"]), null)));
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Settings.Apply(id, new PresentationChange(HiddenModes: ["bogus"]), null)));
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Settings.Apply(id, new PresentationChange(DefaultMode: "bogus"), null)));
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Settings.Apply(id, new PresentationChange(HiddenModes: ["manual"], DefaultMode: "manual"), null)));
        _w.Settings.Apply(id, new PresentationChange(DefaultMode: "manual"), null);
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Settings.Apply(id, new PresentationChange(HiddenModes: ["manual"]), null)));   // hides the stored default
        Assert.Empty(_w.Settings.ModesOf(id).Hidden);   // a refused request changed nothing
    }

    [Fact]
    public void ModeChangesUseTheSameVersionCheckAsTheRestOfAppearance()
    {
        var id = Guid.NewGuid();
        var stale = _w.Settings.VersionOf(id);
        _w.Settings.Apply(id, new PresentationChange(HiddenModes: ["flat"]), stale);
        Assert.Equal(FranchiseError.PreconditionFailed, Refusal(() => _w.Settings.Apply(id, new PresentationChange(HiddenModes: ["manual"]), stale)));
        Assert.Equal(new[] { "flat" }, _w.Settings.ModesOf(id).Hidden.ToArray());
        _w.Settings.Forget(id);   // deleting a franchise forgets its mode settings with the rest
        Assert.Empty(_w.Settings.ModesOf(id).Hidden);
    }

    [Fact]
    public void AnOlderSettingsFileRoundTripsAndIsNotChangedByReadingModes()
    {
        var id = Guid.NewGuid();
        _w.Settings.SetDescription(id, "hello");
        var file = Path.Combine(_w.Root, "settings.json");
        var before = File.ReadAllText(file);
        Assert.DoesNotContain("modes", before, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(new FranchiseSettings(_w.Root, NullLogger<FranchiseSettings>.Instance).ModesOf(id).Hidden);
        Assert.Equal(before, File.ReadAllText(file));
    }

    // ---- named orders

    [Fact]
    public async Task OrdersAreVisibleByDefaultAndTheDocumentIsUnchangedUntilOneIsHidden()
    {
        var f = await WithThreeOrders();
        Assert.All(f.Document.Views, v => Assert.False(v.Hidden));
        Assert.DoesNotContain("hidden", JsonSerializer.Serialize(f.Document, Json), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(3, (await _w.Browser.ViewsAsync(User, f.Document.Id)).Count);
    }

    [Fact]
    public async Task AHiddenOrderIsLeftOutForUsersButKeepsEverythingAndCanBeRestored()
    {
        var f = await WithThreeOrders();
        var second = f.Document.Views[1];
        f = await Edit(f, d => _w.Views.SetOverride(d, second.Id, new SetOverrideRequest(second.Nodes[0].Id, 1, "Renamed", null, null, null)));
        f = await Edit(f, d => _w.Views.UpdateView(d, second.Id, new UpdateViewRequest(null, null, null, true)));

        var shown = await _w.Browser.ViewsAsync(User, f.Document.Id);
        Assert.Equal(new[] { "Default", "Release" }, shown.Select(v => v.Name).ToArray());
        Assert.True(shown[0].IsDefault);
        Assert.Equal(3, (await _w.Browser.ViewsAsync(User, f.Document.Id, includeHidden: true)).Count);   // administrators still see it
        var kept = f.Document.Views[1];
        Assert.True(kept.Hidden);
        Assert.Equal(second.Nodes.Count, kept.Nodes.Count);   // nothing was deleted
        Assert.Single(kept.SectionOverrides);
        Assert.Contains("\"hidden\": true", JsonSerializer.Serialize(f.Document, Json));
        var reloaded = await _w.NewStore().GetAsync(f.Document.Id);   // persisted, as a restart reads it
        Assert.True(reloaded!.Document.Views[1].Hidden);

        f = await Edit(f, d => _w.Views.UpdateView(d, second.Id, new UpdateViewRequest(null, null, null, false)));   // restored, with its configuration
        Assert.Equal(3, (await _w.Browser.ViewsAsync(User, f.Document.Id)).Count);
        Assert.Single(f.Document.Views[1].SectionOverrides);
        Assert.Null(DocumentValidator.Validate(f.Document, f.Document.Id));
    }

    [Fact]
    public async Task TheDefaultAndTheLastVisibleOrderCannotBeHiddenAndAHiddenOrderCannotBecomeTheDefault()
    {
        var f = await WithThreeOrders();
        var (a, b, c) = (f.Document.Views[0], f.Document.Views[1], f.Document.Views[2]);
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.UpdateView(f.Document, a.Id, new UpdateViewRequest(null, null, null, true))));   // the default

        f = await Edit(f, d => _w.Views.UpdateView(d, b.Id, new UpdateViewRequest(null, null, null, true)));
        // Hiding the default needs another visible default first, within the same draft: make c the default, then hide a.
        f = await Edit(f, d => _w.Views.SetDefaultView(d, c.Id));
        f = await Edit(f, d => _w.Views.UpdateView(d, a.Id, new UpdateViewRequest(null, null, null, true)));
        Assert.Equal(c.Id, f.Document.Views[0].Id);
        Assert.Equal(new[] { c.Id }, (await _w.Browser.ViewsAsync(User, f.Document.Id)).Select(v => v.Id).ToArray());
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.UpdateView(f.Document, c.Id, new UpdateViewRequest(null, null, null, true))));   // the last visible
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.SetDefaultView(f.Document, b.Id)));   // hidden cannot be the default
        Assert.Equal(FranchiseError.Invalid, Refusal(() => _w.Views.DeleteView(f.Document, c.Id)));   // deleting the only visible order would leave none
    }

    [Fact]
    public async Task DeletingTheDefaultPromotesTheFirstVisibleOrder()
    {
        var f = await WithThreeOrders();
        var (a, b, c) = (f.Document.Views[0], f.Document.Views[1], f.Document.Views[2]);
        f = await Edit(f, d => _w.Views.UpdateView(d, b.Id, new UpdateViewRequest(null, null, null, true)));
        f = await Edit(f, d => _w.Views.DeleteView(d, a.Id));
        Assert.Equal(c.Id, f.Document.Views[0].Id);
        Assert.False(f.Document.Views[0].Hidden);
        Assert.Null(DocumentValidator.Validate(f.Document, f.Document.Id));
    }

    [Fact]
    public async Task ACopyOfAHiddenOrderStartsVisibleAndAnInvalidDocumentIsRefused()
    {
        var f = await WithThreeOrders();
        var b = f.Document.Views[1];
        f = await Edit(f, d => _w.Views.UpdateView(d, b.Id, new UpdateViewRequest(null, null, null, true)));
        f = await Edit(f, d => _w.Views.CreateView(d, new CreateViewRequest("Copy", null, b.Id)));
        Assert.False(f.Document.Views[^1].Hidden);
        var bad = f.Document with { Views = f.Document.Views.Select(v => v with { Hidden = true }).ToList() };
        Assert.NotNull(DocumentValidator.Validate(bad, f.Document.Id));   // every order hidden
        var badDefault = f.Document with { Views = [f.Document.Views[0] with { Hidden = true }, .. f.Document.Views.Skip(1)] };
        Assert.NotNull(DocumentValidator.Validate(badDefault, f.Document.Id));   // hidden default
    }

    [Fact]
    public async Task ARememberedHiddenOrderIsNotOfferedNotForgottenAndComesBackWhenShown()
    {
        var f = await WithThreeOrders();
        var b = f.Document.Views[1];
        var prefs = new UserPreferenceStore(_w.Root, NullLogger<UserPreferenceStore>.Instance);
        prefs.Set(User, f.Document.Id, b.Id, "manual", 0, DateTime.UtcNow, null, null);
        f = await Edit(f, d => _w.Views.UpdateView(d, b.Id, new UpdateViewRequest(null, null, null, true)));
        var controller = new PreferencesController(prefs, _w.Browser) { ControllerContext = Context(User) };
        var hidden = (await controller.Get(f.Document.Id)).Value!;
        Assert.Null(hidden.ViewId);       // users fall back to the default order
        Assert.False(hidden.Stale);       // but nothing is forgotten
        Assert.Equal("manual", hidden.Mode);
        f = await Edit(f, d => _w.Views.UpdateView(d, b.Id, new UpdateViewRequest(null, null, null, false)));
        Assert.Equal(b.Id, (await controller.Get(f.Document.Id)).Value!.ViewId);
    }
}
