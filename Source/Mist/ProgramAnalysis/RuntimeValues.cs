using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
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
            || tested.TypeArguments.Count != declared.TypeParametersList.Count || !tested.TypeArguments.Any(argument => argument is CapturedValue or RefinementArgument or LiftedType))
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
            else if(slot.IsDependent && argument is LiftedType literal && !TypeIdentity.Same(supplied, argument))
            {
                var bound = literal.Value switch
                {
                    bool flag => flag ? 1 : 0,
                    char character => character,
                    _ => IntegralConstant.Of(literal.Value),
                };
                if(bound is not { } number)
                {
                    return null;
                }

                var exact = (System.Numerics.BigInteger)number;
                tests.Add(new(slot, [new(exact, exact)]));
            }
            else if(!TypeIdentity.Same(supplied, argument))
            {
                return null;
            }
        }

        return tests.Count > 0 ? tests : null;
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