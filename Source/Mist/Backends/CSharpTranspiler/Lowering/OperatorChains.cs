using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The types an enum's value is cast to, in order, before C# converts it to a target by itself. An enum reaches its
/// underlying type, a newtype its source and a constituent its union each by an operator of its own, and C# applies
/// one operator in a conversion. Mist counts none of them as a user-declared conversion, so the chain is lowered here
/// and not refused (cast-operators spec Requirement 8.13). The last operator is left to C#, except into an abstract and
/// out of a .NET enum: C# applies no operator on the way to an interface, and takes its own enum for a number only when told to.
/// </summary>
internal static class OperatorChains
{
    public static IReadOnlyList<IMistType> Steps(IMistType from, IMistType? to)
    {
        var declared = Plain(from);

        if(to is null || declared is not EnumType { Assembly.HasMistSource: var chained })
        {
            return [];
        }

        var target = Plain(to);
        var held = declared;
        var steps = new List<IMistType>();

        while(!ConversionRelation.IsWithinAsItself(held, target) && chained && Next(held) is { } next)
        {
            steps.Add(next);
            held = Plain(next);
        }

        var entered = UnionEntry.Unwrapped(declared, to);

        if(!ConversionRelation.IsWithinAsItself(held, target))
        {
            return entered is null ? [] : [entered];
        }

        return entered is null && !EntersAbstract(to) && !LeavesClrEnum(steps) ? [.. steps.SkipLast(1)] : steps;
    }

    public static bool EntersAbstract(IMistType? to)
    {
        return to is not null && Plain(OptionalUnion.InnerType(Plain(to)) ?? to) is AbstractType or ConstructedType { Definition: AbstractType };
    }

    public static string Unwound(IMistType from, IMistType? to, string operand)
    {
        return Steps(from, to).Aggregate(operand, (value, step) => $"({TypeNameEmitter.Emit(step)})({value})");
    }

    private static IMistType? Next(IMistType type)
    {
        return type is EnumType declared ? declared.UnderlyingType : ConversionRelation.CloneSourceOf(type);
    }

    private static bool LeavesClrEnum(List<IMistType> steps)
    {
        return steps.Count > 1 && ClrEnumNumber.Has(steps[^2]);
    }

    private static IMistType Plain(IMistType type)
    {
        return BodyEmitter.Unaliased(TypeNameEmitter.Closed(type));
    }
}