using System.Reflection;
using Jellyfin.Plugin.FranchiseOrganizer.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>SG-3: no endpoint may be reachable without authentication.</summary>
public class ApiAuthorizationTests
{
    private static readonly Type[] Controllers = typeof(Plugin).Assembly.GetTypes()
        .Where(t => !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t))
        .ToArray();

    [Fact]
    public void ControllersExist() => Assert.NotEmpty(Controllers);

    [Fact]
    public void EveryControllerRequiresAuthorization()
        => Assert.All(Controllers.Where(c => c != typeof(ClientFilesController)), c => Assert.NotNull(c.GetCustomAttribute<AuthorizeAttribute>()));

    [Fact]
    public void NothingAllowsAnonymousAccess()
    {
        // The one exception: the browser's static script and stylesheet (a script tag cannot authenticate).
        var members = Controllers.Where(c => c != typeof(ClientFilesController)).SelectMany(c => c.GetMethods().Cast<MemberInfo>().Append(c));
        Assert.All(members, m => Assert.Empty(m.GetCustomAttributes().OfType<IAllowAnonymous>()));
    }

    [Fact]
    public void OnlyTheClientFilesAreAnonymousAndOnlyByNameFromAnAllowList()
    {
        var anonymous = typeof(ClientFilesController).GetMethods().Where(m => m.GetCustomAttributes().OfType<IAllowAnonymous>().Any()).ToList();
        Assert.Equal(["Client"], anonymous.Select(m => m.Name));
        Assert.Equal(1, Controllers.SelectMany(c => c.GetMethods()).Count(m => m.GetCustomAttributes().OfType<IAllowAnonymous>().Any()));
    }

    [Fact]
    public void HealthReportsOkAndAssemblyVersion()
    {
        var response = new FranchiseOrganizerController().GetHealth().Value;

        Assert.NotNull(response);
        Assert.Equal("ok", response.Status);
        Assert.Equal(typeof(Plugin).Assembly.GetName().Version!.ToString(), response.Version);
    }
}
