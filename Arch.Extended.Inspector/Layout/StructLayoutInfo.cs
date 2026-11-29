namespace Arch.Extended.Inspector.Layout;

/// <summary>
///     The <see cref="StructLayoutInfo"/> record
///     describes how much memory a struct occupies and how much it could occupy if its fields were declared in a different order.
/// </summary>
/// <param name="ActualSize">The size of the struct in bytes as the runtime lays it out.</param>
/// <param name="OptimalSize">The smallest size reachable by only reordering the fields.</param>
/// <param name="Alignment">The alignment of the struct in bytes.</param>
public sealed record StructLayoutInfo(int ActualSize, int OptimalSize, int Alignment)
{
    /// <summary>
    ///     The bytes every instance would save by declaring its fields from the largest to the smallest alignment.
    /// </summary>
    public int ReorderSavings => ActualSize - OptimalSize;
}
