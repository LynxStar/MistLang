using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The types an enum's value is cast to, in order, before C# converts it to a target by itself. An enum reaches its
/// underlying type, a newtype its source and a constituent its union each by an operator of its own, and C# applies
/// one operator in a conversion. Mist counts none of them as a user-declared conversion, so the chain is lowered here
/// and not refused (cast-operators spec Requirement 8.13). The last operator is left to C#, except into a type
/// spelled as an interface and out of a .NET enum: C# applies no operator on the way to an interface, and takes its own
/// enum for a number only when told to.
/// </summary>
internal static class OperatorChains
{
    public static IReadOnlyList<IMistType> Steps(IMistType from, IMistType? to)
    {
        var declared = Plain(from);

        if(to is null || EnumClosings.Declared(declared) is not { Assembly.HasMistSource: var chained })
        {
            return [];
        }

        var target = Plain(to);
        var held = declared;
        var steps = new List<IMistType>();

        while(!Holds(target, held) && chained && Next(held) is { } next)
        {
            steps.Add(next);
            held = Plain(next);
        }

        var entered = UnionEntry.Unwrapped(declared, to);

        if(!Holds(target, held))
        {
            return entered is null ? [] : [entered];
        }

        return entered is null && EnumClosings.CopySource(from) is null && !EntersInterface(to) && !LeavesClrEnum(steps) ? [.. steps.SkipLast(1)] : steps;
    }

    public static bool EntersInterface(IMistType? to)
    {
        var present = to is null ? null : Plain(OptionalUnion.InnerType(Plain(to)) ?? to);

        return present is AbstractType or ConstructedType { Definition: AbstractType } || SlotBases.Answered(present) is not null;
    }

    public static IReadOnlyList<IMistType>? ToValueOf(IMistType from, IMistType held)
    {
        var steps = new List<IMistType>();

        for(var next = Next(Plain(from)); next is not null; next = Next(Plain(next)))
        {
            steps.Add(next);

            if(HeldValues(next, held).Any())
            {
                return steps;
            }
        }

        return null;
    }

    public static IEnumerable<IMistType> HeldValues(IMistType value, IMistType held)
    {
        var plain = Plain(value);

        return plain is UnionType union && !OptionalUnion.IsOptional(union)
            ? union.Constituents.Select(Plain).Where(constituent => IsValueOf(constituent, held))
            : IsValueOf(plain, held) ? [value] : [];
    }

    private static bool IsValueOf(IMistType value, IMistType held)
    {
        return ConversionRelation.CloneSourceOf(value) is not null
            ? ConversionRelation.IsWithinAsItself(value, held) || ConversionRelation.IsWithinAsItself(held, value) || ConversionRelation.CopiesAClone(held, value)
            : EnumClosings.Declared(value) is null
                && (ConversionClassifier.IsFree(value, held, interner: null) || ConversionClassifier.IsFree(held, value, interner: null) || ConversionRelation.CopiesAClone(held, value));
    }

    private static bool Holds(IMistType target, IMistType held)
    {
        return ConversionRelation.IsWithinAsItself(held, target)
            || (EntersInterface(target) && held is ClassType or StructType or ConstructedType && Next(held) is null
                && ConversionClassifier.IsFree(held, target, interner: null));
    }

    public static string Unwound(IMistType from, IMistType? to, string operand)
    {
        foreach(var step in Steps(from, to))
        {
            operand = EnumClosings.CopySource(from) is { } source && TypeIdentity.Same(source, step)
                ? Copy(from, step, operand) : $"({TypeNameEmitter.Emit(step)})({operand})";
            from = step;
        }

        return operand;
    }

    public static (string Opening, string Closing)? Copying(IMistType from, IMistType to)
    {
        return EnumClosings.CopySource(from) is { } source && TypeIdentity.Same(source, to) && !Native(from, to)
            ? ($"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.BitCast<{TypeNameEmitter.Emit(from)}, {TypeNameEmitter.Emit(to)}>(", ")") : null;
    }

    public static string Copy(IMistType from, IMistType to, string value)
    {
        return Native(from, to) ? $"(({TypeNameEmitter.Emit(to)})({value}))"
            : $"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.BitCast<{TypeNameEmitter.Emit(from)}, {TypeNameEmitter.Emit(to)}>({value})";
    }

    private static bool Native(IMistType from, IMistType to)
    {
        return EnumClosings.Declared(PackedStorage.Unwrap(from)) is { } source && NativeEnum.Holds(source)
            && EnumClosings.Declared(PackedStorage.Unwrap(to)) is { } target && NativeEnum.Holds(target);
    }

    private static IMistType? Next(IMistType type)
    {
        return EnumClosings.Declared(type) is null ? ConversionRelation.CloneSourceOf(type) : EnumClosings.CopySource(type) ?? EnumClosings.Underlying(type);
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