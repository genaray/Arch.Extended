using System.Reflection;
using System.Runtime.CompilerServices;

namespace Arch.Extended.Inspector;

/// <summary>
///     Reflection helpers about structs that the entity browser and the layout analysis share.
/// </summary>
internal static class StructReflection
{
    /// <summary>
    ///     Selects every field of an instance, including private ones and the backing fields of properties.
    /// </summary>
    public const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly MethodInfo SizeOfMethod = typeof(Unsafe).GetMethod(nameof(Unsafe.SizeOf))!;

    /// <summary>
    ///     Asks the runtime for the size of a type, which <see cref="Unsafe.SizeOf{T}"/> only answers for a type known at compile time.
    /// </summary>
    /// <param name="type">The type, which must not be an open generic type.</param>
    /// <returns>The size in bytes as the runtime lays it out.</returns>
    public static int SizeOf(Type type)
    {
        return (int)SizeOfMethod.MakeGenericMethod(type).Invoke(null, null)!;
    }
}
