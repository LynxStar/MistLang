using System.Collections.Immutable;

namespace Mist.Backends.CSharpTranspiler.Emitter.Storage;

internal static class TupleStorage
{
    private static readonly CsNamed Definition = new("System", "ValueTuple");

    public static CsType Of(ImmutableArray<CsType> elements)
    {
        if(elements.IsEmpty)
        {
            return Definition;
        }

        return new CsConstructed(Definition, Pack(elements, Of));
    }

    public static CsNew Construct(CsType type, ImmutableArray<CsExpression> arguments)
    {
        return new CsNew(type, Pack(arguments, tail => Construct(((CsConstructed)type).Arguments[^1], tail)));
    }

    private static ImmutableArray<T> Pack<T>(ImmutableArray<T> elements, Func<ImmutableArray<T>, T> rest)
    {
        return elements.Length <= 7 ? elements : [.. elements[..7], rest(elements[7..])];
    }
}