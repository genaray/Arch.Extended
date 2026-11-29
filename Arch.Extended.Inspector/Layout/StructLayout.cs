namespace Arch.Extended.Inspector.Layout;

/// <summary>
///     The <see cref="LayoutGap"/> record
///     is a stretch of bytes in a struct that no field uses. The processor reads it with the rest, it only costs memory and cache.
/// </summary>
/// <param name="Offset">Where the gap begins, in bytes from the start of the struct.</param>
/// <param name="Size">How many bytes it is long.</param>
public sealed record LayoutGap(int Offset, int Size);

/// <summary>
///     The <see cref="FieldLayout"/> record
///     tells where one field of a struct lies in memory.
/// </summary>
/// <param name="Name">The name of the field. A field behind a property is called like the property.</param>
/// <param name="Type">The type of the field written the way it is in code.</param>
/// <param name="Offset">Where the field begins, in bytes from the start of the struct it belongs to.</param>
/// <param name="Size">How many bytes the field is long.</param>
/// <param name="IsReference"><c>true</c> if the field is a reference to an object on the heap, which the garbage collector has to follow.</param>
/// <param name="Inner">The layout of the field if it is a struct itself, <c>null</c> otherwise or if it is nested too deeply.</param>
public sealed record FieldLayout(string Name, string Type, int Offset, int Size, bool IsReference, StructLayout? Inner);

/// <summary>
///     The <see cref="StructLayout"/> record
///     tells how a struct is laid out in memory by the runtime: which field is where, and which bytes are left unused.
/// </summary>
/// <param name="Size">The size of the struct in bytes.</param>
/// <param name="Fields">The fields in the order they lie in memory, which is not always the order they are declared in.</param>
/// <param name="Gaps">The bytes between and after the fields that none of them uses.</param>
public sealed record StructLayout(int Size, IReadOnlyList<FieldLayout> Fields, IReadOnlyList<LayoutGap> Gaps)
{
    /// <summary>
    ///     How many bytes no field uses.
    /// </summary>
    public int PaddingBytes => Gaps.Sum(gap => gap.Size);

    /// <summary>
    ///     <c>true</c> if the struct holds a reference, or a struct that does.
    /// </summary>
    public bool ContainsReferences => Fields.Any(field => field.IsReference || field.Inner?.ContainsReferences == true);

    /// <summary>
    ///     Whether elements of an array of this struct never straddle two cache lines, which is the case if the size divides the size of a line.
    /// </summary>
    public bool FitsCacheLines => Size > 0 && CacheLineBytes % Size == 0;

    /// <summary>
    ///     How many elements of an array fit into one cache line, rounded down. Zero if one element is larger than a line.
    /// </summary>
    public int ElementsPerCacheLine => Size == 0 ? 0 : CacheLineBytes / Size;

    /// <summary>
    ///     The size of a cache line in bytes, which is 64 on the processors games run on.
    /// </summary>
    public const int CacheLineBytes = 64;
}
