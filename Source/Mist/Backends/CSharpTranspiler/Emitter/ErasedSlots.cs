using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// Whether a member's C# signature leaves out a slot its Mist signature holds, so that C# overload resolution, which
/// sees only what is left, could choose it where the binder refused it, or choose another member over it. A slot is
/// left out where its value stands in a length C# does not keep, in a value-routed parameter, or in a value-routed
/// type parameter of the member, which travels as a hidden argument. A refinement is not a slot here: the binder does
/// not choose between overloads by one either.
/// </summary>
internal static class ErasedSlots
{
    public static bool Rechosen(Method method)
    {
        if(method is not { DeclarationNode: not null, Modifiers.IsIntrinsic: false } || method.DeclaringType is MemberType { Modifiers.IsIntrinsic: true })
        {
            return false;
        }

        var carried = method.DeclaringBlock is { } block ? [.. block.TypeParametersList, .. method.TypeParametersList] : method.TypeParametersList;

        return SlotRoutes.Carried(carried).Count > 0 || method.ParametersList.Exists(parameter => Erases(parameter.Type));
    }

    public static bool Rechosen(Method left, Method right)
    {
        var pairs = left.ParametersList.Zip(right.ParametersList).Select(pair => (Left: pair.First.Type, Right: pair.Second.Type)).ToList();

        return pairs.Exists(pair => Erases(pair.Left) || Erases(pair.Right))
            && !pairs.Exists(pair => (Erases(pair.Left) && ReceiverRivals.IsScalar(pair.Right)) || (Erases(pair.Right) && ReceiverRivals.IsScalar(pair.Left)));
    }

    public static bool Erases(IMistType type)
    {
        return type switch
        {
            LiftedType or CapturedValue => true,
            ConstructedType constructed => ErasesIn(constructed),
            TypeAlias { AliasedType: { } aliased } => Erases(aliased),
            RefinedType refined => Erases(refined.BaseType),
            UnionType union => union.Constituents.Any(Erases),
            ITupleType tuple => tuple.ElementTypes.Any(Erases),
            FunctionType function => function.ParameterTypes.Any(Erases) || Erases(function.ReturnType),
            _ => false,
        };
    }

    /// <summary>
    /// What separates a type from another of its C# spelling: each literal its slots leave out and each reference it holds
    /// as an optional, placed by where they stand, or nothing. A slot a type parameter fills names no value to tell by.
    /// </summary>
    public static string Dropped(IMistType type)
    {
        return type switch
        {
            ConstructedType constructed when SlotLift.Erased(constructed) is { } lifted => Dropped(lifted),
            ConstructedType { Definition: IHasTypeParameters generic } constructed => Placed(
                [.. constructed.TypeArguments.Select((argument, i) => IsDropped(constructed, generic, i)
                    ? argument is LiftedType literal ? literal.FullyQualifiedName : ""
                    : Dropped(argument)), constructed.Enclosing is { } enclosing ? Dropped(enclosing) : ""]),
            TypeAlias { AliasedType: { } aliased } => Dropped(aliased),
            RefinedType refined => Dropped(refined.BaseType),
            UnionType when OptionalUnion.InnerType(type) is { } inner => $"{Dropped(inner)}{(TypeNameEmitter.IsReferenceKind(inner) ? "?" : "")}",
            UnionType union => Placed(union.Constituents.Select(Dropped)),
            ITupleType tuple => Placed(tuple.ElementTypes.Select(Dropped)),
            FunctionType function => Placed(function.ParameterTypes.Append(function.ReturnType).Select(Dropped)),
            _ => "",
        };
    }

    public static string Placed(IEnumerable<string> dropped)
    {
        var parts = dropped.ToList();
        return parts.TrueForAll(part => part.Length == 0) ? "" : $"({string.Join(",", parts)})";
    }

    private static bool IsDropped(ConstructedType constructed, IHasTypeParameters generic, int ordinal)
    {
        return (LengthErasure.IsLengthIndexed(constructed) && ordinal == 1)
            || (ordinal < generic.TypeParametersList.Count && generic.TypeParametersList[ordinal] is { IsDependent: true } slot && SlotRoutes.IsValueRouted(slot));
    }

    private static bool ErasesIn(ConstructedType constructed)
    {
        if(SlotLift.Erased(constructed) is { } lifted)
        {
            return Erases(lifted);
        }

        var parameters = constructed.Definition is IHasTypeParameters generic ? generic.TypeParametersList : [];

        for(var ordinal = 0; ordinal < constructed.TypeArguments.Count; ordinal++)
        {
            var argument = constructed.TypeArguments[ordinal];
            var dependent = ordinal < parameters.Count && parameters[ordinal].IsDependent;
            var dropped = (LengthErasure.IsLengthIndexed(constructed) && ordinal == 1) || (dependent && SlotRoutes.IsValueRouted(parameters[ordinal]));

            if(dropped ? argument is not UnknownValueType : !dependent && Erases(argument))
            {
                return true;
            }
        }

        return constructed.Enclosing is { } enclosing && ErasesIn(enclosing);
    }
}