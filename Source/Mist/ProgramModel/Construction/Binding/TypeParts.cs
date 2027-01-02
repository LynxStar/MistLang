using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

[Flags]
internal enum TypePart
{
    TypeArgument = 1,
    DependentArgument = 1 << 1,
    Enclosing = 1 << 2,
    Constituent = 1 << 3,
    TupleElement = 1 << 4,
    FunctionInput = 1 << 5,
    Result = 1 << 6,
    Qualification = 1 << 7,
    RefinedBase = 1 << 8,
    AliasTarget = 1 << 9,
    SpreadOperand = 1 << 10,
    LiftedDomain = 1 << 11,
    PackElement = 1 << 12,

    Arguments = TypeArgument | DependentArgument,
    Structure = Arguments | Enclosing | Constituent | TupleElement | FunctionInput | Result
}

internal static class TypeParts
{
    internal readonly struct Sequence
    {
        public TypePart Role { get; }
        public IReadOnlyList<IMistType> Items { get; }

        public Sequence(TypePart role, IReadOnlyList<IMistType> items)
        {
            Role = role;
            Items = items;
        }
    }

    internal readonly struct Child
    {
        public TypePart Role { get; }
        public IMistType Type { get; }

        public Child(TypePart role, IMistType type)
        {
            Role = role;
            Type = type;
        }
    }

    public static (Sequence Arguments, ConstructedType? Enclosing) Construction(ConstructedType type)
    {
        return (new(TypePart.Arguments, type.TypeArguments), type.Enclosing);
    }

    public static (Sequence Inputs, Child Result) Signature(IFunctionType type)
    {
        return (new(TypePart.FunctionInput, type.ParameterTypes), new(TypePart.Result, type.ReturnType));
    }

    public static Sequence Elements(ITupleType tuple)
    {
        return new(TypePart.TupleElement, tuple.ElementTypes);
    }

    public static Sequence Constituents(IUnionType union)
    {
        return new(TypePart.Constituent, union.Constituents);
    }

    public static Sequence Elements(TypePackValue pack)
    {
        return new(TypePart.PackElement, pack.Elements);
    }

    public static bool Any(IMistType type, TypePart parts, Func<IMistType, bool> matches)
    {
        return TypeGraphWalk.Any(type, (TypeWalkRole)parts, TypeWalkAdapter.Search, matches);
    }

    public static void Visit(IMistType type, TypePart parts, Action<IMistType> visit)
    {
        TypeGraphWalk.Visit(type, (TypeWalkRole)parts, TypeWalkAdapter.Search, visit);
    }

    public static IMistType Rewrite(IMistType type, TypePart parts, TypeInterner interner, Func<IMistType, IMistType> replace)
    {
        return TypeGraphWalk.Rewrite(type, (TypeWalkRole)parts, new TypeWalkAdapter(interner), replace);
    }
}