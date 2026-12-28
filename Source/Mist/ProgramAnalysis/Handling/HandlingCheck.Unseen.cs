using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Handling;

internal sealed partial class HandlingCheck
{
    /// <summary>
    /// What this body lets code reach that neither its uses nor its links describe: a value it makes ambient, compares or leaves
    /// to a drop, or that a callee does. Such code may move the value anywhere it reaches. A node counts unless
    /// <see cref="IsFollowed"/> names its kind, so that a kind nobody judged refuses instead of passing.
    /// </summary>
    public ImmutableHashSet<Held> Unseen => field ??= [.. values.Passed(OfMember().Concat(roots.SelectMany(root => Dropped(root).Concat(BodyWalker.DescendantsAndSelf(root).SelectMany(UnseenAt)))))];

    private IEnumerable<Held> OfMember()
    {
        return member is not Method method ? []
            : ReadsContext(method) ? [new Held(Held.Anything)]
            : method is Constructor constructor && CalledMember.Chaining(constructor) is { } chained ? Through(chained) : [];
    }

    private IEnumerable<Held> UnseenAt(object node)
    {
        return FormsAt(node)
            .Concat(IsListCall(node) ? [] : values.CallsAt(node).Concat(SettersAt(node)).Concat(values.ImpliedCalls(node)).SelectMany(Through))
            .Concat(BodyWalker.NestedScope(node) is { } scope ? Dropped(scope) : []);
    }

    private IEnumerable<Held> FormsAt(object node)
    {
        return node switch
        {
            LocalFunctionStatement { Function: var function } when ReadsContext(function) => [new Held(Held.Anything)],
            InvocationExpression call when Compares(ElementComparisons.Of(call, out _)) => call.Arguments.Append(Operands.ReceiverOf(call)).OfType<Expression>().SelectMany(HeldBy),
            BinaryExpression { Operator: null } comparison when Compares(ElementComparisons.OfAnonymous(comparison)) => HeldBy(comparison.Left).Concat(HeldBy(comparison.Right)),
            CloneExpression { CopiesOwnedFields: true } clone when CopyCalls.ForOwnedFields(flowGraphs, clone, flowGraphs.Clones).Any(copy => copy.Method is not { } method || !purity.IsReadonly(method)) => HeldBy(clone.Source),
            ForEachStatement { Collection: not ThisExpression } loop when Iterates(loop) => HeldBy(loop.Collection),
            FunctionReferenceExpression { Method.Modifiers.IsStatic: true } => CalledMember.ClosedAt(node, null).SelectMany(Through),
            SpreadExpression spread when !IsIntrinsicCollection(spread.Operand.Type) => HeldBy(spread.Operand),
            _ when IsFollowed(node) => [],
            _ => BodyWalker.ChildrenOf(node).OfType<Expression>().SelectMany(HeldBy),
        };
    }

    private static bool IsFollowed(object node)
    {
        return node is AnonymousObjectExpression or ArrayCreationExpression or ArrayLiteralExpression or AsExpression or AssignmentExpression or AsyncBlockExpression
            or BinaryExpression or CastExpression or CloneExpression or CoalesceExpression or CompoundAssignmentExpression or DefaultExpression or ErrorExpression
            or ExtensionPropertyAccessExpression or FunctionReferenceExpression or ImplicitConversionExpression or IndexExpression or InterpolatedStringExpression
            or InterpolatedStringHole or InvocationExpression or IsPatternExpression or LambdaExpression or MemberAccessExpression or MethodGroupExpression
            or NewExpression or ObjectInitializerAssignment or ReplaceExpression or ResultConstructionExpression or ResultIdentityExpression or ResultPropagationExpression
            or SpreadExpression or SpreadSourceExpression or SwapExpression or SwitchArm or SwitchExpression or TupleLiteralExpression or UnaryExpression
            or ExpressionStatement or ForEachStatement or ForStatement or IfStatement or LocalDeclarationStatement or RefRebindStatement or ReturnStatement
            or TupleDeconstructionStatement or WhileStatement or Pattern;
    }

    private IEnumerable<CalledMember> SettersAt(object node)
    {
        return SourceWrite.Stores(node).Select(store => values.SetterAt(store.Target, store.Value)).OfType<CalledMember>().Where(setter => setter.Member is PropertyAccessor { IsAuto: false });
    }

    private IEnumerable<Held> Through(CalledMember called)
    {
        if(signatureOf(called) is { } signature)
        {
            return values.HandedOn(called, signature.Unseen);
        }

        if(called.Member is Method method && ReadsContext(method))
        {
            return [new Held(Held.Anything)];
        }

        var isHanded = !called.IsPure && called.Member is not null && called.Arguments.Any(argument =>
            !(called.IsForeign ? foreign.Left(HeldBy(argument.Value), argument) : HeldBy(argument.Value)).IsEmpty);

        return isHanded ? called.Arguments.Select(argument => argument.Value).Append(called.Receiver).OfType<Expression>().SelectMany(HeldBy) : [];
    }

    private IEnumerable<Held> Dropped(object scope)
    {
        return LocalLifetimes.ReleaseEffects(flowGraphs, scope, member).Where(exit => !ForeignMembers.Is(exit.Drop))
            .SelectMany(exit => exit.Declaration is { } declaration ? values.EverHeldBy(declaration.Local) : [new Held(Held.Anything)]);
    }

    private bool ReadsContext(Method method)
    {
        return (method.SourceDeclaration ?? method).ContextBindingsList.Exists(binding => changeability.Of(binding.ContextType) is not { Count: 0 });
    }

    private static bool IsListCall(object node)
    {
        if(node is not InvocationExpression call)
        {
            return false;
        }

        _ = ElementComparisons.Of(call, out var element);
        return element is not null;
    }

    private bool Compares(IReadOnlyList<Method>? compared)
    {
        return compared is null || compared.Any(method => !purity.IsReadonly(method));
    }

    private bool Iterates(ForEachStatement loop)
    {
        return ClrCallbacks.IsUnrecorded(loop) || LoopEnumerators.CallsReachingPastTheEnumerator(loop).Any(method => !purity.IsReadonly(method))
            || (LoopEnumerators.CurrentReachingPastTheEnumerator(loop) is { } current && !purity.IsReadonlyGetter(current));
    }

    private static bool IsIntrinsicCollection(IMistType type)
    {
        return Indexability.ArrayElement(type) is not null || PurityJudge.DefinitionOf(type) is ConcreteType { IsIntrinsic: true };
    }
}