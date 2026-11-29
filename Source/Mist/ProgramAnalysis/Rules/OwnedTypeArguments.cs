using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal enum ElementPosition
{
    ArrayElement,
    StackElement,
    FunctionParameter,
    FunctionResult,
}

internal sealed record TypeArgumentRefusal(MistDiagnostic Descriptor, SlotValue[] Args);

/// <summary>
/// Ownership-v3 Requirement 5 and the container half of 4.5, as decisions over one type argument or one
/// element. A type parameter of an alias or a newtype is substitution rather than generic code, so a slot it
/// fills is judged by <see cref="Expansion"/> at each use and admitted where the declaration writes it. An
/// unconstrained parameter never stands for an owned value, so a closed argument is judged with each one read
/// as holding nothing: the copyability of a type over a native struct is otherwise judged from type arguments
/// its storage never holds. A type parameter a .NET method declares is no ownership position: Requirement 11.1
/// makes what is passed to it a move into .NET, and 11.3 judges what comes back.
/// </summary>
internal static class OwnedTypeArguments
{
    private const int MaximumDepth = 8;

    private enum Demand
    {
        None,
        Shared,
        SharedHoldable,
        Holdable,
    }

    public static TypeArgumentRefusal? Slot(TypeArgumentClosing closing, IMistType argument, CloneDerivation clones)
    {
        if(argument is ErrorType || closing.Parameter is { IsDependent: true, IsPack: false } || argument is LiftedType { Value: not TypePackValue } || RefStructs.Is(argument))
        {
            return null;
        }

        return DemandOf(closing, argument, clones) switch
        {
            Demand.None => null,
            var demand when argument is TypeParameter offered => Open(closing.Parameter, offered, demand, clones),
            var demand => Closed(closing.Parameter, argument, demand, clones),
        };
    }

    public static TypeArgumentRefusal? Element(IMistType element, ElementPosition position, CloneDerivation clones)
    {
        if(element is ErrorType || RefStructs.Is(element))
        {
            return null;
        }

        var held = OwnedTypes.DisciplineOf(element);

        if(position == ElementPosition.ArrayElement && held is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Affine)
        {
            return new TypeArgumentRefusal(ProgramAnalysisDiagnostics.ArrayElementDiscipline, [new EnumValue(DisciplineAnalyzer.Display(held)), DiagnosticSnapshot.Type(element)]);
        }

        return OwnedTypes.IsOwnedValue(element, clones)
            ? new TypeArgumentRefusal(ProgramAnalysisDiagnostics.OwnedValueElement, [DiagnosticSnapshot.Type(element), new EnumValue(Describe(position))])
            : null;
    }

    public static IEnumerable<TypeArgumentRefusal> Expansion(IHasTypeParameters definition, TypeArgumentClosing closing, CloneDerivation clones)
    {
        var open = OpenForm(definition);

        return open is null ? [] : Walk(open, closing.Closing, definition.TypeParametersList, closing, top: true, clones, depth: 0);
    }

    public static IReadOnlySet<Storm.Runtime.SyntaxNode> RefusedAt(IEnumerable<TypeArgumentClosing> closings, CloneDerivation clones)
    {
        return closings.Where(closing => !OwnedTypes.IsPlaceholder(closing.Parameter) && closing.Argument is not ErrorType
            && Elements(closing.Parameter, closing.Argument).Any(argument => Slot(closing, argument, clones) is not null))
            .Select(closing => closing.Node).ToHashSet<Storm.Runtime.SyntaxNode>(ReferenceEqualityComparer.Instance);
    }

    public static bool RefusesWithin(IMistType type, CloneDerivation clones)
    {
        return RefusesWithin(type, clones, depth: 0);
    }

    public static bool HoldsOnlyHoldable(TypeParameter parameter, CloneDerivation clones)
    {
        return parameter is { DeclaringMethod: null, DeclaringType: { } declaring }
            && declaring is IHasTypeParameters host and not (TypeAlias or Newtype)
            && host.TypeParametersList.Contains(parameter)
            && OwnedTypes.IsOwnedType(declaring, clones);
    }

    public static IEnumerable<IMistType> Elements(TypeParameter parameter, IMistType argument)
    {
        if(!parameter.IsPack)
        {
            return [argument];
        }

        return argument switch
        {
            LiftedType { Value: TypePackValue pack } => pack.Elements.SelectMany(element => element switch
            {
                SpreadType { Operand: TupleType tuple } => tuple.ElementTypes,
                SpreadType spread => [spread.Operand],
                _ => [element],
            }),
            TypeParameter whole => [whole],
            _ => [],
        };
    }

    public static IEnumerable<(IMistType Type, ElementPosition Position)> Parts(IFunctionType function)
    {
        return [.. function.ParameterTypes.Select(parameter => (parameter, ElementPosition.FunctionParameter)), (function.ReturnType, ElementPosition.FunctionResult)];
    }

    public static bool IsArray(IMistType definition)
    {
        return definition.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName;
    }

