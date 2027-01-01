using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private Place? PlaceOf(StepScope frame, Expression expression, Operand? opened = null)
    {
        var plan = facts.Content.Location(expression);
        return Acquire(frame, plan, opened) ?? IndexedCopy(frame, plan);
    }

    private ElementPlace? IndexedCopy(StepScope frame, FlowPlace plan)
    {
        // An inherited element uses the forwarded indexer for reads and writes, but cannot supply a ref.
        return plan is { Access: Acquisition.Copy, Hops: [.., { Kind: HopKind.Element }], Site: IndexExpression { ReceiverPath: [.., var owner] } }
            && TypeClasses.SequenceElement(Close(owner)) is { } element ? IndexedPlace(frame, plan, element) : null;
    }

    private Place? Acquire(StepScope frame, FlowPlace plan, Operand? opened = null, bool retain = false)
    {
        var source = plan.Source;
        if(!plan.HasStorage)
        {
            return null;
        }

        switch(source)
        {
            case MemberAccessExpression or PropertyReferenceExpression or IndexExpression or InvocationExpression when plan.Access == Acquisition.Returned:
                var reference = new LoweredLocal($"ref{++temporaries}", TypeOf(source), LoweredLocalKind.Temporary, source)
                {
                    Passing = plan.IsReadonlyReference ? ArgumentPassing.ReadonlyReference : ArgumentPassing.Reference,
                };
                var read = source is InvocationExpression call ? LowerInvocation(frame, call) : AccessorRead(frame, plan, reference.Type, opened);
                Emit(new Declare(source, reference, read));
                return new LocalPlace(source, reference);

            case LocalReferenceExpression local:
                var whole = new LocalPlace(source, LocalOf(plan.Root.Binding!));
                return plan.Payload ? NarrowedPlace(local, whole) : whole;

            case IndexExpression index when plan.Element
                && TypeClasses.SequenceElement(TypeOf(index.Receiver)) is { } element:
                return IndexedPlace(frame, plan, element);

            case ThisExpression when Self is not null:
                return new LocalPlace(source, Self);

            case SwitchExpression selection when plan.Alternatives.Length >= 2:
                return ChosenPlaceOf(frame, selection, plan);

            default:
                if(plan.Hops is [.., { Member: Field or Property } aggregate, { Kind: HopKind.Pack, Position: { } position }]
                    && !plan.StaticMember && plan.Conditional == (opened is not null) && SupportedAccess(plan.Site))
                {
                    var owner = opened ?? (plan.Receiver is { } target ? Holder(frame, target, retain, plan.ReceiverStorage) : SelfHolder(source));
                    var tuple = ProgramFacts.StorageType(owner.Type, aggregate.Member);
                    var stored = new MemberPlace(source, owner, aggregate.Member, tuple) { Storage = aggregate.Kind == HopKind.Backing };
                    return Projection(source, stored, position).Place;
                }

                if(plan.Receiver is { } instance && TypeOf(instance) is AnonymousType && plan.Member is Field field)
                {
                    return new MemberPlace(source, Snapshot(Value(frame, instance)), field, TypeOf(source));
                }

                if(!SupportedAccess(plan.Site) || (!plan.Tuple && !ProgramFacts.Stored(plan.Member!) && plan.Hops is not [.., { Kind: HopKind.Backing }])
                    || plan.Conditional != (opened is not null))
                {
                    return null;
                }

                ReadCaptures(frame, facts.Content.Of(source));
                var member = plan.Member!;
                var receiver = plan.Receiver;
                if(plan.StaticMember)
                {
                    if(receiver is not null && !NamesType(receiver))
                    {
                        return null;
                    }

                    var owner = StaticHolder(DeclaringOf(member), receiver, "access");
                    var storage = ValueClosings.Fields(owner).Any() ? facts.Values.Canonical(ProgramFacts.StorageType(owner, member)) : TypeOf(source);
                    return new StaticPlace(source, member, storage, owner)
                    {
                        Storage = plan.Access == Acquisition.Backing,
                        Initializing = method is Constructor { Modifiers.IsStatic: true } && receiver is null && method.DeclaringType == DeclaringOf(member),
                        Keys = [.. ClosingArguments(source, owner, WrittenOwner(receiver)).Select(input => input.Value)],
                    };
                }

                if(plan.Tuple && (receiver is null || TypeClasses.Unaliased(TypeOf(receiver)) is not ITupleType))
                {
                    return null;
                }

                if(!plan.Tuple && (receiver is null ? Self is null || !Declares(Self.Type, DeclaringOf(member))
                    : NamesType(receiver) || !Declares(opened?.Type ?? TypeOf(receiver), DeclaringOf(member))))
                {
                    return null;
                }

                var holder = opened ?? (receiver is null ? SelfHolder(source) : Holder(frame, receiver, retain, plan.ReceiverStorage));
                var type = opened is null ? TypeOf(source) : Present((MemberAccessExpression)source);
                return new MemberPlace(source, holder, member, type) { Storage = plan.Access == Acquisition.Backing };
        }
    }

    private ElementPlace IndexedPlace(StepScope frame, FlowPlace plan, IMistType type)
    {
        var parts = plan.Parts.Select(part => Snapshot(Value(frame, part.Source))).ToArray();
        return new ElementPlace(plan.Source, parts[0], parts[1], type);
    }

    private static bool NamesType(Expression expression)
    {
        return ProgramFacts.NamesType(expression);
    }

    private static MemberType DeclaringOf(object member)
    {
        return (member as Field)?.DeclaringType ?? ((Property)member).DeclaringType!;
    }

    private static bool Declares(IMistType holder, MemberType? declaring)
    {
        return declaring is not null && (declaring is AbstractType || Enclosing(declaring).Count == 0 || TypeClasses.Declaration(holder) == declaring
            || ProgramFacts.DeclaringReceiver(holder, declaring) is not null);
    }

    private static IMistType? WrittenOwner(Expression? named)
    {
        return named switch
        {
            TypeReferenceExpression reference => reference.ReferencedType,
            MemberAccessExpression { Member: TypeResult found } => found.Type,
            _ => null,
        };
    }

    private IMistType StaticHolder(MemberType declaring, Expression? named, string what)
    {
        var receiver = WrittenOwner(named) is { } source ? Close(source) : Self?.Type ?? facts.Receiver;
        var holder = receiver is null ? Holder(declaring) : ProgramFacts.StaticReceiver(receiver, declaring) ?? Holder(declaring);

        if(TypeClasses.Unaliased(holder) is ConstructedType)
        {
            _ = Supported(holder, "holder");
        }
        else if(Enclosing(declaring).Count > 0)
        {
            throw new UnsupportedConstructException($"{what}: static member of a generic type no closing is known for");
        }

        return holder;
    }

    private (Property Property, Expression? Receiver)? Getter(Expression expression, bool conditional = false)
    {
        var plan = facts.Content.Location(expression);
        return SupportedAccess(plan.Site) && plan.Member is Property property && plan.Conditional == conditional
            && facts.Content.Getter(expression) == property && ProgramFacts.Runs(property) ? (property, plan.Receiver) : null;
    }

    private Operation LowerGetter(StepScope frame, Expression read, Property property, Expression? receiver, Operand? opened = null)
    {
        ReadCaptures(frame, facts.Content.Of(read));
        var type = opened is null ? TypeOf(read) : Present((MemberAccessExpression)read);
        if(property.Modifiers.IsStatic)
        {
            var owner = StaticHolder(property.DeclaringType!, receiver, "access");
            var target = MemberBody.Getter(property, owner);
            var keys = ClosingArguments(read, owner, WrittenOwner(receiver));
            return keys.Count == 0 ? new GetProperty(read, target, null, type) : new Call(read, target, null, keys, type);
        }

        if(receiver is null && Self is null)
        {
            throw new UnsupportedConstructException("call: instance member without a receiver");
        }

        var ownerType = opened?.Type ?? (receiver is null ? Self!.Type : TypeOf(receiver));
        property = (Property)ProgramFacts.Accessor(property, receiver, ownerType);
        if(!Declares(ownerType, property.DeclaringType))
        {
            throw new UnsupportedConstructException("access: member of a generic type reached through a base");
        }

        var holder = opened ?? (receiver is null ? SelfHolder(read) : Holder(frame, receiver));
        return GetterCall(read, property, holder, type);
    }

    private GetProperty GetterCall(object origin, Property property, Operand holder, IMistType type)
    {
        var target = ResolveAccessor(MemberBody.Getter(property, holder.Type), holder);
        return new GetProperty(origin, target, holder, type);
    }

    private static bool Static(object member)
    {
        return member is Field { Modifiers.IsStatic: true } or Property { Modifiers.IsStatic: true };
    }

    private Operand SelfHolder(object? origin)
    {
        return ClassOf(Self!.Type) == TypeClass.Value ? new LocalPlace(origin, Self) : new LocalValue(origin, Self);
    }

    private Operand Holder(StepScope frame, Expression receiver, bool retain = false, bool? address = null)
    {
        var type = TypeOf(receiver);
        if(!OptionalUnionIsUnit(type))
        {
            _ = Supported(type, "receiver");
        }

        var plan = facts.Content.Location(receiver);
        if(!(address ?? plan.ReceiverByAddress) || ClassOf(type) == TypeClass.Primitive)
        {
            var value = Value(frame, receiver);
            return retain ? Snapshot(value) : value;
        }

        if(Acquire(frame, plan, retain: retain) is { } place)
        {
            MarkOwnership(receiver);
            return place;
        }

        var temporary = Temporary(type, receiver);
        Emit(new Declare(receiver, temporary, Lower(frame, receiver)));
        return new LocalPlace(receiver, temporary);
    }

    private static bool SupportedAccess(object site)
    {
        return site is BackingFieldReferenceExpression or FieldReferenceExpression or PropertyReferenceExpression
            or MemberAccessExpression;
    }
}