using System.Collections.Immutable;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Ownership;

internal static partial class UsesTable
{
    internal static bool IsCloneCall(CloneExpression clone, BodyView view)
    {
        var source = Operand(clone.Source, view);
        var lentByCopy = SlotOf(clone, view) is { Parameter.Modifier: { Ownership: OwnershipKind.Borrowed, IsRef: false } };

        return source.As == StandsAs.Places && (lentByCopy || source.Places.Any(place => IsLeaseName(place, view)));
    }

    private static Row[] Calls()
    {
        return
        [
            Row.For<LocalReferenceExpression>(Local, (_, _, _) => []),
            Row.For<ThisExpression>((node, view) => view.IsOwnedValue(node.Type) ? Stands.Of(BodyView.ThisPlace) : Stands.Copy, (_, _, _) => []),
            Row.For<FieldReferenceExpression>(
                (node, view) => OfThis(node, node.Field, node.Field.Modifiers.IsStatic, node.Field.DeclaringType, view),
                (node, _, view) => Reading(node, view)),
            Row.For<BackingFieldReferenceExpression>(
                (node, view) => OfThis(node, node.Property, node.Property.Modifiers.IsStatic, node.Property.DeclaringType, view),
                (node, _, view) => Reading(node, view)),
            Row.For<MemberAccessExpression>(Accessed, (node, _, view) => Accessing(node, view)),
            Row.For<PropertyReferenceExpression>(
                Yielded,
                (node, _, view) => CallOf(
                    node.Property, view.Signatures.OfGetter(node.Property), ThisOf(node.Property.Modifiers.IsStatic, node.Property.DeclaringType, node, view), [], node, view, node)),
            Row.For<ExtensionPropertyAccessExpression>(
                Yielded,
                (node, _, view) => CallOf(node.Property, view.Signatures.OfGetter(node.Property), ReceiverOf(node.Receiver, view), [], node, view, node)),
            Row.For<IndexExpression>(Yielded, (node, _, view) => Indexing(node, view)),
            Row.For<ElementReadExpression>(ElementRead, (_, _, _) => []),
            Row.For<InvocationExpression>(Yielded, (node, _, view) => Invoking(node, view)),
            Row.For<NewExpression>(Yielded, (node, step, view) => step.Kind == (node.Initializer.Count > 0 ? FlowStepKind.Run : FlowStepKind.Evaluate) ? Constructing(node, view) : []),
            Row.For<ObjectInitializerAssignment>((_, _) => Stands.Nothing, (node, _, view) => Initializing(node, view)),
            Row.For<CloneExpression>(Cloned, (_, _, _) => []),
            Row.For<ImplicitConversionExpression>(
                (node, view) => Converted(node, node.Operand, node.Operator, view),
                (node, _, view) => Converting(node, node.Operand, node.Operator, isConditional: false, view)),
            Row.For<CastExpression>(
                (node, view) => Converted(node, node.Operand, node.Operator, view),
                (node, _, view) => Converting(node, node.Operand, node.Operator, node.IsConditional, view)),
            Row.For<AsExpression>(
                (node, view) => Operand(node.Operand, view),
                (node, _, view) => node.Kind is AsConversionKind.Narrowing or AsConversionKind.UnionExtraction ? Testing(view, node.Operand) : []),
            Row.For<BinaryExpression>(
                Yielded,
                (node, _, view) => node switch
                {
                    { Operator: { } called } => CallOf(called, SignatureOf(called, view), null, Arguments([node.Left, node.Right], called.ParametersList, []), node, view, node),
                    { OperatorKind: BinaryOperatorKind.Equal or BinaryOperatorKind.NotEqual } => Testing(view, node.Left, node.Right),
                    _ => [],
                }),
            Row.For<UnaryExpression>(
                Yielded,
                (node, _, view) => node.Operator is { } called
                    ? CallOf(called, SignatureOf(called, view), null, Arguments([node.Operand], called.ParametersList, []), node, view, node)
                    : []),
        ];
    }

    private static MemberSignature SignatureOf(Method method, BodyView view)
    {
        return view.Signatures.Of(method.SourceDeclaration ?? method);
    }

