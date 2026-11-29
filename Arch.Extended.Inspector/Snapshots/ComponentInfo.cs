using Arch.Core;
using Arch.Extended.Inspector.Layout;

namespace Arch.Extended.Inspector;

/// <summary>
///     The <see cref="ComponentInfo"/> record
///     describes a component type that lives in a world, independent of any entity.
/// </summary>
/// <param name="Type">The component <see cref="System.Type"/>.</param>
/// <param name="Id">The id Arch assigned to the component type.</param>
/// <param name="ByteSize">The size of one component in bytes.</param>
/// <param name="ContainsReferences">If the component holds managed references, which the garbage collector has to scan.</param>
/// <param name="ReorderSavings">The bytes per component that reordering its fields would save, zero if none or if it can not be analyzed.</param>
/// <param name="Layout">How the runtime lays the component out in memory, <c>null</c> if that can not be found out.</param>
public sealed record ComponentInfo(Type Type, int Id, int ByteSize, bool ContainsReferences, int ReorderSavings, StructLayout? Layout = null)
{
    /// <summary>
    ///     The short name of the component type.
    /// </summary>
    public string Name => Type.Name;

    /// <summary>
    ///     Creates the <see cref="ComponentInfo"/> of a <see cref="ComponentType"/>.
    /// </summary>
    /// <param name="componentType">The <see cref="ComponentType"/>.</param>
    /// <returns>The new <see cref="ComponentInfo"/>.</returns>
    public static ComponentInfo Create(ComponentType componentType)
    {
        var type = componentType.Type;
        var layout = StructLayoutAnalyzer.Analyze(type);

        return new ComponentInfo(
            type,
            componentType.Id,
            componentType.ByteSize,
            StructLayoutAnalyzer.ContainsReferences(type),
            layout?.ReorderSavings ?? 0,
            StructLayoutMapper.Map(type));
    }
}
