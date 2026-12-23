using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class UnitHoisting
{
    internal static LateLocation? WrittenLocation(Expression target)
    {
        var location = BodyEmitter.ReturnsLocation(target) ? target : Target(target).Select(ReturnedLocation).FirstOrDefault(found => found is not null);
        return location is null ? null : new LateLocation(location, IsWritten: true);
    }

    internal static LateLocation? LentBeforeAwait(Expression call)
    {
        if(call is not (InvocationExpression { Arguments.Count: > 1 } or NewExpression { Arguments.Count: > 1 }))
        {
            return null;
        }

        Expression? lent = null;
        foreach(var operand in Operands(call).Where(operand => operand.Argument >= 0))
        {
            if(lent is not null && BodyEmitter.ContainsAwait(operand.Expression))
            {
                return new LateLocation(lent, IsWritten: false);
            }

            lent ??= operand.Reading is Reading.ExplicitLocation or Reading.ReadonlyLocation && BodyEmitter.ReturnsLocation(operand.Expression)
                ? operand.Expression : operand.Reading == Reading.Reference ? ReturnedLocation(operand) : null;
        }

        return null;
    }

    /// <summary>
    /// Whether <paramref name="location"/> can be looked up again after the value, as ownership-v3 Requirement 21.7 has a store
    /// do: the member returns a field or an element by name and runs nothing, so a second or a later call is not observed.
    /// </summary>
    internal static bool OnlyNamesPlace(Expression location, Expression value)
    {
        var (receiver, arguments, body) = location switch
        {
            InvocationExpression { Method: { } method, Captures.Count: 0 } call when !SlotFillers.IsDispatched(method)
                => (ProgramAnalysis.Operands.ReceiverOf(call), call.Arguments, (object?)AsyncPromotion.Declaration(method).Body),
            PropertyReferenceExpression { Property: { DeclaringType: not AbstractType } property } => (null, [], CallableGetter.RootOf(property.Getter)),
            MemberAccessExpression { Member: PropertyResult { Property: { DeclaringType: not AbstractType } property } } access
                => (access.Receiver, [], CallableGetter.RootOf(property.Getter)),
            IndexExpression { Indexer: { DeclaringType: not AbstractType } indexer } index => (index.Receiver, [index.Index], CallableGetter.RootOf(indexer.Getter)),
            _ => (null, [], null),
        };
        var named = body is Block { Statements: [ReturnStatement { Value: { } returned }] } ? returned : body as Expression;
        return named is not null && NamesPlace(named) && arguments.Prepend(receiver).OfType<Expression>().All(operand => NamesPlace(operand)
            && !BodyWalker.DescendantsAndSelf(operand).OfType<LocalReferenceExpression>().Any(local => ChangesLater(local, [value])));
    }

    private static bool NamesPlace(Expression expression)
    {
        return ProgramAnalysis.Operands.Unwrapped(expression) switch
        {
            ThisExpression or LocalReferenceExpression or FieldReferenceExpression or LiteralExpression or TypeReferenceExpression => true,
            MemberAccessExpression { IsConditional: false, Member: FieldResult, Receiver: var receiver } => NamesPlace(receiver),
            IndexExpression { Indexer: null, Slice: null } index => NamesPlace(index.Receiver) && NamesPlace(index.Index),
            _ => false,
        };
    }
}