    private static bool IsLeaseName(Place place, BodyView view)
    {
        return !place.IsField && view.HolderOf(place) is Holder.Borrowed or Holder.Frozen or Holder.ReadonlyRef;
    }

    private static bool HandsOwned(Stands stands, Expression value, BodyView view)
    {
        return stands.As is StandsAs.Places or StandsAs.Temporary && ForeignMembers.Moves(value, view.Clones);
    }

    private static ImmutableArray<Call> Testing(BodyView view, params Expression[] operands)
    {
        var uses = operands
            .SelectMany(operand => Operand(operand, view) is { As: StandsAs.Places or StandsAs.Temporary } stands ? Takes.By(stands, UseAction.Read, operand, view) : [])
            .ToImmutableArray();

        return uses.IsEmpty ? [] : [new Call { Uses = uses }];
    }

    private static ImmutableArray<Call> Invoking(InvocationExpression node, BodyView view)
    {
        var method = node.Method;
        var signature = method is null ? MemberSignature.Nothing : SignatureOf(method, view);

        if(method is not null && TaskResult.IsDrop(method) && TaskResult.Dropped(node) is { } task)
        {
            var awaited = CallOf(method, signature, ReceiverOf(task, view), [], node, view, node);
            ImmutableArray<object> named = Operands.Unwrapped(task) is LocalReferenceExpression { Local: var local } ? [local] : [];

            return awaited.SetItem(awaited.Length - 1, awaited[^1] with { Releases = named });
        }

        var receiver = method switch
        {
            null => null,
            _ when Operands.ReceiverOf(node) is { } written => ReceiverOf(written, view),
            { DeclaringType: null, DeclaringBlock: null } when signature.Level != ThisTier.None => new CallReceiver(Stands.Of(BodyView.ThisPlace), node, null),
            _ => ThisOf(method.Modifiers.IsStatic, method.DeclaringType, node, view),
        };

        return CallOf(method, signature, receiver, Arguments(node.Arguments, node.Parameters, node.WrittenRef), node, view, node);
    }

    private static ImmutableArray<Call> Indexing(IndexExpression node, BodyView view)
    {
        var receiver = ReceiverOf(node.Receiver, view);
        var counted = node.FromEnd is { Count: var count } ? CallOf(count, view.Signatures.OfGetter(count), receiver, [], node, view) : [];
        var member = node.Slice is { } slice ? (object?)slice.Method ?? slice.Indexer : ForeignMembers.IndexerOf(node);

        if(member is null)
        {
            return counted;
        }

        var signature = member is Method method ? SignatureOf(method, view) : view.Signatures.OfGetter(member);
        List<CallArgument> index = member is Indexer { ParametersList: [var position, ..] } ? [new CallArgument(node.Index, position)] : [];
        var once = counted.IsEmpty || receiver is not { } taken ? receiver : taken with { Stands = taken.Stands with { First = [] } };

        return [.. counted, .. CallOf(member, signature, once, index, node, view, node)];
    }

    private static ImmutableArray<Call> Constructing(NewExpression node, BodyView view)
    {
        var signature = node.Constructor is { } constructor ? SignatureOf(constructor, view) : MemberSignature.Nothing;

        return CallOf(node.Constructor, signature, null, Arguments(node.Arguments, node.Constructor?.ParametersList, node.WrittenRef), node, view, node);
    }

