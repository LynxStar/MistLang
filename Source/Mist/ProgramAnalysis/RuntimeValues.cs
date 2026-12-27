using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal static class RuntimeValues
{
    public static bool NamesType(Expression expression)
    {
        return expression is TypeReferenceExpression { ReferencedType: not TypeParameter { IsDependent: true } }
            or MemberAccessExpression { Member: TypeResult { Type: not TypeParameter { IsDependent: true }, Slot: null } };
    }

    public static IEnumerable<AbstractType> ForwardedContracts(IEnumerable<ConcreteType> declarations)
    {
        var contracts = declarations.SelectMany(owner => MemberInheritance.Contracts(owner).OfType<ConstructedType>()
            .Where(contract => contract.Definition is AbstractType { IsSupplied: false })
            .Select(contract => (Owner: owner, Contract: contract)));
        foreach(var group in contracts.GroupBy(pair => (AbstractType)pair.Contract.Definition))
        {
            var slots = group.Key.TypeParametersList.Where(slot => slot.IsDependent && !slot.IsPack).ToArray();
            if(slots.Length > 0 && group.All(pair => pair.Owner is ClassType && slots.All(slot =>
                pair.Contract.TypeArguments.ElementAtOrDefault(slot.Ordinal) is TypeParameter { IsDependent: true })))
            {
                yield return group.Key;
            }
        }
    }

    public static int? OperatorCarrier(Method method, TypeParameter slot)
    {
        foreach(var (index, parameter) in method.ParametersList.Index())
        {
            if(Requirement.Unrefined(parameter.Type) is ConstructedType owner && owner.Definition == slot.DeclaringType
                && owner.TypeArguments.ElementAtOrDefault(slot.Ordinal) == slot)
            {
                return index;
            }
        }

        return null;
    }

    public static IMistType? ClosingArgument(IMistType? written, TypeParameter slot)
    {
        var source = written is ConstructedType construction ? construction.TypeArguments[slot.Ordinal] : slot;
        // Requirement 10.4 admits a refinement-only static call only when the member cannot observe this argument.
        return source is RefinementArgument ? null : source;
    }

    public static IReadOnlyList<SlotTest>? Tests(IMistType subject, IMistType target, SlotRefinements? refinements)
    {
        if(Requirement.Unrefined(subject) is not ConstructedType input || target is not ConstructedType { Definition: ConcreteType declared } tested
            || input.Definition != declared || input.TypeArguments.Count != declared.TypeParametersList.Count
            || tested.TypeArguments.Count != declared.TypeParametersList.Count
            || !tested.TypeArguments.Any(argument => argument is CapturedValue or RefinementArgument || (declared is ClassType { IsSupplied: false } && argument is LiftedType)))
        {
            return null;
        }

        var tests = new List<SlotTest>();
        foreach(var slot in declared.TypeParametersList)
        {
            var argument = tested.TypeArguments[slot.Ordinal];
            var supplied = input.TypeArguments[slot.Ordinal];
            if(slot.IsDependent && argument is CapturedValue or RefinementArgument)
            {
                if(refinements?.Of(argument, slot) is not { } values)
                {
                    return null;
                }

                tests.Add(new(slot, [.. values.Intervals.Select(range => new SlotInterval(range.Low, range.High))]));
            }
            else if(declared is ClassType { IsSupplied: false } && slot.IsDependent && !slot.IsPack
                && argument is LiftedType literal && SlotReads.Constant(literal) is { } single)
            {
                tests.Add(new(slot, [new SlotInterval(single, single)]));
            }
            else if(!TypeIdentity.Same(supplied, argument))
            {
                return null;
            }
        }

        return tests;
    }

    public static IMistType? RuntimeDomain(IMistType argument, TypeParameter? slot = null)
    {
        var domain = argument switch
        {
            CapturedValue capture => capture.Domain,
            UnknownValueType unknown => unknown.Domain,
            ParameterValue parameter => parameter.Domain,
            UnknownType when slot is { IsDependent: true, IsPack: false } => slot.Domain,
            _ => null,
        };
        return domain is null ? null : ConversionRelation.Unrefined(domain);
    }

    public static IMistType? Domain(TypeParameter slot)
    {
        return slot.Domain is null ? null : ConversionRelation.Unrefined(slot.Domain);
    }

    public static IEnumerable<TypeParameter> Parameters(Method method, TypeSubstitution closing)
    {
        return Required(method.TypeParametersList, closing);
    }

    public static IEnumerable<TypeParameter> OwnerParameters(Method method, TypeSubstitution closing)
    {
        return (method.Modifiers.IsStatic || method is Constructor) && method.DeclaringType is ConcreteType { IsSupplied: false } owner
            ? Required(owner.TypeParametersList, closing) : [];
    }

    public static IMistType Argument(ConcreteType owner, TypeParameter slot)
    {
        if(slot.DeclaringType == owner)
        {
            return slot;
        }

        var open = new ConstructedType(owner, owner.TypeParametersList);
        return MemberInheritance.DeclaringReceiver(open, slot.DeclaringType as MemberType) is ConstructedType inherited
            ? inherited.TypeArguments[slot.Ordinal] : slot;
    }

    public static IEnumerable<TypeParameter> StoredSlots(ConcreteType declaration, ConstructedType construction)
    {
        return Required(declaration.TypeParametersList, TypeSubstitution.ForReceiver(construction));
    }

    private static IEnumerable<TypeParameter> Required(IEnumerable<TypeParameter> parameters, TypeSubstitution closing)
    {
        return parameters.Where(slot => slot.IsDependent && !slot.IsPack && RuntimeDomain(closing.Apply(slot, null), slot) is not null);
    }

    public static (bool Length, LiftedType? Literal) Carrier(IMistType owner, TypeParameter slot)
    {
        if(Requirement.Unrefined(owner) is not ConstructedType construction)
        {
            return default;
        }

        if(slot.Ordinal == 1 && Lengths.IsIndexable(construction.Definition))
        {
            return (true, null);
        }

        var literal = construction.Definition == slot.DeclaringType ? construction.TypeArguments.ElementAtOrDefault(slot.Ordinal) as LiftedType : null;
        return (false, literal);
    }
}