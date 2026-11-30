#if !NET5_0_OR_GREATER
// ReSharper disable once CheckNamespace
namespace System.Runtime.CompilerServices;

/// <summary>
///     Allows records and init-only properties to be used while targeting netstandard2.1, where the compiler does not find this type.
/// </summary>
internal static class IsExternalInit
{
}
#endif
