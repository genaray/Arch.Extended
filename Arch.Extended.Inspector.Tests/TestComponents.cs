namespace Arch.Extended.Inspector.Tests;

public struct Position
{
    public float X, Y;
}

public struct Velocity
{
    public float X, Y;
}

public struct Tag
{
}

public struct Named
{
    public string Name;
}

public struct Big
{
    public long A, B, C, D, E, F, G, H, I;
}

public struct PaddedBetweenLongs
{
    public byte First;
    public long Second;
    public byte Third;
}

public struct PackedByDeclaration
{
    public long Second;
    public byte First;
    public byte Third;
}

public struct PaddedBetweenInts
{
    public byte A;
    public int B;
    public byte C;
    public int D;
}

public enum SmallKind : byte
{
    None
}

public struct WithEnum
{
    public byte A;
    public SmallKind Kind;
    public int B;
}

public struct WithNestedStruct
{
    public byte Flag;
    public Position Position;
    public byte Other;
}
