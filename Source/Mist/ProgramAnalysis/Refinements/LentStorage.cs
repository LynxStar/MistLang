using System.Collections.Immutable;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Refinements;

/// <summary>
/// A writable reference hands its holder to writes of the reference's own type, and a holder's declared type governs
/// every write to it (flow-sensitive-refinement-inference Requirements 2.4.1 and 3.6). The holder therefore keeps its
/// refinement only when everything the reference's type admits already satisfies it. A reference nothing can write
/// through owes nothing, and neither does a slot borrow, whose own rule demands the holder's exact type. A bound that
/// names a variable states nothing until the variable has a value, and a call gives a callee's names the values passed
/// (Requirements 1.2 and 6.2), so there the two types are compared by <see cref="RefinementAnalyzer"/> over the facts.
/// </summary>
internal static class LentStorage
{
    public static IEnumerable<(Expression Lent, IMistType Reference)> Of(object node)
    {
        return node switch
        {
            InvocationExpression call => Arguments(call.Arguments, call.Parameters, call.ParameterTypes),
            NewExpression creation => Arguments(creation.Arguments, creation.Constructor?.ParametersList, creation.ParameterTypes),
            Constructor { ChainedConstructor: { } chained } chaining => Arguments(chaining.ChainArgumentsList, chained.ParametersList, chaining.ChainParameterTypes),
            LocalDeclarationStatement { Local: { IsRef: true, IsReadonly: false } local, Initializer: { } initializer } => [(initializer, local.Type)],
            RefRebindStatement { Local: { IsReadonly: false } local } rebind => [(rebind.Source, local.Type)],
            _ => [],
        };
    }

    public static bool LendsReturns(object? member)
    {
        return member switch
        {
            Method method => method.Modifiers,
            Property property => property.Modifiers,
            Indexer indexer => indexer.Modifiers,
            _ => default,
        } is { IsRef: true, ReturnsReadonlyRef: false };
    }

    public static IMistType Holder(Expression lent)
    {
        return SlotBorrowArguments.DeclaredType(SlotBorrowArguments.Location(lent));
    }

    public static bool IsCall(object node)
    {
        return node is InvocationExpression or NewExpression or Constructor;
    }

    public static bool ReadsCall(IMistType holder, IMistType reference)
    {
        return Requirement.Refined(holder) is RefinedType kept && !Comparability.IsRefused(kept) && (Bounds(holder).Length > 0 || Bounds(reference).Length > 0);
    }

    public static ImmutableArray<SymbolicBound> Bounds(IMistType type)
    {
        return (RealRequirement.KindOf(type) is null ? Requirement.OfType(type) : Requirement.OfReal(type))?.Bounds ?? [];
    }

    public static bool Keeps(IMistType holder, IMistType reference)
    {
        if(Requirement.Refined(holder) is not RefinedType kept || Comparability.IsRefused(kept) || Assignability.Identical(holder, reference))
        {
            return true;
        }

        if(RealRequirement.KindOf(holder) is not null)
        {
            return RealRequirement.OfType(holder) is { } real && RealRequirement.OfType(reference) is { } writes && writes.IsSubsetOf(real);
        }

        var written = Requirement.Refined(reference) is null ? Admitted.Everything : Requirement.OfType(reference)?.Values;
        return Requirement.OfType(holder) is { Bounds.Length: 0 } required && written is not null && written.IsSubsetOf(required.Values);
    }

    private static IEnumerable<(Expression Lent, IMistType Reference)> Arguments(
        IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, IReadOnlyList<IMistType>? parameterTypes)
    {
        for(var i = 0; parameters is not null && parameterTypes is not null && i < arguments.Count; i++)
        {
            var slot = ValuePack.SlotOf(parameters, arguments.Count, i);
            if(slot >= 0 && slot < parameters.Count && slot < parameterTypes.Count
                && parameters[slot].Modifier.Direction is ByRefDirection.Ref or ByRefDirection.Out && !SlotBorrowArguments.IsSlotBorrow(parameters[slot]))
            {
                yield return (arguments[i], parameterTypes[slot]);
            }
        }
    }
}