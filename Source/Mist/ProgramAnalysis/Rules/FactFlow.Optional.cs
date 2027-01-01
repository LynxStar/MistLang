using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Facts;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

internal sealed partial class FactFlow
{
    private sealed record Presence(LocalVariable Local);

    private static readonly IntegralSet Present = new([new(1, 1)]);
    private static readonly IntegralSet Absent = new([new(0, 0)]);
    private static readonly IntegralSet Optional = new([new(0, 1)]);

    public static bool MayBeVoid(Expression expression, FactState? state = null)
    {
        state ??= Nothing;
        return !ProvesPresent(state, PresenceOf(state, expression));
    }

    private static Term? PresenceOf(FactState state, Expression expression, IReadOnlySet<object>? unseenFills = null)
    {
        if(expression is ImplicitConversionExpression { Operator: null } conversion)
        {
            return PresenceOf(state, conversion.Operand, unseenFills);
        }

        if(expression is VoidLiteralExpression || OptionalUnion.IsVoid(expression.Type))
        {
            return new Term(0);
        }

        if(!OptionalUnion.ContainsVoid(expression.Type))
        {
            return new Term(1);
        }

        if(expression is not LocalReferenceExpression read || state.Bindings.Get(new Presence(read.Local)) is not { } known)
        {
            return null;
        }

        return unseenFills?.Contains(read.Local) == true && !state.Intervals(known).Equals(Present) ? null : new Term(known);
    }

    private FactState StorePresence(FactState state, object? target, Expression? value, bool throughAlias = true, FactState? before = null)
    {
        var presence = value is null ? null : PresenceOf(before ?? state, value, holders.UnseenOptionalFills);
        return StoreKnownPresence(state, target, presence, throughAlias, before ?? state);
    }

    private FactState StoreKnownPresence(FactState state, object? target, Term? presence, bool throughAlias, FactState before)
    {
        if(target is not LocalVariable local || !OptionalUnion.ContainsVoid(local.Type))
        {
            return state;
        }

        foreach(var storage in throughAlias ? holders.SameStorage(local).OfType<LocalVariable>() : [local])
        {
            if(holders.UnseenOptional.Contains(storage))
            {
                continue;
            }

            // An unseen fill can invalidate absence, but a later clearing store must still be visible to the capture analysis.
            var stable = !holders.UnseenOptionalFills.Contains(storage) || ProvesPresent(before, presence);
            state = SetPresence(state, storage, stable ? presence : null);
        }

        return state;
    }

    // A lifted update uses the presence of the storage read before the right operand can change it.
    private static bool UsesLiftedUpdate(CompoundAssignmentExpression compound)
    {
        var write = SourceWrite.Of(compound);
        return write.OldRead is LocalReferenceExpression { IsNarrowed: true } read
            && OptionalUnion.ContainsVoid(write.Target.Type)
            && Requirement.Unrefined(read.Type) is StructType or ConstructedType { Definition: StructType }
            && Requirement.Unrefined(compound.ResultType) is StructType or ConstructedType { Definition: StructType };
    }

    private FactState RememberCompoundPresence(FactState state, CompoundAssignmentExpression compound)
    {
        return UsesLiftedUpdate(compound)
            && PresenceOf(state, SourceWrite.Of(compound).Target, holders.UnseenOptionalFills) is { Variables: [var presence] }
            ? state with { Bindings = state.Bindings.Set(compound, presence) }
            : state;
    }

    private Term? CompoundPresence(FactState state, CompoundAssignmentExpression compound)
    {
        if(!UsesLiftedUpdate(compound))
        {
            return PresenceOf(state, flowGraphs.Compounds.LongForm(compound).Value, holders.UnseenOptionalFills);
        }

        var left = state.Bindings.Get(compound) is { } input ? new Term(input) : null;
        var right = PresenceOf(state, SourceWrite.Of(compound).Operand, holders.UnseenOptionalFills);
        if(ProvesPresent(state, right) || ProvesPresence(state, left, Absent))
        {
            return left;
        }

        return ProvesPresent(state, left) || ProvesPresence(state, right, Absent) ? right : null;
    }

    private FactState SetPresence(FactState state, LocalVariable local, Term? presence)
    {
        var key = new Presence(local);
        var value = flowGraphs.FactValues.Create(local.Type, local.Name, local.DeclarationNode!);
        var bag = state.Bag.Add(Fact.In(value, Optional));
        if(presence is not null)
        {
            bag = bag.Add(new Fact(new Term(value).Subtract(presence), Relation.Equal));
        }

        return state with { Bindings = state.Bindings.Set(key, value), Bag = bag };
    }

    private FactState AssumePresence(FactState state, Expression operand, bool present)
    {
        if(operand is LocalReferenceExpression { Local: var local } && OptionalUnion.ContainsVoid(local.Type))
        {
            if(holders.UnseenOptional.Contains(local) || (!present && holders.UnseenOptionalFills.Contains(local) && !ProvesPresent(state, local)))
            {
                return state;
            }

            return state.Bindings.Get(new Presence(local)) is { } known
                ? state with { Bag = state.Bag.Add(Fact.In(known, present ? Present : Absent)) }
                : SetPresence(state, local, new Term(present ? 1 : 0));
        }

        return (OptionalUnion.ContainsVoid(operand.Type) || OptionalUnion.IsVoid(operand.Type))
            && PresenceOf(state, operand, holders.UnseenOptionalFills) is { } presence
            ? state with { Bag = state.Bag.Add(new Fact(presence.Subtract(new Term(present ? 1 : 0)), Relation.Equal)) }
            : state;
    }

    private static FactState RemoveLocals(FactState state, IEnumerable<LocalVariable> locals)
    {
        return state with { Bindings = state.Bindings.Remove(locals.SelectMany(local => new object[] { local, new Presence(local) })) };
    }

    private bool ProvesPresent(FactState state, LocalVariable local)
    {
        return !holders.UnseenOptional.Contains(local) && state.Bindings.Get(new Presence(local)) is { } presence
            && state.Intervals(presence).Equals(Present);
    }

    private static bool ProvesPresent(FactState state, Term? presence)
    {
        return ProvesPresence(state, presence, Present);
    }

    private static bool ProvesPresence(FactState state, Term? presence, IntegralSet expected)
    {
        return presence is not null && (presence.Variables is [var value]
            ? state.Intervals(value).Equals(expected)
            : expected.Contains(presence.Constant));
    }
}