    private static bool RefusesWithin(IMistType type, CloneDerivation clones, int depth)
    {
        if(depth > MaximumDepth)
        {
            return false;
        }

        return type switch
        {
            UnionType union => union.Constituents.Any(constituent => RefusesWithin(constituent, clones, depth + 1)),
            INamedTupleType named => RefusesWithin(named.Underlying, clones, depth + 1),
            ITupleType tuple => tuple.ElementTypes.Any(element => RefusesWithin(element, clones, depth + 1)),
            FunctionType function => Parts(function).Any(part => Element(part.Type, part.Position, clones) is not null || RefusesWithin(part.Type, clones, depth + 1)),
            ConstructedType { Definition: var definition } array when IsArray(definition)
                => Element(array.TypeArguments[0], ElementPosition.ArrayElement, clones) is not null || RefusesWithin(array.TypeArguments[0], clones, depth + 1),
            ConstructedType { Definition: IHasTypeParameters substituted } constructed when OpenForm(substituted) is { } source
                => RefusesWithin(TypeSubstitution.ForParameters(substituted.TypeParametersList, constructed.TypeArguments).Apply(source, interner: null), clones, depth + 1),
            ConstructedType { Definition: IHasTypeParameters generic } constructed => generic.TypeParametersList
                .Zip(constructed.TypeArguments)
                .Any(pair => Elements(pair.First, pair.Second).Any(argument =>
                    Slot(new TypeArgumentClosing(pair.First, argument, null!, TypeSubstitution.Empty), argument, clones) is not null
                    || RefusesWithin(argument, clones, depth + 1))),
            _ => false,
        };
    }

    private static Demand DemandOf(TypeArgumentClosing closing, IMistType argument, CloneDerivation clones)
    {
        var parameter = closing.Parameter;

        if(OwnedTypes.IsOwnedType(parameter, clones) || parameter.DeclaringMethod is { DeclaringType.Assembly.Kind: MistAssemblyKind.Ambient })
        {
            return Demand.None;
        }

        if(parameter is { DeclaringMethod: null, DeclaringType: AbstractType }
            && ((closing.Site is ClosingSite.ImplementsList or ClosingSite.Conformance && closing.Subject is { } implementer && OwnedTypes.IsOwnedType(implementer, clones))
                || (closing.Site == ClosingSite.ConstraintBound && ReferenceEquals(argument, closing.Subject))))
        {
            return Demand.None;
        }

        if(IsValueTaskResult(parameter))
        {
            return Demand.Holdable;
        }

        return HoldsOnlyHoldable(parameter, clones) ? Demand.SharedHoldable : Demand.Shared;
    }

    private static TypeArgumentRefusal? Closed(TypeParameter parameter, IMistType argument, Demand demand, CloneDerivation clones)
    {
        if(demand != Demand.Holdable && OwnedTypes.IsOwnedValue(Settled(argument, clones), clones))
        {
            return OwnedValue(parameter, argument);
        }

        return demand != Demand.Shared && !OwnedTypes.Holdable(argument, clones)
            ? NotHoldable(parameter, argument)
            : null;
    }

    private static TypeArgumentRefusal? Open(TypeParameter parameter, TypeParameter offered, Demand demand, CloneDerivation clones)
    {
        if(OwnedTypes.IsPlaceholder(offered))
        {
            return null;
        }

        if(OwnedTypes.IsOwnedType(offered, clones) || IsValueTaskResult(offered))
        {
            return demand == Demand.Holdable ? null : OwnedValue(parameter, offered);
        }

        return demand == Demand.Shared ? null : NotHoldable(parameter, offered);
    }

    private static IEnumerable<TypeArgumentRefusal> Walk(
        IMistType open, TypeSubstitution closing, IReadOnlyList<TypeParameter> placeholders, TypeArgumentClosing at, bool top, CloneDerivation clones, int depth)
    {
        if(depth > MaximumDepth || !Mentions(open, placeholders))
        {
            yield break;
        }

        if(open is FunctionType function && closing.Apply(function, interner: null) is IFunctionType closedFunction
            && Parts(function).All(part => Element(part.Type, part.Position, clones) is null))
        {
            foreach(var part in Parts(closedFunction))
            {
                if(Element(part.Type, part.Position, clones) is { } refusal)
                {
                    yield return refusal;
                }
            }
        }

        IEnumerable<(IMistType Open, Func<IMistType, TypeArgumentRefusal?> Judge)> positions = open switch
        {
            RefinedType refined => [(refined.BaseType, static _ => null)],
            UnionType union => union.Constituents.Select(constituent => (constituent, (Func<IMistType, TypeArgumentRefusal?>)(static _ => null))),
            INamedTupleType named => [(named.Underlying, static _ => null)],
            ITupleType tuple => tuple.ElementTypes.Select(element => (element, (Func<IMistType, TypeArgumentRefusal?>)(static _ => null))),
            FunctionType opened => Parts(opened).Select(part => (part.Type, (Func<IMistType, TypeArgumentRefusal?>)(static _ => null))),
            ConstructedType { Definition: var definition } array when IsArray(definition)
                => [(array.TypeArguments[0], type => Element(type, ElementPosition.ArrayElement, clones))],
            ConstructedType { Definition: IHasTypeParameters substituted } constructed when OpenForm(substituted) is { } source
                => [(TypeSubstitution.ForParameters(substituted.TypeParametersList, constructed.TypeArguments).Apply(source, interner: null), static _ => null)],
            ConstructedType { Definition: IHasTypeParameters generic } constructed => generic.TypeParametersList.Zip(constructed.TypeArguments)
                .SelectMany(pair => Elements(pair.First, pair.Second).Select(argument => (argument, (Func<IMistType, TypeArgumentRefusal?>)(type =>
                    Slot(new TypeArgumentClosing(pair.First, type, at.Node, TypeSubstitution.Empty, at.BoundIn, top ? at.Site : ClosingSite.Written, top ? at.Subject : null), type, clones))))),
            _ => [],
        };

        foreach(var (part, judge) in positions)
        {
            if(Mentions(part, placeholders) && judge(part) is null && judge(closing.Apply(part, interner: null)) is { } refusal)
            {
                yield return refusal;
            }

            foreach(var nested in Walk(part, closing, placeholders, at, top: false, clones, depth + 1))
            {
                yield return nested;
            }
        }
    }

