using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed record Obligation(Expression Value, IMistType Type, SubstructuralDiscipline Discipline, string Parameter, string Member);

/// <summary>
/// The decisions of ownership-v3 Requirement 11 beyond the move itself (<see cref="ForeignMembers.Taken"/>). Mist
/// proves nothing about .NET code, so: a linear or relevant value is never moved there, since .NET would never drop
/// it; no .NET member runs on an owned value, its formatting included, since lending proves nothing to .NET; a .NET
/// result of an owned value type is unproven unless it is a task .NET creates per call; and a Mist member .NET calls
/// back may not take a tier .NET cannot give. Each decision reads types and declarations only.
/// </summary>
internal static class ClrBoundary
{
    public static bool Obligation(IMistType argument)
    {
        return OwnedTypes.DisciplineOf(argument) is SubstructuralDiscipline.Linear or SubstructuralDiscipline.Relevant;
    }

    public static bool ReceiverRefused(object? member, IMistType receiver, CloneDerivation clones)
    {
        return member is not null && OwnedTypes.IsOwnedValue(receiver, clones) && ForeignMembers.Is(member) && !ForeignMembers.SuppliesContract(member as Method);
    }

    public static bool FormatRefused(IMistType hole, bool interpolated, CloneDerivation clones, ThisTiers tiers, TypeInterner interner)
    {
        var formatted = OwnedTypes.Unwrapped(hole);

        if(!OwnedTypes.IsOwnedValue(formatted, clones))
        {
            return false;
        }

        if(formatted is ITupleType || (formatted is UnionType && OptionalUnion.InnerType(formatted) is null))
        {
            return true;
        }

        if(OptionalUnion.InnerType(formatted) is { } inner)
        {
            return FormatRefused(inner, interpolated, clones, tiers, interner);
        }

        return Formatter(formatted, interpolated, interner) is not { } formatter || ForeignMembers.Is(formatter) || tiers.Required(formatter) >= ThisTier.Borrowed;
    }

    public static (Method Formatter, IMistType Owner)? MistFormatter(IMistType hole, bool interpolated, CloneDerivation clones, TypeInterner interner)
    {
        var formatted = OwnedTypes.Unwrapped(hole);

        if(OptionalUnion.InnerType(formatted) is { } inner && formatted is UnionType)
        {
            return MistFormatter(inner, interpolated, clones, interner);
        }

        return OwnedTypes.IsOwnedValue(formatted, clones) && formatted is not (ITupleType or UnionType)
            && Formatter(formatted, interpolated, interner) is { } formatter && !ForeignMembers.Is(formatter)
            ? (formatter, formatted)
            : null;
    }

    public static Method? Formatter(IMistType formatted, bool interpolated, TypeInterner interner)
    {
        if(interpolated && ClrCallbacks.Implements(formatted, "System.ISpanFormattable"))
        {
            return ClrCallbacks.Answering(formatted, "TryFormat", 4);
        }

        if(interpolated && ClrCallbacks.Implements(formatted, "System.IFormattable"))
        {
            return ClrCallbacks.Answering(formatted, "ToString", 2);
        }

        return ClrCallbacks.Answering(formatted, "ToString", 0) is { DeclaringType: ConcreteType declaring } plain
            && NativeSlotFills.Of(declaring, interner).Any(fill => ReferenceEquals(fill.Filler.Member, plain))
            ? plain
            : null;
    }

    public static bool ResultRefused(object? member, IMistType result, CloneDerivation clones)
    {
        return ForeignMembers.Is(member) && !(member is Method method && TaskResult.IsDrop(method))
            && ((OwnedTypes.IsOwnedValue(result, clones) && !ForeignMembers.ReturnsFreshTask(member, result, clones))
                || (member is Method { TypeParametersList.Count: > 0 } && OwnedTypeArguments.RefusesWithin(result, clones)));
    }

    public static bool RefusedResult(Expression value, CloneDerivation clones)
    {
        object? member = OwnershipAnalyzer.Unwrapped(value) switch
        {
            InvocationExpression call => call.Method,
            NewExpression creation => creation.Constructor,
            CastExpression cast => cast.Operator,
            ImplicitConversionExpression conversion => conversion.Operator,
            MemberAccessExpression { Member: PropertyResult found } => found.Property,
            MemberAccessExpression { Member: FieldResult found } => found.Field,
            IndexExpression index => index.Indexer,
            _ => null,
        };

        return member is not null && ResultRefused(member, OwnershipAnalyzer.Unwrapped(value).Type, clones);
    }

    public static bool RefusedElement(ForEachStatement loop, CloneDerivation clones)
    {
        return loop is { GetEnumerator: { } enumerator, Current: { } current } && ForeignMembers.Is(enumerator)
            && !OwnedTypeArguments.RefusesWithin(loop.Collection.Type, clones) && ResultRefused(current, loop.Variable.Type, clones);
    }

