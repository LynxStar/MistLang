using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// What a .NET extension that takes its receiver by reference may be called on. A <c>switch</c> or <c>??</c> lends
/// the location it selects, and a leaf that is only a value lends a temporary, so one leaf with a location is enough.
/// <see cref="StorageLocations.NotALocation"/> cannot say so: a selection is no location where C# asks for a variable.
/// </summary>
internal static class ReferenceReceivers
{
    public static string? Refused(InvocationExpression call, object? root, TaskDropRegistry drops)
    {
        if(Operands.ReceiverOf(call) is not { } receiver)
        {
            return null;
        }

        if(call.Receiver is MemberAccessExpression { IsConditional: true })
        {
            return "the value read by '?.'";
        }

        if(Widened(call, receiver) is { } widened)
        {
            return widened;
        }

        var value = StorageLocations.NotALocation(receiver);
        if(value is not null && !LendsSelection(receiver))
        {
            return value;
        }

        var lent = value is null ? Transient(receiver) : "a selection";
        return lent is not null
            && ((value is not null && Suspends(receiver, drops)) || (call.Arguments.Any(argument => Suspends(argument, drops)) && !Blocks(root, call)))
                ? $"{lent} in a call that awaits"
                : null;
    }

    public static string? Temporary(InvocationExpression call)
    {
        return call.Signature is { ClrReceiver: { IsRef: true } taken } && Operands.ReceiverOf(call) is { } receiver
            && (taken.Direction == ByRefDirection.In || LendsSelection(receiver))
                ? StorageLocations.NotALocation(receiver)
                : null;
    }

    public static bool LendsSelection(Expression receiver)
    {
        var source = Place(receiver);
        return OwnedTypes.IsValue(Requirement.Unrefined(source.Type)) && IsSelection(source) && Lends(source) && !Mixes(source);
    }

