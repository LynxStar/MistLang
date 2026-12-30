using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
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
            if(slots.Length > 0 && group.All(pair => slots.All(slot =>
                pair.Contract.TypeArguments.ElementAtOrDefault(slot.Ordinal) is TypeParameter { IsDependent: true })))
            {
                yield return group.Key;
            }
        }
    }

    public static LiftedType? FixedArgument(CapturedValue captured, Func<ConstructedType, ConstructedType?> resolve)
    {
        if(captured.Capture.Initializer is MemberAccessExpression { Receiver.Type: ConstructedType { Definition: AbstractType } receiver }
            && Flow.FlowContent.CarrierSlot(captured.Capture) is { } slot && resolve(receiver) is { } exact)
        {
            return exact.TypeArguments[slot.Ordinal] as LiftedType;
        }

        return null;
    }

    public static ConstructedType? FixedContract(ConstructedType target, IEnumerable<ConstructedType> candidates, SlotRefinements refinements)
    {
        if(target.Definition is not AbstractType contract || !target.TypeArguments.Any(argument => argument is UnknownValueType or UnknownType))
        {
            return null;
        }

        bool fits(ConstructedType candidate)
        {
            foreach(var slot in contract.TypeParametersList)
            {
                var held = candidate.TypeArguments[slot.Ordinal];
                var requested = target.TypeArguments[slot.Ordinal];
                if(TypeIdentity.Same(held, requested))
                {
                    continue;
                }

                if(!slot.IsDependent || held is not LiftedType literal || SlotReads.Constant(literal) is not { } value
                    || (requested is RefinementArgument or CapturedValue ? refinements.Of(requested, slot)?.Contains(value) != true
                        : requested is not (UnknownType or UnknownValueType)))
                {
                    return false;
                }
            }

            return true;
        }

        var fixedClosings = candidates.Where(candidate => candidate.Definition == contract).ToArray();
        return fixedClosings.All(type => type.TypeArguments.All(argument => argument is not TypeParameter))
            && fixedClosings.Where(fits).Distinct(Defaultability.ClosingComparer).Take(2).ToArray() is [ConstructedType only] ? only : null;
    }

    public static int? OperatorCarrier(Method method, IMistType receiver, TypeParameter slot)
    {
        foreach(var (index, parameter) in method.ParametersList.Index())
        {
            if(Requirement.Unrefined(parameter.Type) is ConstructedType owner &&
                ((owner.Definition == slot.DeclaringType && owner.TypeArguments.ElementAtOrDefault(slot.Ordinal) == slot)
                || (receiver is ConstructedType closed && owner.Definition == closed.Definition
                    && Witnesses(closed).Any(pair => pair.Slot == slot))))
            {
                return index;
            }
        }

        return null;
    }

    private static IEnumerable<(TypeParameter Slot, IMistType Argument)> Witnesses(IMistType? type)
    {
        if(type is not ConstructedType { Definition: ConcreteType { IsSupplied: false } owner } construction)
        {
            yield break;
        }

        var closing = TypeSubstitution.ForReceiver(construction);
        foreach(var slot in Enclosing(owner))
        {
            var argument = closing.Apply(slot, null);
            if(slot.IsDependent && !slot.IsPack)
            {
                yield return (slot, argument);
            }
            else if(!slot.IsDependent)
            {
                foreach(var nested in Witnesses(argument))
                {
                    yield return nested;
                }
            }
        }
    }

    public static IMistType CallArgument(Method method, IReadOnlyList<IMistType> written, TypeParameter slot)
    {
        return method.TypeParametersList.Contains(slot) ? written[slot.Ordinal]
            : written.SelectMany(Witnesses).FirstOrDefault(pair => pair.Slot == slot).Argument ?? slot;
    }

    public static IReadOnlyList<SlotTest>? PatternTests(IMistType carrier, IMistType target, IMistType written, SlotRefinements? refinements)
    {
        return Tests(carrier, target, refinements)
            ?? (TypeParameterOccurrences.In(written).Count > 0 || target is ConstructedType { Enclosing: not null }
                ? [.. WitnessTests(target, written)] : null);
    }

    public static IEnumerable<SlotTest> WitnessTests(IMistType target, IMistType written)
    {
        foreach(var (slot, argument) in Witnesses(target))
        {
            if(argument is LiftedType literal && SlotReads.Constant(literal) is { } number)
            {
                yield return new(slot, [new SlotInterval(number, number)]);
            }
            else if(argument is UnknownValueType && Witnesses(written).All(pair => pair.Slot != slot))
            {
                yield return new(slot, []) { Witness = slot };
            }
        }
    }

    public static IMistType? ClosingArgument(IMistType? written, TypeParameter slot)
    {
        var source = Witnesses(written).FirstOrDefault(pair => pair.Slot == slot).Argument
            ?? (written is null ? slot : TypeSubstitution.ForReceiver(
            MemberInheritance.StaticReceiver(Ancestry.Unwrap(written), slot.DeclaringType as MemberType) as ConstructedType
            ?? written as ConstructedType).Apply(slot, null));
        // Runtime-dependent-values Requirement 10.4 admits a static call through a refinement only when the member cannot observe this argument.
        return source is RefinementArgument ? null : source;
    }

    public static IReadOnlyList<SlotTest>? Tests(IMistType subject, IMistType target, SlotRefinements? refinements, IMistType? written = null)
    {
        var held = Requirement.Unrefined(subject);
        var asked = Requirement.Unrefined(target);
        if(held is ITupleType parts && asked is ITupleType tuple && parts.ElementTypes.Count == tuple.ElementTypes.Count)
        {
            var checks = new List<SlotTest>();
            foreach(var (index, element) in tuple.ElementTypes.Index())
            {
                var part = parts.ElementTypes[index];
                if(Tests(part, element, refinements) is { } nested)
                {
                    checks.AddRange(nested.Select(test => test with { Path = [index, .. test.Path] }));
                }
                else if(!TypeIdentity.Same(part, element))
                {
                    return null;
                }
            }

            return checks.Count > 0 ? checks : null;
        }

        if(asked is not ConstructedType { Definition: MemberType declared } tested
            || tested.TypeArguments.Count != declared.TypeParametersList.Count
            || !tested.TypeArguments.Any(argument => argument is CapturedValue or RefinementArgument or LiftedType))
        {
            return null;
        }

        var input = held as ConstructedType;
        if(input?.Definition != declared && declared is ConcreteType && held is ConstructedType { Definition: ConcreteType })
        {
            input = MemberInheritance.DeclaringReceiver(held, declared) as ConstructedType;
        }

        if(input?.Definition != declared || input.TypeArguments.Count != declared.TypeParametersList.Count)
        {
            return null;
        }

        var source = written is ConstructedType original && original.Definition == declared ? original : null;
        var tests = new List<SlotTest>();
        var proved = false;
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

                if(source is not null && refinements.Of(source.TypeArguments[slot.Ordinal], slot) is { } known && known.And(values).Equals(known))
                {
                    proved = true;
                    continue;
                }

                tests.Add(new(slot, [.. values.Intervals.Select(range => new SlotInterval(range.Low, range.High))]));
            }
            else if(slot.IsDependent && argument is UnknownType or UnknownValueType)
            {
                continue;
            }
            else if((declared is ConcreteType || supplied is UnknownValueType) && slot.IsDependent && !slot.IsPack && argument is LiftedType literal
                && !TypeIdentity.Same(supplied, argument) && SlotReads.Constant(literal) is { } single)
            {
                tests.Add(new(slot, [new SlotInterval(single, single)]));
            }
            else if(!TypeIdentity.Same(supplied, argument))
            {
                return null;
            }
        }

        return proved || tests.Count > 0 ? tests : null;
    }

    public static ConstructedType? BoxedClosing(IMistType subject, IMistType target)
    {
        if(Requirement.Unrefined(subject) is not UnknownType
            || Requirement.Unrefined(target) is not ConstructedType { Definition: ConcreteType { IsSupplied: false } owner } asked
            || !owner.TypeParametersList.Exists(slot => slot is { IsDependent: true, IsPack: false }))
        {
            return null;
        }

        var arguments = owner.TypeParametersList.Select(slot => slot is { IsDependent: true, IsPack: false }
            ? new UnknownValueType(Domain(slot)!) : asked.TypeArguments[slot.Ordinal]);
        return new ConstructedType(owner, [.. arguments], asked.Enclosing);
    }

    public static bool CanHold(IMistType candidate, IMistType target)
    {
        if(candidate is not ConstructedType { Definition: ConcreteType owner } stored
            || target is not ConstructedType asked || owner != asked.Definition
            || stored.TypeArguments.Count != owner.TypeParametersList.Count || asked.TypeArguments.Count != stored.TypeArguments.Count
            || !Defaultability.ClosingComparer.Equals(stored.Enclosing, asked.Enclosing))
        {
            return false;
        }

        return owner.TypeParametersList.TrueForAll(slot =>
        {
            var held = stored.TypeArguments[slot.Ordinal];
            var wanted = asked.TypeArguments[slot.Ordinal];
            return (slot is { IsDependent: true, IsPack: false } && (held is not LiftedType || wanted is not LiftedType))
                || TypeIdentity.Same(held, wanted);
        });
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
            ? Required(Enclosing(owner), closing) : [];
    }

    public static IMistType Argument(ConcreteType owner, TypeParameter slot)
    {
        if(slot.DeclaringType is AbstractType contract)
        {
            var reached = QualifiedAnswers.Reached(owner).Where(link => link.Abstract == contract)
                .Select(link => link.Substitution.Apply(slot, null)).Distinct().ToArray();
            return reached is [var only] ? only : slot;
        }

        var open = new ConstructedType(owner, owner.TypeParametersList);
        return MemberInheritance.StaticReceiver(open, slot.DeclaringType as MemberType) is ConstructedType inherited
            ? inherited.TypeArguments.ElementAtOrDefault(slot.Ordinal) ?? slot : slot;
    }

    private static IEnumerable<TypeParameter> Enclosing(MemberType declaration)
    {
        for(var current = declaration; current is not null; current = current.DeclaringType as MemberType)
        {
            foreach(var slot in current.TypeParametersList)
            {
                yield return slot;
            }
        }
    }

    public static IEnumerable<TypeParameter> StoredSlots(MemberType declaration, ConstructedType construction)
    {
        return Required(Enclosing(declaration), TypeSubstitution.ForReceiver(construction));
    }

    private static IEnumerable<TypeParameter> Required(IEnumerable<TypeParameter> parameters, TypeSubstitution closing)
    {
        foreach(var slot in parameters)
        {
            var argument = closing.Apply(slot, null);
            if(slot.IsDependent && !slot.IsPack && RuntimeDomain(argument, slot) is not null)
            {
                yield return slot;
            }
            else if(!slot.IsDependent && slot.DeclaringType is not (StructType or ConcreteType { IsSupplied: true }))
            {
                foreach(var (nested, value) in Witnesses(argument))
                {
                    if(RuntimeDomain(value, nested) is not null)
                    {
                        yield return nested;
                    }
                }
            }
        }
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