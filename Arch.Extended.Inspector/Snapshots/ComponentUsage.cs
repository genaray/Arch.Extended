namespace Arch.Extended.Inspector;

/// <summary>
///     The <see cref="ComponentUsage"/> record
///     sums up how a component type is used across all archetypes of a world.
/// </summary>
/// <param name="Component">The component type.</param>
/// <param name="ArchetypeCount">The amount of archetypes that store it.</param>
/// <param name="EntityCount">The amount of entities that have it.</param>
/// <param name="AllocatedEntityCount">The amount of component slots allocated for it, used or not.</param>
public sealed record ComponentUsage(ComponentInfo Component, int ArchetypeCount, long EntityCount, long AllocatedEntityCount)
{
    /// <summary>
    ///     The bytes occupied by existing components of this type.
    /// </summary>
    public long UsedBytes => EntityCount * Component.ByteSize;

    /// <summary>
    ///     The bytes allocated for components of this type.
    /// </summary>
    public long AllocatedBytes => AllocatedEntityCount * Component.ByteSize;
}
