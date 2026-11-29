namespace Arch.Extended.Inspector.Entities;

/// <summary>
///     The <see cref="IEntitySource"/> interface
///     is implemented by whatever can list and inspect entities for a viewer that runs on another thread, such as a web dashboard.
/// </summary>
public interface IEntitySource
{
    /// <summary>
    ///     Lists the entities that match a query.
    /// </summary>
    /// <param name="query">The <see cref="EntityQuery"/>.</param>
    /// <returns>One <see cref="EntityPage"/>.</returns>
    /// <exception cref="TimeoutException">If the game did not answer in time, for example because it does not run anymore.</exception>
    Task<EntityPage> QueryAsync(EntityQuery query);

    /// <summary>
    ///     Looks into an entity.
    /// </summary>
    /// <param name="id">The id of the entity.</param>
    /// <param name="version">The version of the entity.</param>
    /// <returns>The <see cref="EntityDetails"/>, or <c>null</c> if the entity does not exist (anymore).</returns>
    /// <exception cref="TimeoutException">If the game did not answer in time, for example because it does not run anymore.</exception>
    Task<EntityDetails?> InspectAsync(int id, int version);

    /// <summary>
    ///     Lists the fields of a component that can be filtered by.
    /// </summary>
    /// <param name="component">The full type name of the component.</param>
    /// <returns>The <see cref="ComponentField"/>s, or <c>null</c> if no entity of the world has that component.</returns>
    /// <exception cref="TimeoutException">If the game did not answer in time, for example because it does not run anymore.</exception>
    Task<IReadOnlyList<ComponentField>?> FieldsAsync(string component);
}