    private static ImmutableArray<Call> Initializing(ObjectInitializerAssignment node, BodyView view)
    {
        if(view.Taker(node) is not NewExpression creation)
        {
            return [];
        }

        var made = new CallReceiver(Yielded(creation, view), creation, creation.Type);

        if(node.MemberName is null)
        {
            return node.Add is { ParametersList: [var element, ..] } add ? CallOf(add, SignatureOf(add, view), made, [new CallArgument(node.Value, element)], node, view) : [];
        }

        if(node.Member is PropertyResult { Property: var property })
        {
            return CallOf(property, view.Signatures.OfSetter(property), made, [new CallArgument(node.Value, new Parameter("value", property.Type))], node, view);
        }

        if(node.Member is not FieldResult { Field: var field })
        {
            return [];
        }

        var value = Operand(node.Value, view);
        var slot = Field(made.Stands, field, field.Type, view);

        if(!HandsOwned(value, node.Value, view))
        {
            return slot.Places.IsEmpty || slot.As != StandsAs.Copy ? [] : [new Call { Uses = Takes.By(slot, UseAction.Write, node, view) }];
        }

        return OwnedTypes.IsOwnedType(field.Type, view.Clones)
            ? Takes.After([value], new Call { Uses = [.. Takes.By(value, UseAction.Move, node.Value, view), .. Takes.By(slot, UseAction.Replace, node, view)] })
            : [new Call { Refused = [new RowRefusal(RowReason.Shared, node.Value)] }];
    }

    private static Stands Cloned(CloneExpression node, BodyView view)
    {
        var source = Operand(node.Source, view);

        return IsCloneCall(node, view)
            ? Stands.Temporary(node) with { First = [.. source.First, Copying(source, node.Source, CloneOf(node.Source.Type), node, view)] }
            : source;
    }

    private static Call Copying(Stands source, Expression from, Method? clone, object copy, BodyView view)
    {
        var declared = clone is null ? MemberSignature.Nothing : SignatureOf(clone, view);
        var signature = declared.Level == ThisTier.None ? declared with { Level = ThisTier.ReadonlyRef } : declared;
        var call = source.Places.Length > 1
            ? new Call { Uses = [.. Takes.By(source, UseAction.Read, from, view), .. ContextArguments(signature, copy, view)] }
            : CallOf(clone, signature, new CallReceiver(source with { First = [] }, from, null), [], copy, view)[^1];

        return call with { Starts = [new Place(copy)] };
    }

    private static Method? CloneOf(IMistType type)
    {
        var unwrapped = OwnedTypes.Unwrapped(OptionalUnion.InnerType(type) ?? type);

        for(var current = Definition(unwrapped); current is not null; current = Definition(current.BaseType))
        {
            if((current.MethodsList.Find(CloneCalls.IsClone) ?? current.DerivedClone) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private static ConcreteType? Definition(IMistType? type)
    {
        return (type is ConstructedType constructed ? constructed.Definition : type) as ConcreteType;
    }

    private static Stands Converted(Expression node, Expression operand, CastOperator? called, BodyView view)
    {
        if(called is not null)
        {
            return Yielded(node, view);
        }

        return SharesOwned(node, operand, view) ? Stands.Nothing : Operand(operand, view);
    }

    private static ImmutableArray<Call> Converting(Expression node, Expression operand, CastOperator? called, bool isConditional, BodyView view)
    {
        var test = isConditional ? Testing(view, operand) : [];

        if(called is null)
        {
            return SharesOwned(node, operand, view) ? [.. test, new Call { Refused = [new RowRefusal(RowReason.Shared, operand)] }] : test;
        }

        if(called is { CopiesClone: false, ClonesThrough: null })
        {
            return [.. test, .. CallOf(called, SignatureOf(called, view), null, [new CallArgument(operand, called.SourceParameter)], node, view, node)];
        }

        var stands = Operand(operand, view);

        if(!HandsOwned(stands, operand, view))
        {
            return test;
        }

        var moves = OwnedTypes.IsValue(OwnedTypes.Unwrapped(operand.Type)) && !stands.Places.Any(place => IsLeaseName(place, view));
        var copy = moves
            ? new Call { Uses = Takes.By(stands, UseAction.Move, operand, view), Starts = [new Place(node)] }
            : Copying(stands, operand, called.ClonesThrough ?? CloneOf(operand.Type), node, view);

        return [.. test, .. Takes.After([stands], copy)];
    }

    private static bool SharesOwned(Expression node, Expression operand, BodyView view)
    {
        return node.Type is not ErrorType && !OwnedTypes.IsOwnedType(node.Type, view.Clones)
            && HandsOwned(Operand(operand, view), operand, view)
            && !(SlotOf(node, view) is { Member: var member } && ForeignMembers.Is(member));
    }
}