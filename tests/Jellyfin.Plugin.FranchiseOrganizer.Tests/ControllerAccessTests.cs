using System.Security.Claims;
using Jellyfin.Plugin.FranchiseOrganizer.Api;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>SG-3.</summary>
public sealed class ControllerAccessTests : IDisposable
{
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

    private static ControllerContext Context(Guid? user) => new()
    {
        HttpContext = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity(
                user is { } id ? [new Claim(ApiRequest.UserIdClaim, id.ToString("N"))] : Array.Empty<Claim>(), "test"))
        }
    };

    private FranchisesController Browse(Guid? user) => new(_w.Store, _w.Resolver, _w.Users, _w.Settings) { ControllerContext = Context(user) };

    [Fact]
    public void EveryModifyingActionRequiresElevation()
    {
        var actions = typeof(Plugin).Assembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t))
            .SelectMany(t => t.GetMethods().Select(m => (Type: t, Verbs: m.GetCustomAttributes(true).OfType<HttpMethodAttribute>().SelectMany(a => a.HttpMethods).ToList())))
            .Where(a => a.Verbs.Any(v => v != "GET"))
            .Where(a => a.Type != typeof(PreferencesController)) // the one deliberate exception: a user's writes to their own saved view only (tested in Phase92Tests)
            .ToList();

        Assert.NotEmpty(actions);
        Assert.All(actions, a => Assert.Contains(
            a.Type.GetCustomAttributes(true).OfType<AuthorizeAttribute>(), x => x.Policy == Policies.RequiresElevation));
        Assert.Contains(
            typeof(AdminController).GetCustomAttributes(true).OfType<AuthorizeAttribute>(), x => x.Policy == Policies.RequiresElevation);
    }

    [Fact]
    public async Task OnlyVisibleSourcesAreExposed()
    {
        var kai = _w.Series("Kai", "1");
        var hidden = _w.Series("Hidden", "2");
        var franchise = await _w.Create("Dragon Ball", kai, hidden);
        var id = franchise.Document.Id;
        await _w.Projector.SyncAsync(id);
        _w.Users.Visible.Add(kai.Id);
        var controller = Browse(Guid.NewGuid());

        var sources = (await controller.Sources(id)).Value!;
        var summary = (await controller.Get(id)).Value!;

        Assert.Equal(1, sources.TotalRecordCount);
        Assert.Equal(kai.Id, Assert.Single(sources.Items).Item.Id);
        Assert.Null(summary.CollectionId);
        var hiddenSource = franchise.Document.Sources[1].Id;
        var refusal = await Assert.ThrowsAsync<FranchiseException>(() => controller.Seasons(id, hiddenSource));
        Assert.Equal(FranchiseError.NotFound, refusal.Error);
        await Assert.ThrowsAsync<FranchiseException>(() => controller.Episodes(id, hiddenSource, Guid.NewGuid()));
        Assert.Empty(_w.Users.Queried);
    }

    [Fact]
    public async Task FranchiseWithNothingVisibleLooksAbsent()
    {
        var franchise = await _w.Create("Secret", _w.Series("Hidden", "1"));
        var controller = Browse(Guid.NewGuid());

        var list = (await controller.List()).Value!;
        var hidden = await Assert.ThrowsAsync<FranchiseException>(() => controller.Get(franchise.Document.Id));
        var absent = await Assert.ThrowsAsync<FranchiseException>(() => controller.Get(Guid.NewGuid()));

        Assert.Equal(0, list.TotalRecordCount);
        Assert.Empty(list.Items);
        Assert.Equal((absent.Error, absent.Message), (hidden.Error, hidden.Message));
    }

    [Fact]
    public async Task BrowsingWithoutAUserIsForbidden()
    {
        var controller = Browse(null);
        Assert.IsType<ForbidResult>((await controller.List()).Result);
        Assert.IsType<ForbidResult>((await controller.Get(Guid.NewGuid())).Result);
        Assert.IsType<ForbidResult>((await controller.Sources(Guid.NewGuid())).Result);
    }

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(0, 0)]
    [InlineData(0, 201)]
    public async Task UnboundedPagingIsRejected(int startIndex, int limit)
    {
        var refusal = await Assert.ThrowsAsync<FranchiseException>(() => Browse(Guid.NewGuid()).List(startIndex, limit));
        Assert.Equal(FranchiseError.Invalid, refusal.Error);
    }

    [Fact]
    public async Task AdminViewRedactsWhatTheAdministratorCannotSee()
    {
        var franchise = await _w.Create("Secret", _w.Series("Hidden", "1"));
        var controller = new AdminController(_w.Store, _w.Resolver, _w.Editor, _w.Projector, _w.Users, new AdminDescriber(_w.Resolver), _w.Settings) { ControllerContext = Context(Guid.NewGuid()) };

        var view = (await controller.Get(franchise.Document.Id)).Value!;

        var source = Assert.Single(view.Sources);
        Assert.Null(source.ItemId);
        Assert.Null(source.Reference);
        Assert.Equal(franchise.ETag, controller.Response.Headers.ETag.ToString());
    }

    [Theory]
    [InlineData(FranchiseError.PreconditionRequired, 428)]
    [InlineData(FranchiseError.PreconditionFailed, 412)]
    [InlineData(FranchiseError.NotFound, 404)]
    [InlineData(FranchiseError.Invalid, 400)]
    [InlineData(FranchiseError.Conflict, 409)]
    public void RefusalsMapToStatuses(FranchiseError error, int status)
        => Assert.Equal(status, FranchiseExceptionFilterAttribute.StatusFor(error));
}
