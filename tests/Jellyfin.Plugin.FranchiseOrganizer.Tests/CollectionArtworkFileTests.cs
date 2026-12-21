using System.Reflection;
using Jellyfin.Plugin.FranchiseOrganizer.Jellyfin;
using Jellyfin.Plugin.FranchiseOrganizer.Projection;
using Jellyfin.Plugin.FranchiseOrganizer.Storage;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.Providers;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.IO;
using Xunit;

namespace Jellyfin.Plugin.FranchiseOrganizer.Tests;

/// <summary>The plugin's copies of a franchise's artwork on a real collection item, in a real folder (Jellyfin's managers stubbed).</summary>
public sealed class CollectionArtworkFileTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("fo-art-").FullName;
    private readonly BoxSet _box;
    private readonly Movie _movie;
    private readonly JellyfinCollectionMetadata _sut;
    private readonly List<string> _calls = [];

    public CollectionArtworkFileTests()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "collections", "Saga [boxset]")).FullName;
        _box = new BoxSet { Id = Guid.NewGuid(), Name = "Saga", Path = folder };
        _movie = new Movie { Id = Guid.NewGuid(), Name = "Saga 1", Path = Path.Combine(_root, "movies", "saga1.mkv") };
        var library = Stub<ILibraryManager>.Create((name, args) =>
        {
            _calls.Add(name);
            return name switch
            {
                "GetItemById" when args[0] is Guid id => id == _box.Id ? _box : id == _movie.Id ? _movie : null,
                _ => null,
            };
        });
        BaseItem.LibraryManager = library;
        var files = Stub<IFileSystem>.Create((name, args) => name switch
        {
            "ContainsSubPath" => Path.GetFullPath((string)args[1]!).StartsWith(Path.GetFullPath((string)args[0]!) + Path.DirectorySeparatorChar, StringComparison.Ordinal),
            "DeleteFile" => Delete((string)args[0]!),
            _ => null,
        });
        _sut = new JellyfinCollectionMetadata(library, Stub<IProviderManager>.Create((_, _) => null), files);
    }

    public void Dispose()
    {
        _sut.Dispose();
        Directory.Delete(_root, true);
    }

    [Fact]
    public async Task AMembersPosterIsCopiedIntoTheCollectionsFolderAndReplacedWhenItChanges()
    {
        var poster = Image("movies/saga1-poster.jpg", "one");
        Set(_movie, ImageType.Primary, poster);
        var file = _sut.ItemImage(_movie.Id, ArtworkSlot.Poster)!;
        Assert.Equal(poster, file.Path);
        Assert.Null(_sut.ItemImage(_movie.Id, ArtworkSlot.Backdrop));

        Assert.True(await _sut.SetArtworkAsync(_box.Id, ArtworkSlot.Poster, file, CancellationToken.None));
        var first = _box.GetImageInfo(ImageType.Primary, 0)!.Path;
        Assert.Equal(_box.Path, Path.GetDirectoryName(first));
        Assert.True(JellyfinCollectionMetadata.IsCopyName(Path.GetFileName(first), ArtworkSlot.Poster));
        Assert.Equal("one", File.ReadAllText(first));
        Assert.Contains("UpdateImagesAsync", _calls);
        Assert.False(_sut.State(_box.Id)!.HasPoster); // the copy is not the collection's own artwork (a match's)

        Assert.False(await _sut.SetArtworkAsync(_box.Id, ArtworkSlot.Poster, file, CancellationToken.None)); // unchanged

        File.WriteAllText(poster, "two, a new poster");
        File.SetLastWriteTimeUtc(poster, DateTime.UtcNow.AddMinutes(1));
        Assert.True(await _sut.SetArtworkAsync(_box.Id, ArtworkSlot.Poster, _sut.ItemImage(_movie.Id, ArtworkSlot.Poster), CancellationToken.None));
        var second = _box.GetImageInfo(ImageType.Primary, 0)!.Path;
        Assert.NotEqual(first, second);
        Assert.False(File.Exists(first)); // the old copy is deleted
        Assert.Equal("two, a new poster", File.ReadAllText(second));

        Assert.True(await _sut.SetArtworkAsync(_box.Id, ArtworkSlot.Poster, null, CancellationToken.None));
        Assert.Null(_box.GetImageInfo(ImageType.Primary, 0));
        Assert.False(File.Exists(second));
        Assert.Empty(Directory.GetFiles(_box.Path));
    }

    [Fact]
    public async Task TheCollectionsOwnImageIsNeverReplaced()
    {
        var own = Image("collections/Saga [boxset]/poster.jpg", "from TMDB");
        Set(_box, ImageType.Primary, own);
        var file = new ArtworkFile(Image("movies/p.jpg", "member"), "k");
        Assert.False(await _sut.SetArtworkAsync(_box.Id, ArtworkSlot.Poster, file, CancellationToken.None));
        Assert.False(await _sut.SetArtworkAsync(_box.Id, ArtworkSlot.Poster, null, CancellationToken.None));
        Assert.Equal(own, _box.GetImageInfo(ImageType.Primary, 0)!.Path);
        Assert.Equal("from TMDB", File.ReadAllText(own));
        Assert.True(_sut.State(_box.Id)!.HasPoster);
    }

    [Fact]
    public async Task MatchingRemovesThePluginsCopiesSoTheProvidersImagesComeIn()
    {
        Assert.True(await _sut.SetArtworkAsync(_box.Id, ArtworkSlot.Backdrop, new ArtworkFile(Image("movies/b.jpg", "b"), "k"), CancellationToken.None));
        var own = Image("collections/Saga [boxset]/poster.jpg", "the administrator's own");
        Set(_box, ImageType.Primary, own);
        var copy = _box.GetImageInfo(ImageType.Backdrop, 0)!.Path;

        await _sut.ApplyAsync(_box.Id, new CollectionMatch("Saga", null, null, null, new Dictionary<string, string> { ["Tmdb"] = "1" }, "TheMovieDb"), false, CancellationToken.None);
        Assert.Null(_box.GetImageInfo(ImageType.Backdrop, 0));
        Assert.False(File.Exists(copy));
        Assert.Equal(own, _box.GetImageInfo(ImageType.Primary, 0)!.Path); // only the copies go
    }

    [Fact]
    public async Task OnlyRealImageFilesAreCopied()
    {
        Assert.False(await _sut.SetArtworkAsync(_box.Id, ArtworkSlot.Backdrop, new ArtworkFile(Image("movies/notes.txt", "x"), "k"), CancellationToken.None));
        Assert.False(await _sut.SetArtworkAsync(_box.Id, ArtworkSlot.Backdrop, new ArtworkFile(Path.Combine(_root, "missing.jpg"), "k"), CancellationToken.None));
        Assert.False(await _sut.SetArtworkAsync(_box.Id, ArtworkSlot.Backdrop, new ArtworkFile(Image("movies/empty.jpg", string.Empty), "k"), CancellationToken.None));
        Assert.False(await _sut.SetArtworkAsync(Guid.NewGuid(), ArtworkSlot.Backdrop, new ArtworkFile(Image("movies/b.jpg", "b"), "k"), CancellationToken.None));
        Assert.Empty(Directory.GetFiles(_box.Path));

        Set(_movie, ImageType.Backdrop, "https://image.example/backdrop.jpg"); // not on this server
        Assert.Null(_sut.ItemImage(_movie.Id, ArtworkSlot.Backdrop));
    }

    private string Image(string relative, string content)
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private static void Set(BaseItem item, ImageType type, string path)
        => item.SetImage(new ItemImageInfo { Path = path, Type = type, DateModified = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.UtcNow }, 0);

    private static object? Delete(string path)
    {
        File.Delete(path);
        return null;
    }

    /// <summary>An interface whose calls go to one function (name, arguments); unhandled calls return the type's default.</summary>
    public class Stub<T> : DispatchProxy
        where T : class
    {
        private Func<string, object?[], object?> _handler = (_, _) => null;

        public static T Create(Func<string, object?[], object?> handler)
        {
            var proxy = DispatchProxy.Create<T, Stub<T>>();
            ((Stub<T>)(object)proxy)._handler = handler;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var result = _handler(targetMethod!.Name, args ?? []);
            var type = targetMethod.ReturnType;
            if (result is not null || type == typeof(void)) { return result; }
            if (type == typeof(Task)) { return Task.CompletedTask; }
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(Task<>))
            {
                var inner = type.GetGenericArguments()[0];
                return typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(inner).Invoke(null, [inner.IsValueType ? Activator.CreateInstance(inner) : null]);
            }

            return type.IsValueType ? Activator.CreateInstance(type) : null;
        }
    }
}