    private static IMistType? OpenForm(IHasTypeParameters definition)
    {
        return definition switch
        {
            TypeAlias alias => alias.AliasedType,
            Newtype newtype => newtype.SourceType,
            ConcreteType { CloneSourceType: { } source } => source,
            _ => null,
        };
    }

    private static IMistType Settled(IMistType argument, CloneDerivation clones)
    {
        var open = new List<TypeParameter>();
        Collect(argument, open);
        _ = open.RemoveAll(parameter => OwnedTypes.IsOwnedType(parameter, clones));

        return open.Count == 0
            ? argument
            : TypeSubstitution.ForParameters(open, [.. open.Select(_ => (IMistType)new TupleType([]))]).Apply(argument, interner: null);
    }

    private static void Collect(IMistType type, List<TypeParameter> found)
    {
        switch(type)
        {
            case TypeParameter parameter when !found.Contains(parameter):
                found.Add(parameter);
                break;

            case RefinedType refined:
                Collect(refined.BaseType, found);
                break;

            case UnionType union:
                union.Constituents.ToList().ForEach(constituent => Collect(constituent, found));
                break;

            case ITupleType tuple:
                tuple.ElementTypes.ToList().ForEach(element => Collect(element, found));
                break;

            case FunctionType function:
                Parts(function).ToList().ForEach(part => Collect(part.Type, found));
                break;

            case ConstructedType constructed:
                constructed.TypeArguments.ToList().ForEach(argument => Collect(argument, found));
                break;
        }
    }

    private static bool Mentions(IMistType type, IReadOnlyList<TypeParameter> parameters)
    {
        return type switch
        {
            TypeParameter parameter => parameters.Contains(parameter),
            RefinedType refined => Mentions(refined.BaseType, parameters),
            UnionType union => union.Constituents.Any(constituent => Mentions(constituent, parameters)),
            INamedTupleType named => Mentions(named.Underlying, parameters),
            ITupleType tuple => tuple.ElementTypes.Any(element => Mentions(element, parameters)),
            FunctionType function => Parts(function).Any(part => Mentions(part.Type, parameters)),
            SpreadType spread => Mentions(spread.Operand, parameters),
            LiftedType { Value: TypePackValue pack } => pack.Elements.Any(element => Mentions(element, parameters)),
            ConstructedType constructed => constructed.TypeArguments.Any(argument => Mentions(argument, parameters))
                || (constructed.Enclosing is { } enclosing && Mentions(enclosing, parameters)),
            _ => false,
        };
    }

    private static bool IsValueTaskResult(TypeParameter parameter)
    {
        return parameter.DeclaringMethod is null
            && parameter.DeclaringType?.FullyQualifiedName == WellKnownTypes.ValueTaskGeneric.FullyQualifiedName;
    }

    private static TypeArgumentRefusal OwnedValue(TypeParameter parameter, IMistType argument)
    {
        return new TypeArgumentRefusal(ProgramAnalysisDiagnostics.OwnedValueTypeArgument, [DiagnosticSnapshot.Type(argument), new NameValue(parameter.Name)]);
    }

    private static TypeArgumentRefusal NotHoldable(TypeParameter parameter, IMistType argument)
    {
        var owner = parameter.DeclaringType is { } declaring ? DiagnosticSnapshot.Type(declaring) : DiagnosticSnapshot.Type(parameter);
        return new TypeArgumentRefusal(ProgramAnalysisDiagnostics.TypeArgumentNotHoldable, [DiagnosticSnapshot.Type(argument), new NameValue(parameter.Name), owner]);
    }

    private static string Describe(ElementPosition position)
    {
        return position switch
        {
            ElementPosition.ArrayElement => "An array element",
            ElementPosition.StackElement => "A stack buffer element",
            ElementPosition.FunctionParameter => "A function type's parameter",
            _ => "A function type's result",
        };
    }
}