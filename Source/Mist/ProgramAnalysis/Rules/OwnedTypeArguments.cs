using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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

internal static class OwnedTypeArguments
{
    private enum Demand
    {
        None,
        Shared,
        SharedHoldable,
        Holdable,
    }

    public static TypeArgumentRefusal? Slot(TypeArgumentClosing closing, IMistType argument, CloneDerivation clones)
    {
        return Slot(closing.Parameter, argument, closing.Site, closing.Subject, clones);
    }

    private static TypeArgumentRefusal? Slot(TypeParameter parameter, IMistType argument, ClosingSite site, MistType? subject, CloneDerivation clones)
    {
        if(parameter is { IsDependent: true, IsPack: false } || argument is LiftedType { Value: not TypePackValue })
        {
            return null;
        }

        return DemandOf(parameter, argument, site, subject, clones) switch
        {
            Demand.None => null,
            var demand when argument is TypeParameter offered => Open(parameter, offered, demand, clones),
            var demand => Closed(parameter, argument, demand, clones),
        };
    }

    public static TypeArgumentRefusal? Element(IMistType element, ElementPosition position, CloneDerivation clones)
    {
        if(element is SpreadType spread)
        {
            return Element(spread.Operand, position, clones);
        }

        if(position == ElementPosition.ArrayElement)
        {
            return null;
        }

        return OwnedTypes.IsOwnedValue(element, clones)
            ? new TypeArgumentRefusal(ProgramAnalysisDiagnostics.OwnedValueElement, [DiagnosticSnapshot.Type(element), new EnumValue(Describe(position))])
            : null;
    }

    public static IEnumerable<TypeArgumentRefusal> Expansion(IHasTypeParameters definition, TypeArgumentClosing closing, CloneDerivation clones)
    {
        return Expansion(definition, closing.Closing, closing.Site, closing.Subject, clones);
    }

    public static IEnumerable<TypeArgumentRefusal> Expansion(
        IHasTypeParameters definition, TypeSubstitution closing, ClosingSite site, MistType? subject, CloneDerivation clones)
    {
        return WalkExpansion(definition, TypeSubstitution.Empty, closing, site, subject, clones,
            new HashSet<IHasTypeParameters>(ReferenceEqualityComparer.Instance) { definition });
    }

    public static bool RefusesWithin(IMistType type, CloneDerivation clones)
    {
        return RefusesWithin(type, clones, new HashSet<IHasTypeParameters>(ReferenceEqualityComparer.Instance));
    }

