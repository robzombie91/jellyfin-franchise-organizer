using System.IO.Compression;
using System.Security.Claims;
using System.Text;
using Jellyfin.Plugin.FranchiseOrganizer.Api;
using Jellyfin.Plugin.FranchiseOrganizer.Hiding;
using Jellyfin.Plugin.FranchiseOrganizer.Services;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using MediaBrowser.Common.Api;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>Phase 9.1.1: uploaded franchise artwork (validation, staging, save/cancel semantics, replacement, removal, fallback, lifecycle, export/import, permissions).</summary>
public sealed class Phase911Tests : IDisposable
{
    private static readonly Guid User = Guid.NewGuid();
    private readonly World _w = new();

    public void Dispose() => _w.Dispose();

    // ---- minimal but structurally valid images, built by hand

    private static byte[] Be32(uint v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];

    private static uint Crc(byte[] bytes)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            c ^= b;
            for (var k = 0; k < 8; k++) { c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1; }
        }

        return c ^ 0xFFFFFFFFu;
    }

    private static byte[] Chunk(string type, byte[] data)
    {
        var typed = Encoding.ASCII.GetBytes(type).Concat(data).ToArray();
        return Be32((uint)data.Length).Concat(typed).Concat(Be32(Crc(typed))).ToArray();
    }

    internal static byte[] Png(int w = 200, int h = 300, byte seed = 0)
    {
        var ihdr = Be32((uint)w).Concat(Be32((uint)h)).Concat(new byte[] { 8, 2, 0, 0, 0 }).ToArray();
        using var z = new MemoryStream();
        using (var zs = new ZLibStream(z, CompressionLevel.Fastest, true)) { zs.Write([seed, 1, 2, 3, 4, 5]); }
        return new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.Concat(Chunk("IHDR", ihdr)).Concat(Chunk("IDAT", z.ToArray())).Concat(Chunk("IEND", [])).ToArray();
    }

    private static byte[] Jpeg(int w = 300, int h = 200, byte seed = 0)
        => new byte[] { 0xFF, 0xD8, 0xFF, 0xC0, 0, 11, 8, (byte)(h >> 8), (byte)h, (byte)(w >> 8), (byte)w, 1, 1, 0x11, 0, 0xFF, 0xDA, 0, 8, 1, 1, 0, 0, 0x3F, 0, seed, 0x01, 0xFF, 0x00, 0x02, 0xFF, 0xD9 };

    private static byte[] WebP(int w = 200, int h = 300, byte seed = 0)
    {
        var bits = (uint)((w - 1) | ((h - 1) << 14));
        byte[] chunk = [0x2F, (byte)bits, (byte)(bits >> 8), (byte)(bits >> 16), (byte)(bits >> 24), seed, 0]; // 7 bytes: even
        var body = Encoding.ASCII.GetBytes("WEBPVP8L").Concat(new byte[] { 7, 0, 0, 0 }).Concat(chunk).Concat(new byte[] { 0 }).ToArray();
        return Encoding.ASCII.GetBytes("RIFF").Concat(BitConverter.GetBytes(body.Length)).Concat(body).ToArray();
    }

    // ---- validation of the real content

    [Fact]
    public void ValidJpegPngAndWebpAreRecognisedByContentWithTheirDimensions()
    {
        Assert.Equal(("image/png", 200, 300), Tuple(ImageInspector.Inspect(Png())));
        Assert.Equal(("image/jpeg", 300, 200), Tuple(ImageInspector.Inspect(Jpeg())));
        Assert.Equal(("image/webp", 200, 300), Tuple(ImageInspector.Inspect(WebP())));
    }

    private static (string, int, int) Tuple(ImageInfo i) => (i.ContentType, i.Width, i.Height);

    public static TheoryData<string, byte[]> Rejected()
    {
        var png = Png();
        var jpeg = Jpeg();
        var webp = WebP();
        var badCrc = (byte[])png.Clone();
        badCrc[30] ^= 0xFF; // inside IHDR data
        var animated = Encoding.ASCII.GetBytes("WEBPVP8X").Concat(new byte[] { 10, 0, 0, 0, 0x02, 0, 0, 0, 199, 0, 0, 43, 1, 0 }).ToArray();
        var animatedFile = Encoding.ASCII.GetBytes("RIFF").Concat(BitConverter.GetBytes(animated.Length)).Concat(animated).ToArray();
        var badSize = (byte[])webp.Clone();
        badSize[4] ^= 0x10;
        return new TheoryData<string, byte[]>
        {
            { "empty", [] },
            { "svg", Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"200\" height=\"300\"><script>alert(1)</script></svg>") },
            { "windows executable", Encoding.ASCII.GetBytes("MZ").Concat(new byte[200]).ToArray() },
            { "html", Encoding.UTF8.GetBytes("<html><script>alert(1)</script></html>") },
            { "png truncated", png[..(png.Length - 8)] },
            { "png bad checksum", badCrc },
            { "png with a script appended", png.Concat(Encoding.ASCII.GetBytes("<script>alert(1)</script>")).ToArray() },
            { "png too small", Png(50, 50) },
            { "png too wide", Png(9000, 300) },
            { "png too many pixels", Png(8000, 8000) },
            { "png over 16 megapixels", Png(5000, 4000) },
            { "jpeg truncated", jpeg[..(jpeg.Length - 2)] },
            { "jpeg with a payload appended", jpeg.Concat(new byte[] { 0x4D, 0x5A, 0x90 }).ToArray() },
            { "jpeg without a frame", new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 } },
            { "jpeg too small", Jpeg(40, 40) },
            { "webp wrong riff size", badSize },
            { "webp with data after the end", webp.Concat(new byte[] { 1, 2, 3 }).ToArray() },
            { "webp animated", animatedFile },
            { "webp too small", WebP(30, 30) },
            { "gif", Encoding.ASCII.GetBytes("GIF89a").Concat(new byte[100]).ToArray() },
        };
    }

    [Theory]
    [MemberData(nameof(Rejected))]
    public void MalformedUnsafeAndOutOfRangeImagesAreRefused(string why, byte[] data)
    {
        var ex = Assert.Throws<FranchiseException>(() => ImageInspector.Inspect(data));
        Assert.Equal(FranchiseError.Invalid, ex.Error);
        Assert.False(string.IsNullOrWhiteSpace(ex.Message), why);
    }

    [Fact]
    public void AFileOverTheSizeLimitIsRefused()
    {
        var big = Png().SkipLast(12).Concat(Chunk("tEXt", new byte[(5 * 1024 * 1024) + 10])).Concat(Chunk("IEND", [])).ToArray();
        Assert.Contains("MB", Assert.Throws<FranchiseException>(() => ImageInspector.Inspect(big)).Message);
    }

    [Theory]
    [InlineData("../../etc/passwd")]
    [InlineData("a/b.png")]
    [InlineData("a\\b.png")]
    [InlineData("..hidden.png")]
    [InlineData(".htaccess")]
    [InlineData("bad\nname.png")]
    [InlineData("na:me.png")]
    public void UnsafeFileNamesAreRefusedAndSafeOnesPass(string name)
    {
        Assert.Throws<FranchiseException>(() => CustomArtworkStore.ValidateFileName(name));
        CustomArtworkStore.ValidateFileName("My poster (final).png");
        CustomArtworkStore.ValidateFileName(null);
    }

    // ---- storage

    [Fact]
    public void AnUploadIsStagedWithoutTouchingAnyFranchiseAndCommittedUnderAGeneratedName()
    {
        var store = _w.Settings.Images;
        var id = Guid.NewGuid();
        var (token, info) = store.Stage(Png());
        Assert.Equal("png", info.Extension);
        Assert.False(Directory.Exists(Path.Combine(_w.Root, "artwork", id.ToString("N")))); // nothing stored for any franchise yet
        var image = store.Commit(id, ArtworkSlot.Poster, token);
        Assert.Matches("^poster-[0-9a-f]{12}\\.png$", image.File);
        Assert.True(store.Exists(id, image));
        var same = store.Commit(id, ArtworkSlot.Poster, token); // identical content reuses the file
        Assert.Equal(image, same);
        Assert.Single(Directory.GetFiles(Path.Combine(_w.Root, "artwork", id.ToString("N"))));
    }

    [Theory]
    [InlineData("../../x")]
    [InlineData("")]
    [InlineData("not a token")]
    public void AStagingTokenCannotBeUsedToReachAnotherFile(string token)
    {
        var ex = Assert.Throws<FranchiseException>(() => _w.Settings.Images.Commit(Guid.NewGuid(), ArtworkSlot.Poster, token));
        Assert.Equal(FranchiseError.Invalid, ex.Error);
    }

    [Fact]
    public void AStoredNameThatIsNotOneThisStoreGeneratesIsNeverFollowed()
    {
        var evil = new CustomImage("../../settings.json", new string('a', 64), 10, 200, 300, "image/png");
        Assert.Throws<FranchiseException>(() => _w.Settings.Images.PathOf(Guid.NewGuid(), evil));
        Assert.False(_w.Settings.Images.Exists(Guid.NewGuid(), evil));
        Assert.Null(_w.Settings.Images.Open(Guid.NewGuid(), evil));
    }

    [Fact]
    public void StagedUploadsExpireAndAreLimited()
    {
        var store = _w.Settings.Images;
        var (token, _) = store.Stage(Png(seed: 1));
        var staged = Directory.GetFiles(Path.Combine(_w.Root, "artwork", "_staging")).Single();
        File.SetLastWriteTimeUtc(staged, DateTime.UtcNow.AddHours(-2));
        store.Stage(Png(seed: 2)); // staging again prunes the expired one
        Assert.Throws<FranchiseException>(() => store.Commit(Guid.NewGuid(), ArtworkSlot.Poster, token));
        for (var i = 0; i < 30; i++)
        {
            try { store.Stage(Png(seed: (byte)(10 + i))); } catch (FranchiseException) { break; }
        }

        Assert.True(Directory.GetFiles(Path.Combine(_w.Root, "artwork", "_staging")).Length <= 24);
    }

    // ---- the save workflow (Save/Cancel, replacement, removal, conflicts)

    private AdminController Admin(Stream? body = null, string? contentType = null) => new(_w.Store, _w.Resolver, _w.Editor, _w.Projector, _w.Users, new AdminDescriber(_w.Resolver), _w.Settings)
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ApiRequest.UserIdClaim, Guid.NewGuid().ToString("N"))], "test")),
                Request = { Body = body ?? Stream.Null, ContentType = contentType },
            },
        },
    };

    private async Task<ArtworkUploadResult> Stage(Guid franchise, byte[] data, string contentType = "image/png")
    {
        var r = await Admin(new MemoryStream(data), contentType).StageArtwork(franchise);
        return r.Value!;
    }

    private async Task<(StoredFranchise F, Library.MediaItem A, Library.MediaItem B, Guid Box)> Franchise()
    {
        var a = _w.Series("Alpha", Guid.NewGuid().ToString("N"));
        var b = _w.Series("Bravo", Guid.NewGuid().ToString("N"));
        var f = await _w.Create("Saga", a, b);
        var box = Guid.NewGuid();
        f = await _w.Store.SetCollectionIdAsync(f.Document.Id, box);
        _w.Users.Visible.UnionWith([a.Id, b.Id, box]);
        return (f, a, b, box);
    }

    private string Folder(Guid id) => Path.Combine(_w.Root, "artwork", id.ToString("N"));

    private static PresentationSetting Save(PresentationSetting read, string? poster = null, string? posterUpload = null, string? backdrop = null, string? backdropUpload = null, Guid? posterItem = null)
        => read with { ArtworkChosen = false, PosterMode = poster, PosterUpload = posterUpload, BackdropMode = backdrop, BackdropUpload = backdropUpload, PosterItemId = posterItem };

    [Fact]
    public async Task AnUnsavedUploadChangesNothingThatIsDisplayed()
    {
        var (f, _, _, _) = await Franchise();
        var before = (await Admin().Presentation(f.Document.Id)).Value!;
        var upload = await Stage(f.Document.Id, Png());
        Assert.Equal(200, upload.Width);
        var after = (await Admin().Presentation(f.Document.Id)).Value!;
        Assert.Equal(before.Version, after.Version);
        Assert.Equal("auto", after.PosterMode);
        Assert.Null(after.PosterCustom);
        Assert.Equal(new FranchiseArtwork(null, null), _w.Settings.ArtworkOf(f.Document.Id));
        Assert.False(Directory.Exists(Folder(f.Document.Id)));
        _w.Users.WithImage.Add(f.Document.Id);
        var entries = new LibraryEntries(_w.Store, _w.Settings, _w.Resolver, _w.Users, NullLogger<LibraryEntries>.Instance);
        Assert.Null((await entries.ForUserAsync(User)).Franchises.Single().CustomPoster);
        Assert.Null((await entries.PageInfoAsync(User, f.Document.Id))!.CustomPoster);
    }

    [Fact]
    public async Task SavingAnUploadStoresItAppearsOnCardsAndPagesAndConsumesTheToken()
    {
        var (f, _, _, _) = await Franchise();
        var id = f.Document.Id;
        var read = (await Admin().Presentation(id)).Value!;
        var up = await Stage(id, Png());
        var saved = (await Admin().SetPresentation(id, Save(read, "custom", up.Token), read.Version)).Value!;
        Assert.Equal("custom", saved.PosterMode);
        Assert.True(saved.PosterCustom!.Available);
        Assert.Equal((200, 300), (saved.PosterCustom.Width, saved.PosterCustom.Height));
        Assert.NotEqual(read.Version, saved.Version);
        Assert.Single(Directory.GetFiles(Folder(id)));
        Assert.Empty(Directory.GetFiles(Path.Combine(_w.Root, "artwork", "_staging"))); // the token is spent
        Assert.IsType<BadRequestObjectResult>((await Admin().SetPresentation(id, Save(saved, "custom", up.Token), saved.Version)).Result); // a spent token is refused

        var entries = new LibraryEntries(_w.Store, _w.Settings, _w.Resolver, _w.Users, NullLogger<LibraryEntries>.Instance);
        Assert.Equal(saved.PosterCustom.Version, (await entries.ForUserAsync(User)).Franchises.Single().CustomPoster);
        var page = (await entries.PageInfoAsync(User, id))!;
        Assert.Equal(saved.PosterCustom.Version, page.CustomPoster);
        Assert.Null(page.CustomBackdrop); // the other slot is untouched
        Assert.Equal(saved.PosterCustom.Version, (await Admin().Summaries()).Value!.Single().CustomPoster);
    }

    [Fact]
    public async Task ReplacingRemovesTheOldFileAndRemovingReturnsToAutomatic()
    {
        var (f, _, b, _) = await Franchise();
        var id = f.Document.Id;
        var read = (await Admin().Presentation(id)).Value!;
        var first = (await Admin().SetPresentation(id, Save(read, "custom", (await Stage(id, Png(seed: 1))).Token), read.Version)).Value!;
        var oldName = Directory.GetFiles(Folder(id)).Single();
        var second = (await Admin().SetPresentation(id, Save(first, "custom", (await Stage(id, Jpeg(200, 300, 7), "image/jpeg")).Token), first.Version)).Value!;
        Assert.NotEqual(first.PosterCustom!.Version, second.PosterCustom!.Version);
        Assert.False(File.Exists(oldName));
        Assert.Single(Directory.GetFiles(Folder(id)));
        Assert.Equal("image/jpeg", second.PosterCustom.ContentType);

        // Keeping the stored image needs no upload.
        var kept = (await Admin().SetPresentation(id, Save(second, "custom"), second.Version)).Value!;
        Assert.Equal(second.PosterCustom.Version, kept.PosterCustom!.Version);

        // Another source replaces it (a slot is never two things at once) and the file goes.
        var member = (await Admin().SetPresentation(id, Save(kept, "member", posterItem: b.Id), kept.Version)).Value!;
        Assert.Equal("member", member.PosterMode);
        Assert.Null(member.PosterCustom);
        Assert.False(Directory.Exists(Folder(id)));

        // And back: custom, then automatic.
        var again = (await Admin().SetPresentation(id, Save(member, "custom", (await Stage(id, WebP())).Token), member.Version)).Value!;
        var cleared = (await Admin().SetPresentation(id, Save(again, "auto"), again.Version)).Value!;
        Assert.Equal("auto", cleared.PosterMode);
        Assert.Equal(new FranchiseArtwork(null, null), _w.Settings.ArtworkOf(id));
        Assert.False(Directory.Exists(Folder(id)));
    }

    [Fact]
    public async Task ThePosterAndBackdropAreIndependent()
    {
        var (f, _, b, _) = await Franchise();
        var id = f.Document.Id;
        var read = (await Admin().Presentation(id)).Value!;
        var both = (await Admin().SetPresentation(id, Save(read, "member", backdrop: "custom", backdropUpload: (await Stage(id, Jpeg())).Token, posterItem: b.Id), read.Version)).Value!;
        Assert.Equal(("member", "custom"), (both.PosterMode, both.BackdropMode));
        var changed = (await Admin().SetPresentation(id, Save(both, "custom", (await Stage(id, Png())).Token, "custom"), both.Version)).Value!;
        Assert.Equal(("custom", "custom"), (changed.PosterMode, changed.BackdropMode));
        Assert.Equal(both.BackdropCustom!.Version, changed.BackdropCustom!.Version); // the backdrop was kept as is
        Assert.Equal(2, Directory.GetFiles(Folder(id)).Length);
    }

    [Fact]
    public async Task AStaleVersionRefusesTheSaveAndLeavesNoFileBehind()
    {
        var (f, _, _, _) = await Franchise();
        var id = f.Document.Id;
        var read = (await Admin().Presentation(id)).Value!;
        await Admin().SetPresentation(id, read with { Description = "someone else" }, read.Version); // another session moved the version
        var staged = (await Stage(id, Png())).Token;
        var ex = await Assert.ThrowsAsync<FranchiseException>(() => Admin().SetPresentation(id, Save(read, "custom", staged), read.Version));
        Assert.Equal(FranchiseError.PreconditionFailed, ex.Error);
        Assert.False(Directory.Exists(Folder(id)));
        Assert.Equal(new FranchiseArtwork(null, null), _w.Settings.ArtworkOf(id));
    }

    [Fact]
    public async Task InvalidArtworkRequestsAreRefusedBeforeAnythingIsWritten()
    {
        var (f, _, _, _) = await Franchise();
        var id = f.Document.Id;
        var read = (await Admin().Presentation(id)).Value!;
        Assert.IsType<BadRequestObjectResult>((await Admin().SetPresentation(id, Save(read, "custom"), read.Version)).Result); // nothing to keep
        Assert.IsType<BadRequestObjectResult>((await Admin().SetPresentation(id, Save(read, "sparkles"), read.Version)).Result);
        Assert.IsType<BadRequestObjectResult>((await Admin().SetPresentation(id, Save(read, "member", posterItem: Guid.NewGuid()), read.Version)).Result);
        var token = (await Stage(id, Png())).Token;
        var bad = await Admin().SetPresentation(id, Save(read, "custom", token, "member") with { Description = "must not be saved" }, read.Version);
        Assert.IsType<BadRequestObjectResult>(bad.Result); // backdrop member without an item
        Assert.Null(_w.Settings.DescriptionOf(id));
        Assert.False(Directory.Exists(Folder(id)));
        Assert.IsType<BadRequestObjectResult>((await Admin().SetPresentation(id, Save(read, "custom", "../../etc/passwd"), read.Version)).Result);
    }

    [Fact]
    public async Task UploadsAreRefusedForBadContentTypesNamesAndSizesAndForUnknownFranchises()
    {
        var (f, _, _, _) = await Franchise();
        var id = f.Document.Id;
        await Assert.ThrowsAsync<FranchiseException>(() => Admin(new MemoryStream(Png()), "image/svg+xml").StageArtwork(id));
        await Assert.ThrowsAsync<FranchiseException>(() => Admin(new MemoryStream(Png()), "application/x-msdownload").StageArtwork(id));
        await Assert.ThrowsAsync<FranchiseException>(() => Admin(new MemoryStream(Encoding.UTF8.GetBytes("<svg/>")), "image/png").StageArtwork(id)); // the content decides, not the declared type
        await Assert.ThrowsAsync<FranchiseException>(() => Admin(new MemoryStream(Png()), "image/png").StageArtwork(id, "../../x.png"));
        await Assert.ThrowsAsync<FranchiseException>(() => Admin(new MemoryStream(new byte[(5 * 1024 * 1024) + 1]), "image/png").StageArtwork(id));
        Assert.IsType<NotFoundResult>((await Admin(new MemoryStream(Png()), "image/png").StageArtwork(Guid.NewGuid())).Result);
        Assert.Equal(("image/png", 200, 300), (await Admin(new MemoryStream(Png()), "image/png; charset=binary").StageArtwork(id, "My poster.png")).Value! is { } ok ? (ok.ContentType, ok.Width, ok.Height) : default);
    }

    [Fact]
    public async Task UnreadableSettingsRefuseTheSaveAndStoreNoArtwork()
    {
        var (f, _, _, _) = await Franchise();
        var id = f.Document.Id;
        var read = (await Admin().Presentation(id)).Value!;
        var token = (await Stage(id, Png())).Token;
        File.WriteAllText(Path.Combine(_w.Root, "settings.json"), "{ broken");
        _w.Settings.Recheck();
        var ex = await Assert.ThrowsAsync<FranchiseException>(() => Admin().SetPresentation(id, Save(read, "custom", token), read.Version));
        Assert.Equal(FranchiseError.Conflict, ex.Error);
        Assert.False(Directory.Exists(Folder(id)));
        Assert.Equal("{ broken", File.ReadAllText(Path.Combine(_w.Root, "settings.json")));
    }

    // ---- fallback and permissions

    [Fact]
    public async Task AMissingOrAlteredFileFallsBackToAutomaticArtworkEverywhere()
    {
        var (f, _, _, box) = await Franchise();
        var id = f.Document.Id;
        _w.Users.WithImage.Add(box);
        var read = (await Admin().Presentation(id)).Value!;
        var saved = (await Admin().SetPresentation(id, Save(read, "custom", (await Stage(id, Png())).Token), read.Version)).Value!;
        var entries = new LibraryEntries(_w.Store, _w.Settings, _w.Resolver, _w.Users, NullLogger<LibraryEntries>.Instance);
        Assert.NotNull((await entries.ForUserAsync(User)).Franchises.Single().CustomPoster);

        File.Delete(Directory.GetFiles(Folder(id)).Single());
        _w.Users.LibraryChanges++;
        var card = (await entries.ForUserAsync(User)).Franchises.Single();
        Assert.Null(card.CustomPoster);
        Assert.Equal(box, card.ImageItemId); // the automatic image is still there to show
        Assert.Null((await entries.PageInfoAsync(User, id))!.CustomPoster);
        var presentation = (await Admin().Presentation(id)).Value!;
        Assert.False(presentation.PosterCustom!.Available);
        Assert.Contains("poster", presentation.Warning);
        Assert.Equal("custom", presentation.PosterMode); // the administrator can still replace or remove it
        Assert.NotNull(saved.Version);
    }

    private WebController Web() => new(null!, new LibraryEntries(_w.Store, _w.Settings, _w.Resolver, _w.Users, NullLogger<LibraryEntries>.Instance), _w.Settings)
    {
        ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ApiRequest.UserIdClaim, User.ToString("N"))], "test")) } },
    };

    [Fact]
    public async Task TheImageRouteServesOnlyTheCustomImageOfAFranchiseTheUserCanSeeWithAFixedTypeAndNosniff()
    {
        var (f, _, _, _) = await Franchise();
        var id = f.Document.Id;
        var read = (await Admin().Presentation(id)).Value!;
        await Admin().SetPresentation(id, Save(read, "custom", (await Stage(id, Png())).Token), read.Version);

        var web = Web();
        var served = Assert.IsType<FileStreamResult>(await web.Artwork(id, "poster"));
        Assert.Equal("image/png", served.ContentType);
        Assert.Equal("nosniff", web.Response.Headers["X-Content-Type-Options"]);
        Assert.Equal("no-referrer", web.Response.Headers["Referrer-Policy"]);
        Assert.Contains("sandbox", web.Response.Headers["Content-Security-Policy"].ToString());
        Assert.Contains("private", web.Response.Headers.CacheControl.ToString());
        served.FileStream.Dispose();

        Assert.IsType<NotFoundResult>(await Web().Artwork(id, "backdrop")); // no custom backdrop
        Assert.IsType<NotFoundResult>(await Web().Artwork(id, "../../settings"));
        Assert.IsType<NotFoundResult>(await Web().Artwork(Guid.NewGuid(), "poster"));
        _w.Users.Visible.Clear(); // a user who can see none of the members gets nothing: no leak of a franchise they cannot see
        Assert.IsType<NotFoundResult>(await Web().Artwork(id, "poster"));
    }

    [Fact]
    public void OnlyAdministratorsCanUploadOrChangeAndNothingIsAnonymousExceptTheClientFiles()
    {
        var policy = typeof(AdminController).GetCustomAttributes(typeof(AuthorizeAttribute), true).Cast<AuthorizeAttribute>().Single().Policy;
        Assert.Equal(Policies.RequiresElevation, policy);
        foreach (var name in new[] { nameof(AdminController.StageArtwork), nameof(AdminController.SetPresentation) })
        {
            Assert.Empty(typeof(AdminController).GetMethod(name)!.GetCustomAttributes(typeof(AllowAnonymousAttribute), true));
        }

        Assert.NotEmpty(typeof(WebController).GetCustomAttributes(typeof(AuthorizeAttribute), true)); // the image route needs a signed-in user
        Assert.Empty(typeof(WebController).GetMethod(nameof(WebController.Artwork))!.GetCustomAttributes(typeof(AllowAnonymousAttribute), true));
    }

    // ---- lifecycle: delete, backup, export/import

    [Fact]
    public async Task DeletingAFranchiseMovesItsArtworkAsideLikeItsDocument()
    {
        var (f, _, _, _) = await Franchise();
        var id = f.Document.Id;
        var read = (await Admin().Presentation(id)).Value!;
        await Admin().SetPresentation(id, Save(read, "custom", (await Stage(id, Png())).Token), read.Version);
        var detail = await _w.Store.GetAsync(id);
        await Admin().Delete(id, false, detail!.ETag);
        Assert.False(Directory.Exists(Folder(id)));
        Assert.Single(Directory.GetFiles(Path.Combine(_w.Root, "deleted", $"artwork-{id:N}")));
        Assert.Equal(new FranchiseArtwork(null, null), _w.Settings.ArtworkOf(id));
    }

    [Fact]
    public async Task ExportCarriesTheImagesAndImportRestoresThemForRestoredFranchisesOnly()
    {
        var (f, _, _, _) = await Franchise();
        var id = f.Document.Id;
        var read = (await Admin().Presentation(id)).Value!;
        var saved = (await Admin().SetPresentation(id, Save(read, "custom", (await Stage(id, Png())).Token, "custom", (await Stage(id, Jpeg())).Token), read.Version)).Value!;
        var export = await new BackupService(_w.Store, _w.Settings).ExportAsync();
        Assert.Contains("\"CustomArtwork\"", export, StringComparison.OrdinalIgnoreCase);

        // An export without the settings service (older behaviour) still works and carries no images.
        Assert.DoesNotContain("customartwork", await new BackupService(_w.Store).ExportAsync(), StringComparison.OrdinalIgnoreCase);

        using var other = new World();
        var result = await new BackupService(other.Store, other.Settings).ImportAsync(export);
        Assert.Equal((2, 0), (result.ArtworkRestored, result.ArtworkSkipped));
        var art = other.Settings.ArtworkOf(id);
        Assert.Equal(saved.PosterCustom!.Version, art.PosterCustom!.Version);
        Assert.Equal(saved.BackdropCustom!.Version, art.BackdropCustom!.Version);
        Assert.Equal(2, Directory.GetFiles(Path.Combine(other.Root, "artwork", id.ToString("N"))).Length);

        // Importing again: the franchise exists, nothing is overwritten and the images are reported as skipped.
        var again = await new BackupService(other.Store, other.Settings).ImportAsync(export);
        Assert.Equal((0, 2), (again.ArtworkRestored, again.ArtworkSkipped));
    }

    [Fact]
    public async Task AnImportWithAnUnacceptableImageIsRefusedWholeAndWritesNothing()
    {
        var (f, _, _, _) = await Franchise();
        var id = f.Document.Id;
        var read = (await Admin().Presentation(id)).Value!;
        await Admin().SetPresentation(id, Save(read, "custom", (await Stage(id, Png())).Token), read.Version);
        var export = await new BackupService(_w.Store, _w.Settings).ExportAsync();
        var node = System.Text.Json.Nodes.JsonNode.Parse(export)!;
        node["customArtwork"]![0]!["data"] = Convert.ToBase64String(Encoding.UTF8.GetBytes("<svg><script>alert(1)</script></svg>"));
        var poisoned = node.ToJsonString();
        Assert.NotEqual(export, poisoned);
        using var other = new World();
        var ex = await Assert.ThrowsAsync<FranchiseException>(() => new BackupService(other.Store, other.Settings).ImportAsync(poisoned));
        Assert.Contains("Nothing was imported", ex.Message);
        Assert.Empty((await other.Store.ListAsync()));
        Assert.False(Directory.Exists(Path.Combine(other.Root, "artwork", id.ToString("N"))));
    }

    [Fact]
    public async Task SettingsWrittenBy040WithoutCustomArtworkReadAndRoundTripUnchanged()
    {
        var id = Guid.NewGuid();
        var source = Guid.NewGuid();
        File.WriteAllText(Path.Combine(_w.Root, "settings.json"), $"{{\"artwork\":{{\"{id}\":{{\"posterSourceId\":\"{source}\",\"backdropSourceId\":null}}}}}}");
        var s = new FranchiseSettings(_w.Root, NullLogger<FranchiseSettings>.Instance);
        Assert.Null(s.Problem);
        Assert.Equal(new FranchiseArtwork(source, null), s.ArtworkOf(id));
        s.SetDescription(id, "x");
        Assert.Equal(source, new FranchiseSettings(_w.Root, NullLogger<FranchiseSettings>.Instance).ArtworkOf(id).PosterSourceId);
        await Task.CompletedTask;
    }
    [Fact]
    public void ImagesUpToSixteenMegapixelsAreAccepted()
        => Assert.Equal(4000, ImageInspector.Inspect(Png(4000, 4000)).Width);

    [Fact]
    public async Task AFileThatAlreadyHasTheGeneratedNameButOtherBytesIsReplacedNotReused()
    {
        var (f, _, _, _) = await Franchise();
        var id = f.Document.Id;
        var read = (await Admin().Presentation(id)).Value!;
        var image = Png(220, 330, 7);
        var name = $"poster-{Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(image))[..12]}.png";
        Directory.CreateDirectory(Folder(id));
        var planted = Enumerable.Repeat((byte)1, image.Length).ToArray(); // same length, different content
        File.WriteAllBytes(Path.Combine(Folder(id), name), planted);
        await Admin().SetPresentation(id, Save(read, "custom", (await Stage(id, image)).Token), read.Version);
        Assert.Equal(image, File.ReadAllBytes(Path.Combine(Folder(id), name)));
    }

    [Fact]
    public async Task ASymbolicLinkInPlaceOfAStoredImageIsNeverServed()
    {
        var (f, _, _, _) = await Franchise();
        var id = f.Document.Id;
        var read = (await Admin().Presentation(id)).Value!;
        await Admin().SetPresentation(id, Save(read, "custom", (await Stage(id, Png())).Token), read.Version);
        var file = Directory.GetFiles(Folder(id)).Single();
        var outside = Path.Combine(_w.Root, "outside.png");
        File.Move(file, outside);
        File.CreateSymbolicLink(file, outside);
        Assert.IsType<NotFoundResult>(await Web().Artwork(id, "poster"));
        Assert.False((await Admin().Presentation(id)).Value!.PosterCustom!.Available);
    }
}
