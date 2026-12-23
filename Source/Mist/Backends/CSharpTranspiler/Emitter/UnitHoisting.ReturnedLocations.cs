using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis;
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
    /// do: the member returns a field or an element by name and runs nothing, so a second or a later call is not observed. The
    /// later look must also find the same place, so nothing read on the way to it may change while the value is evaluated.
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
        if(named is null || !NamesPlace(named) || !arguments.Prepend(receiver).OfType<Expression>().All(operand => NamesPlace(operand)
            && !BodyWalker.DescendantsAndSelf(operand).OfType<LocalReferenceExpression>().Any(local => ChangesLater(local, [value]))))
        {
            return false;
        }

        var reads = PlaceReads.Before(named).ToList();
        if(receiver is not null)
        {
            reads.AddRange(reads.Count == 0 && TypeNameEmitter.IsValueKind(TypeNameEmitter.Closed(receiver.Type)) ? PlaceReads.Before(receiver) : PlaceReads.Of(receiver));
        }

        reads.AddRange(arguments.SelectMany(PlaceReads.Of));
        return reads.Count == 0 || (location is InvocationExpression && !PlaceReads.MayChange(reads, value));
    }

    private static bool AwaitsBeforeNamedPlace(Expression write)
    {
        var (target, value) = write switch
        {
            AssignmentExpression { IsCoalescing: false } assignment => (assignment.Target, assignment.Value),
            CompoundAssignmentExpression { Value: not FlagChangeExpression } compound => (compound.Target, compound.Value),
            _ => (null, null),
        };
        return target is not null && value is not null && BodyEmitter.ContainsAwait(value)
            && WrittenLocation(target) is { } written && OnlyNamesPlace(written.Location, value);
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