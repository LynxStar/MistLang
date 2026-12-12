using Mist.ProgramAnalysis.Facts;
using Mist.ProgramModel;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;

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
        return PresenceOf(state, expression) is not { } presence
            || (presence.Variables is [var value] ? !state.Intervals(value).Equals(Present) : presence.Constant != 1);
    }

    private static Term? PresenceOf(FactState state, Expression expression)
    {
        if(expression is ImplicitConversionExpression { Operator: null } conversion)
        {
            return PresenceOf(state, conversion.Operand);
        }

        if(expression is VoidLiteralExpression || OptionalUnion.IsVoid(expression.Type))
        {
            return new Term(0);
        }

        if(!OptionalUnion.ContainsVoid(expression.Type))
        {
            return new Term(1);
        }

        return expression is LocalReferenceExpression read && state.Bindings.Get(new Presence(read.Local)) is { } known ? new Term(known) : null;
    }

    private FactState StorePresence(FactState state, object? target, Expression? value, bool throughAlias = true, FactState? before = null)
    {
        if(target is not LocalVariable local || !OptionalUnion.ContainsVoid(local.Type))
        {
            return state;
        }

        var presence = value is null ? null : PresenceOf(before ?? state, value);
        foreach(var storage in throughAlias ? holders.SameStorage(local).OfType<LocalVariable>() : [local])
        {
            if(!holders.UnseenOptional.Contains(storage))
            {
                state = SetPresence(state, storage, presence);
            }
        }

        return state;
    }

    private static FactState SetPresence(FactState state, LocalVariable local, Term? presence)
    {
        var key = new Presence(local);
        var value = new Value(local.Type, local.Name, local.DeclarationNode!);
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
            if(holders.UnseenOptional.Contains(local))
            {
                return state;
            }

            return state.Bindings.Get(new Presence(local)) is { } known
                ? state with { Bag = state.Bag.Add(Fact.In(known, present ? Present : Absent)) }
                : SetPresence(state, local, new Term(present ? 1 : 0));
        }

        return (OptionalUnion.ContainsVoid(operand.Type) || OptionalUnion.IsVoid(operand.Type)) && PresenceOf(state, operand) is { } presence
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
}