    private static string? Transient(Expression location)
    {
        return Operands.Unwrapped(location) switch
        {
            InvocationExpression or PropertyReferenceExpression or MemberAccessExpression { Member: PropertyResult } or IndexExpression { Indexer: not null }
                => "a returned reference",
            IndexExpression index when !IsArray(index.Receiver.Type) => "a span element",
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var holder }
                when OwnedTypes.IsValueHolder(holder.Type) => Transient(holder),
            _ => null,
        };
    }

    private static bool IsArray(IMistType type)
    {
        return Requirement.Unrefined(type) is ConstructedType { Definition.FullyQualifiedName: var name } && name == WellKnownTypes.Array.FullyQualifiedName;
    }

    private static string? Widened(InvocationExpression call, Expression receiver)
    {
        return call.Signature?.ReceiverBlock?.ResolvedReceiverType is { } declared && Widens(receiver.Type, declared)
            ? $"a '{TypeDisplay.Mist(receiver.Type)}' converted to '{TypeDisplay.Mist(declared)}'"
            : null;
    }

    private static bool Mixes(Expression source)
    {
        return Place(source) switch
        {
            SwitchExpression choice => choice.Arms.Any(arm => Converts(arm.Result.Type, choice.Type) || Mixes(arm.Result)),
            CoalesceExpression coalesce => Converts(coalesce.Right.Type, coalesce.Type) || Mixes(coalesce.Left) || Mixes(coalesce.Right),
            AssignmentExpression assignment when Lends(assignment) => Narrows(assignment.Value.Type, assignment.Target.Type),
            _ => false,
        };
    }

    private static bool Converts(IMistType from, IMistType to)
    {
        return Widens(from, to) || Narrows(from, to);
    }

    private static bool Narrows(IMistType from, IMistType to)
    {
        return IntegralConstant.IsIntegral(Requirement.Unrefined(from)) && IntegralConstant.IsIntegral(Requirement.Unrefined(to)) && !Same(from, to) && !Widens(from, to);
    }

    private static bool Widens(IMistType from, IMistType to)
    {
        return ConversionRelation.WidensNumerically(Requirement.Unrefined(from).FullyQualifiedName, Requirement.Unrefined(to).FullyQualifiedName);
    }

    private static bool IsSelection(Expression source)
    {
        return source is SwitchExpression or CoalesceExpression || IsSelectedField(source);
    }

    private static bool Lends(Expression expression)
    {
        return Place(expression) switch
        {
            SwitchExpression choice => choice.Arms.Any(arm => Lends(arm.Result, choice.Type)),
            CoalesceExpression coalesce => ReachesField(coalesce) || LendsPresent(coalesce) || Lends(coalesce.Right, coalesce.Type),
            MemberAccessExpression access when IsSelectedField(access) => LendsHolder(access.Receiver),
            AssignmentExpression { IsCoalescing: false } assignment => IsDirect(assignment.Target) && Same(assignment.Target.Type, assignment.Type),
            CompoundAssignmentExpression compound => IsDirect(compound.Target) && Same(compound.Target.Type, compound.Type),
            var leaf => IsDirect(leaf),
        };
    }

    private static bool Lends(Expression leaf, IMistType selected)
    {
        return leaf is ErrorExpression or UnresolvedExpression || (Same(leaf.Type, selected) && Lends(leaf));
    }

    private static bool LendsPresent(CoalesceExpression coalesce)
    {
        var left = Requirement.Unrefined(coalesce.Left.Type);
        var present = OptionalUnion.IsOptional(Requirement.Unrefined(coalesce.Type)) ? left : OptionalUnion.InnerType(left);
        return present is not null && Same(present, coalesce.Type) && Lends(coalesce.Left);
    }

    private static bool LendsHolder(Expression holder)
    {
        return Place(holder) switch
        {
            SwitchExpression choice => choice.Arms.Any(arm => LendsHolder(arm.Result)),
            CoalesceExpression coalesce => LendsHolder(coalesce.Left) || LendsHolder(coalesce.Right),
            MemberAccessExpression access when IsSelectedField(access) => true,
            var leaf => LendingConvention.Located(leaf.Type) && Lends(leaf),
        };
    }

    private static bool IsSelectedField(Expression source)
    {
        return source is MemberAccessExpression
        {
            Member: FieldResult { Field: { Modifiers: { IsStatic: false, IsReadonly: false } } field },
        } access
            && field.DeclaringType?.Modifiers.IsReadonly != true
            && (access.IsConditional || IsSelection(Place(access.Receiver)))
            && Requirement.Unrefined(access.Type) is var type && (OptionalUnion.InnerType(type) ?? type) is var payload
            && LendingConvention.LocatedStruct(payload) && LendingConvention.AllowsPrivateCopy(payload);
    }

    private static bool ReachesField(CoalesceExpression coalesce)
    {
        if(Operands.Unwrapped(coalesce.Left) is not MemberAccessExpression
            {
                IsConditional: true, Member: FieldResult { Field: { Modifiers.IsStatic: false } field }, Receiver: var receiver,
            } access
            || OptionalUnion.InnerType(Requirement.Unrefined(access.Type)) is not { } payload
            || !Same(payload, coalesce.Type) || OptionalUnion.IsOptional(Requirement.Unrefined(field.Type)))
        {
            return false;
        }

        var holder = Requirement.Unrefined(receiver.Type);
        return !OwnedTypes.IsValueHolder(OptionalUnion.InnerType(holder) ?? holder) || (OptionalUnion.IsOptional(holder) && IsDirect(receiver));
    }

    private static bool IsDirect(Expression source)
    {
        return Place(source) switch
        {
            ImplicitConversionExpression or CastExpression or AsExpression => false,
            MemberAccessExpression { IsConditional: true } or InvocationExpression { Receiver: MemberAccessExpression { IsConditional: true } } => false,
            MemberAccessExpression { Member: FieldResult { Field.Modifiers.IsStatic: false }, Receiver: var holder }
                when OwnedTypes.IsValue(Requirement.Unrefined(holder.Type)) => IsDirect(holder),
            var place => StorageLocations.NotALocation(place) is null,
        };
    }

    private static Expression Place(Expression source)
    {
        var inner = Operands.Unwrapped(source);
        return Same(inner.Type, source.Type) ? inner : source;
    }

    private static bool Same(IMistType left, IMistType right)
    {
        return TypeIdentity.Same(Requirement.Unrefined(left), Requirement.Unrefined(right));
    }

    private static bool Suspends(object node, TaskDropRegistry drops)
    {
        return node switch
        {
            LambdaExpression or LocalFunctionStatement or AsyncBlockExpression or AsyncExpression { IsLift: true } => false,
            Expression expression when TaskResult.Dropped(expression) is not null => true,
            InvocationExpression { Method: { } method } when Awaits(method, drops, new HashSet<Method>(ReferenceEqualityComparer.Instance)) => true,
            _ => BodyWalker.ChildrenOf(node).Any(child => Suspends(child, drops)),
        };
    }

    private static bool Awaits(Method method, TaskDropRegistry drops, HashSet<Method> visited)
    {
        var declared = method.SourceDeclaration ?? method;
        return declared is { Modifiers.IsAsync: false, DeclaringType: not AbstractType } && visited.Add(declared)
            && (drops.Dropping.Contains(declared) || drops.CalleesOf(declared).Any(callee => Awaits(callee, drops, visited)));
    }

    private static bool Blocks(object? root, InvocationExpression call)
    {
        return root is not null && BodyWalker.DescendantsAndSelf(root, false, static (node, blocks) => node switch
        {
            LambdaExpression lambda => TaskResult.Of(lambda.Type is IFunctionType function ? function.ReturnType : lambda.Result?.Type ?? lambda.Type) is null,
            LocalFunctionStatement or AsyncBlockExpression => false,
            _ => blocks,
        }).Any(entry => entry.State && ReferenceEquals(entry.Node, call));
    }
}