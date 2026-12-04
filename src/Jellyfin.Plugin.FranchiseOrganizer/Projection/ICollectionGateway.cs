namespace Jellyfin.Plugin.FranchiseOrganizer.Projection;

/// <summary>State of a BoxSet.</summary>
/// <param name="Id">Item ID.</param>
/// <param name="Name">Name.</param>
/// <param name="Marker">Plugin ownership marker, if any.</param>
/// <param name="IsManaged">Whether it lives in the server's own collections folder, not in a media library.</param>
/// <param name="MemberIds">Linked item IDs.</param>
/// <param name="IsInLibrary">Whether a registered library contains it, so that users can find it.</param>
public sealed record CollectionState(Guid Id, string Name, string? Marker, bool IsManaged, IReadOnlyList<Guid> MemberIds, bool IsInLibrary);

/// <summary>BoxSet operations. Callers must establish ownership before any modifying call (D-013).</summary>
public interface ICollectionGateway
{
    /// <summary>Gets a BoxSet.</summary>
    /// <param name="id">Item ID.</param>
    /// <returns>The state, or null if there is no BoxSet with this ID.</returns>
    CollectionState? Get(Guid id);

    /// <summary>Gets every BoxSet carrying a marker.</summary>
    /// <param name="marker">Marker.</param>
    /// <returns>Matches.</returns>
    IReadOnlyList<CollectionState> FindByMarker(string marker);

    /// <summary>The ID a BoxSet will have if created now, so ownership can be recorded before creation.</summary>
    /// <param name="name">Display name.</param>
    /// <param name="marker">Marker.</param>
    /// <returns>ID.</returns>
    Guid PlannedId(string name, string marker);

    /// <summary>Creates an empty, marked BoxSet in a folder no other collection can share.</summary>
    /// <param name="name">Display name.</param>
    /// <param name="marker">Marker.</param>
    /// <returns>The new ID.</returns>
    Task<Guid> CreateAsync(string name, string marker);

    /// <summary>Adds members.</summary>
    /// <param name="id">BoxSet.</param>
    /// <param name="itemIds">Items.</param>
    /// <returns>A task.</returns>
    Task AddAsync(Guid id, IReadOnlyList<Guid> itemIds);

    /// <summary>Removes members. The items themselves are not touched.</summary>
    /// <param name="id">BoxSet.</param>
    /// <param name="itemIds">Items.</param>
    /// <returns>A task.</returns>
    Task RemoveAsync(Guid id, IReadOnlyList<Guid> itemIds);

    /// <summary>Renames.</summary>
    /// <param name="id">BoxSet.</param>
    /// <param name="name">Name.</param>
    /// <returns>A task.</returns>
    Task RenameAsync(Guid id, string name);

    /// <summary>Deletes the BoxSet. Linked items are not touched.</summary>
    /// <param name="id">BoxSet.</param>
    /// <returns>A task.</returns>
    Task DeleteAsync(Guid id);
}