    public static bool OwnsResult(object? member, IMistType result, CloneDerivation clones)
    {
        return ForeignMembers.Is(member) && OwnedTypes.IsOwnedValue(result, clones) && ForeignMembers.ReturnsFreshTask(member, result, clones);
    }

    public static string? CallbackFault(Method filler, IMistType? owner, CloneDerivation clones, ThisTiers tiers)
    {
        var receiver = owner is not null && !filler.Modifiers.IsStatic && OwnedTypes.IsOwnedValue(owner, clones);

        if(receiver && tiers.Required(filler) == ThisTier.Owned)
        {
            return "it takes 'this' owned, and .NET keeps the object it calls it on";
        }

        var owned = filler.ParametersList.Where(parameter => OwnedTypes.IsOwnedValue(parameter.Type, clones)).ToList();

        if(owned.Find(parameter => parameter.Modifier is { Ownership: OwnershipKind.Owned } or { IsRef: true, Ownership: OwnershipKind.Borrowed }) is { } taken)
        {
            return $"parameter '{taken.Name}' takes an owned value {(taken.Modifier.IsRef ? "'borrowed ref'" : "'owned'")}, and .NET passes only values it keeps";
        }

        var positions = owned.Count + (receiver ? 1 : 0);
        var borrowed = owned.Find(parameter => parameter.Modifier.Ownership == OwnershipKind.Borrowed);
        var borrowedThis = receiver && tiers.Required(filler) == ThisTier.Borrowed;

        if(positions > 1 && (borrowed is not null || borrowedThis))
        {
            var lent = borrowed is not null ? $"parameter '{borrowed.Name}'" : "'this'";
            return $"{lent} is borrowed beside another owned value, and .NET may pass one object in both places";
        }

        return null;
    }

    public static IEnumerable<Obligation> Obligations(IEnumerable<object> nodes, CloneDerivation clones)
    {
        foreach(var node in nodes)
        {
            foreach(var pair in CallArguments.Of(node, clones) ?? [])
            {
                foreach(var owed in pair.Taken != pair.Parameter.Modifier && !pair.Converted ? Owed(pair.Argument) : [])
                {
                    var callee = CallArguments.Callee(node)?.Name ?? Name((node as IndexExpression)?.Indexer);
                    yield return new Obligation(owed, Source(owed).Type, Discipline(owed), pair.Parameter.Name, callee);
                }
            }

            var (stored, setter) = node switch
            {
                AssignmentExpression { Target: var target, Value: var value } when ForeignMembers.Setter(target) is { } written => (value, written),
                ObjectInitializerAssignment { IsTargetFailed: false, Add: null, Member: PropertyResult { Property: var property } } entry
                    when ForeignMembers.Is(property) => (entry.Value, property),
                _ => (null, null),
            };

            foreach(var owed in stored is null ? [] : Owed(stored).Where(leaf => OwnedTypes.IsOwnedValue(Source(leaf).Type, clones)))
            {
                yield return new Obligation(owed, Source(owed).Type, Discipline(owed), "value", Name(setter));
            }
        }
    }

    public static IEnumerable<Obligation> ChainObligations(Constructor constructor, CloneDerivation clones)
    {
        if(constructor.ChainedConstructor is not { } chained || !ForeignMembers.Is(chained))
        {
            yield break;
        }

        for(var i = 0; i < constructor.ChainArgumentsList.Count; i++)
        {
            var argument = constructor.ChainArgumentsList[i];

            if(CallArguments.ParameterAt(chained.ParametersList, i) is not { } parameter || ForeignMembers.Taken(parameter, chained, argument, clones) == parameter.Modifier)
            {
                continue;
            }

            foreach(var owed in Owed(argument))
            {
                yield return new Obligation(owed, Source(owed).Type, Discipline(owed), parameter.Name, chained.Name);
            }
        }
    }

    private static IEnumerable<Expression> Owed(Expression value)
    {
        return Obligation(Source(value).Type) ? [value] : OwnershipAnalyzer.Selected(value).Where(leaf => Obligation(Source(leaf).Type));
    }

    private static SubstructuralDiscipline Discipline(Expression value)
    {
        return OwnedTypes.DisciplineOf(Source(value).Type);
    }

    private static string Name(object? member)
    {
        return member switch
        {
            Property property => property.Name,
            Indexer => "this[]",
            _ => "a .NET member",
        };
    }

    private static Expression Source(Expression value)
    {
        return value is ImplicitConversionExpression { Operator: null } conversion ? Source(conversion.Operand) : value;
    }
}