    public static bool NeverOwned(TypeParameter parameter, CloneDerivation clones)
    {
        return parameter is not { DeclaringMethod: null, DeclaringType: AbstractType }
            && DemandOf(parameter, parameter, ClosingSite.Written, subject: null, clones) is Demand.Shared or Demand.SharedHoldable;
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
                SpreadType { Operand: ITupleType tuple } => tuple.ElementTypes,
                SpreadType { Operand: LiftedType { Value: TypePackValue spreadPack } } => spreadPack.Elements,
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

    private static bool RefusesWithin(IMistType type, CloneDerivation clones, HashSet<IHasTypeParameters> expanding)
    {
        if(type is ConstructedType constructed)
        {
            if(constructed.Definition is IHasTypeParameters generic && !IsArray(constructed.Definition))
            {
                if(OpenForm(generic) is { } open)
                {
                    if(expanding.Add(generic))
                    {
                        try
                        {
                            var closing = TypeSubstitution.ForReceiver(constructed);
                            var targets = generic is DeclaredType { SubstitutionApplications: { Count: > 0 } applications }
                                ? applications.Select(application => application.Type) : [open];
                            if(targets.Any(target => RefusesWithin(closing.Apply(target, interner: null), clones, expanding)))
                            {
                                return true;
                            }
                        }
                        finally
                        {
                            _ = expanding.Remove(generic);
                        }
                    }
                }
                else if(generic.TypeParametersList.Zip(constructed.TypeArguments).Any(pair => Elements(pair.First, pair.Second)
                    .Any(argument => Slot(pair.First, argument, ClosingSite.Written, null, clones) is not null)))
                {
                    return true;
                }
            }
        }

        if(type is IFunctionType function && Parts(function).Any(part => Element(part.Type, part.Position, clones) is not null))
        {
            return true;
        }

        return Children(type).Any(part => RefusesWithin(part, clones, expanding));
    }

    private static Demand DemandOf(TypeParameter parameter, IMistType argument, ClosingSite site, MistType? subject, CloneDerivation clones)
    {
        if(OwnedTypes.IsOwnedType(parameter, clones) || parameter.DeclaringMethod is { DeclaringType.Assembly.Kind: MistAssemblyKind.Ambient }
            || ResultTransfers.Projects(parameter))
        {
            return Demand.None;
        }

        if(parameter is { DeclaringMethod: null, DeclaringType: AbstractType }
            && ((site is ClosingSite.ImplementsList or ClosingSite.Conformance && subject is { } implementer && OwnedTypes.IsOwnedType(implementer, clones))
                || (site == ClosingSite.ConstraintBound && ReferenceEquals(argument, subject))))
        {
            return Demand.None;
        }

        if(parameter is { DeclaringMethod: null, Ordinal: 0, DeclaringType: { } declaring } && IsArray(declaring))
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

        return demand == Demand.Shared || OwnedTypes.IsProjectedCompanion(offered) ? null : NotHoldable(parameter, offered);
    }

    private static IEnumerable<TypeArgumentRefusal> WalkExpansion(
        IHasTypeParameters definition, TypeSubstitution arguments, TypeSubstitution closing, ClosingSite site, MistType? subject,
        CloneDerivation clones, HashSet<IHasTypeParameters> expanding)
    {
        if(definition is DeclaredType { SubstitutionApplications: { Count: > 0 } applications })
        {
            return applications.SelectMany(application => Walk(
                arguments.Apply(application.Type, interner: null), closing,
                application.IsTarget ? site : ClosingSite.Written, application.IsTarget ? subject : null, clones, expanding, walkChildren: false));
        }

        return OpenForm(definition) is { } open
            ? Walk(arguments.Apply(open, interner: null), closing, site, subject, clones, expanding)
            : [];
    }

    private static IEnumerable<TypeArgumentRefusal> Walk(
        IMistType open, TypeSubstitution closing, ClosingSite site, MistType? subject, CloneDerivation clones,
        HashSet<IHasTypeParameters> expanding, bool walkChildren = true)
    {
        if(!Mentions(open, closing) && open is not ConstructedType { Definition: DeclaredType { SubstitutionApplications.Count: > 0 } })
        {
            yield break;
        }

        if(open is FunctionType function)
        {
            foreach(var (part, position) in Parts(function).Where(part => Mentions(part.Type, closing)))
            {
                var closedParts = position == ElementPosition.FunctionParameter
                    ? ((IFunctionType)closing.Apply(new FunctionType([part], function.ReturnType), interner: null)).ParameterTypes
                    : [closing.Apply(part, interner: null)];

                foreach(var closedPart in closedParts)
                {
                    if(Element(closedPart, position, clones) is { } refusal)
                    {
                        yield return refusal;
                    }
                }
            }
        }

        if(open is ConstructedType constructed)
        {
            if(constructed.Definition is IHasTypeParameters generic && !IsArray(constructed.Definition))
            {
                if(OpenForm(generic) is not null)
                {
                    if(expanding.Add(generic))
                    {
                        try
                        {
                            foreach(var refusal in WalkExpansion(generic, TypeSubstitution.ForReceiver(constructed), closing, site, subject, clones, expanding))
                            {
                                yield return refusal;
                            }
                        }
                        finally
                        {
                            _ = expanding.Remove(generic);
                        }
                    }
                }
                else if(Reprojected(constructed, closing) is { Definition: IHasTypeParameters projected } reprojected)
                {
                    // The closing selected another projection, as Result<T> closed over a linear Token does: its parameters judge.
                    foreach(var (parameter, argument) in projected.TypeParametersList.Zip(reprojected.TypeArguments))
                    {
                        foreach(var closed in Elements(parameter, argument))
                        {
                            if(Slot(parameter, closed, site, subject, clones) is { } refusal)
                            {
                                yield return refusal;
                            }
                        }
                    }
                }
                else
                {
                    foreach(var (parameter, argument) in generic.TypeParametersList.Zip(constructed.TypeArguments))
                    {
                        if(!Mentions(argument, closing))
                        {
                            continue;
                        }

                        var fixedElements = Elements(parameter, argument).Where(element => !Mentions(element, closing)).ToHashSet(ReferenceEqualityComparer.Instance);
                        foreach(var closed in Elements(parameter, closing.Apply(argument, interner: null)))
                        {
                            if(!fixedElements.Contains(closed) && Slot(parameter, closed, site, subject, clones) is { } refusal)
                            {
                                yield return refusal;
                            }
                        }
                    }
                }
            }
        }

        var children = (walkChildren, open) switch
        {
            (true, _) => Children(open),
            (false, ConstructedType { Enclosing: { } enclosing }) => [enclosing],
            _ => [],
        };

        foreach(var part in children)
        {
            foreach(var nested in Walk(part, closing, ClosingSite.Written, null, clones, expanding))
            {
                yield return nested;
            }
        }
    }

    private static ConstructedType? Reprojected(ConstructedType open, TypeSubstitution closing)
    {
        return open.Definition is ClassType { ProjectionSource: not null }
            && closing.Apply(open, interner: null) is ConstructedType closed
            && !ReferenceEquals(closed.Definition, open.Definition)
                ? closed
                : null;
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
        if(type is TypeParameter parameter && !found.Contains(parameter))
        {
            found.Add(parameter);
        }

        foreach(var part in Children(type))
        {
            Collect(part, found);
        }
    }

    private static bool Mentions(IMistType type, TypeSubstitution closing)
    {
        return type switch
        {
            PackElementType element => closing.Bindings.ContainsKey(element.Pack),
            TypeParameter parameter => closing.Bindings.ContainsKey(parameter),
            _ => Children(type).Any(part => Mentions(part, closing)),
        };
    }

    private static IEnumerable<IMistType> Children(IMistType type)
    {
        return type switch
        {
            RefinedType refined => [refined.BaseType],
            UnionType union => union.Constituents,
            INamedTupleType named => [named.Underlying],
            ITupleType tuple => tuple.ElementTypes,
            IFunctionType function => function.ParameterTypes.Append(function.ReturnType),
            SpreadType spread => [spread.Operand],
            LiftedType { Value: TypePackValue pack } => pack.Elements,
            ConstructedType { Enclosing: { } enclosing } constructed => constructed.TypeArguments.Prepend(enclosing),
            ConstructedType constructed => constructed.TypeArguments,
            _ => [],
        };
    }

    private static bool IsValueTaskResult(TypeParameter parameter)
    {
        return parameter.DeclaringMethod is null
            && parameter.DeclaringType is ConcreteType { Modifiers.IsIntrinsic: true } definition
            && definition.FullyQualifiedName == WellKnownTypes.ValueTaskGeneric.FullyQualifiedName;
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