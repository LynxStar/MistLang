using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Steps;

internal sealed partial class BodyLowering
{
    private Place? PlaceOf(Expression expression, Operand? opened = null)
    {
        var plan = facts.Content.Location(expression);
        return Acquire(plan, opened);
    }

    private Place? Acquire(FlowPlace plan, Operand? opened = null, bool retain = false)
    {
        var source = plan.Source;
        if(!plan.HasStorage)
        {
            return null;
        }

        switch(source)
        {
            case MemberAccessExpression or PropertyReferenceExpression or IndexExpression when plan.Access == Acquisition.Returned:
                var alias = new LoweredLocal($"ref{++temporaries}", TypeOf(source), LoweredLocalKind.Temporary, source)
                {
                    Passing = plan.IsReadonlyReference ? ArgumentPassing.ReadonlyReference : ArgumentPassing.Reference,
                };
                Emit(new Declare(source, alias, AccessorRead(plan, alias.Type, opened)));
                return new LocalPlace(source, alias);

            case InvocationExpression call when plan.Access == Acquisition.Returned:
                var reference = new LoweredLocal($"ref{++temporaries}", TypeOf(call), LoweredLocalKind.Temporary, call)
                {
                    Passing = plan.IsReadonlyReference ? ArgumentPassing.ReadonlyReference : ArgumentPassing.Reference,
                };
                Emit(new Declare(call, reference, LowerInvocation(call)));
                return new LocalPlace(call, reference);

            case LocalReferenceExpression:
                var whole = new LocalPlace(source, LocalOf(plan.Root.Binding!));
                if(!plan.Payload)
                {
                    return whole;
                }

                throw new UnsupportedConstructException("a narrowed optional used by reference");

            case IndexExpression index when plan.Element
                && TypeClasses.SequenceElement(TypeOf(index.Receiver)) is { } element:
                return IndexedPlace(plan, element);

            case ThisExpression when self is not null:
                return new LocalPlace(source, self);

            case SwitchExpression selection when plan.Alternatives.Length >= 2:
                return ChosenPlaceOf(selection, plan);

            default:
                if(plan.Hops is [.., { Member: Field or Property } aggregate, { Kind: HopKind.Pack, Position: { } position }]
                    && !plan.StaticMember && plan.Conditional == (opened is not null) && SupportedAccess(plan.Site))
                {
                    var owner = opened ?? (plan.Receiver is { } target ? Holder(target, retain, plan.ReceiverStorage) : SelfHolder(source));
                    var tuple = ProgramFacts.StorageType(owner.Type, aggregate.Member);
                    var stored = new MemberPlace(source, owner, aggregate.Member, tuple) { Storage = aggregate.Kind == HopKind.Backing };
                    return Projection(source, stored, position).Place;
                }

                if(!SupportedAccess(plan.Site) || (!plan.Tuple && !ProgramFacts.Stored(plan.Member!) && plan.Hops is not [.., { Kind: HopKind.Backing }])
                    || plan.Conditional != (opened is not null))
                {
                    return null;
                }

                ReadCaptures(facts.Content.Of(source));
                var member = plan.Member!;
                var receiver = plan.Receiver;
                if(plan.StaticMember)
                {
                    if(receiver is not null && !NamesType(receiver))
                    {
                        return null;
                    }

                    var owner = StaticHolder(DeclaringOf(member), receiver, "access");
                    return new StaticPlace(source, member, TypeOf(source), owner)
                    {
                        Storage = plan.Access == Acquisition.Backing,
                        Keys = [.. ClosingArguments(source, owner, WrittenOwner(receiver)).Select(input => input.Value)],
                    };
                }

                if(plan.Tuple && (receiver is null || TypeClasses.Unaliased(TypeOf(receiver)) is not ITupleType))
                {
                    return null;
                }

                if(!plan.Tuple && (receiver is null ? self is null || !Declares(self.Type, DeclaringOf(member))
                    : NamesType(receiver) || !Declares(opened?.Type ?? TypeOf(receiver), DeclaringOf(member))))
                {
                    return null;
                }

                var holder = opened ?? (receiver is null ? SelfHolder(source) : Holder(receiver, retain, plan.ReceiverStorage));
                var type = opened is null ? TypeOf(source) : Present((MemberAccessExpression)source);
                return new MemberPlace(source, holder, member, type) { Storage = plan.Access == Acquisition.Backing };
        }
    }

    private ElementPlace IndexedPlace(FlowPlace plan, IMistType type)
    {
        var parts = plan.Parts.Select(part => Snapshot(Value(part.Source))).ToArray();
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
        return declaring is not null && (Enclosing(declaring).Count == 0 || TypeClasses.Declaration(holder) == declaring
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
        var holder = self is { Kind: LoweredLocalKind.Parameter } && TypeClasses.Declaration(self.Type) == declaring
            ? self.Type : Holder(declaring);
        var written = WrittenOwner(named) is { } source ? Close(source) : null;
        if(written is not null && ReferenceEquals(TypeClasses.Declaration(written), declaring))
        {
            holder = written;
        }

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

    private Operation LowerGetter(Expression read, Property property, Expression? receiver, Operand? opened = null)
    {
        ReadCaptures(facts.Content.Of(read));
        var type = opened is null ? TypeOf(read) : Present((MemberAccessExpression)read);
        if(property.Modifiers.IsStatic)
        {
            var owner = StaticHolder(property.DeclaringType!, receiver, "access");
            var target = MemberBody.Getter(property, owner);
            var keys = ClosingArguments(read, owner, WrittenOwner(receiver));
            return keys.Count == 0 ? new GetProperty(read, target, null, type) : new Call(read, target, null, keys, type);
        }

        if(receiver is null && self is null)
        {
            throw new UnsupportedConstructException("call: instance member without a receiver");
        }

        var ownerType = opened?.Type ?? (receiver is null ? self!.Type : TypeOf(receiver));
        property = (Property)ProgramFacts.Accessor(property, receiver, ownerType);
        if(!Declares(ownerType, property.DeclaringType))
        {
            throw new UnsupportedConstructException("access: member of a generic type reached through a base");
        }

        var holder = opened ?? (receiver is null ? SelfHolder(read) : Holder(receiver));
        return GetterCall(read, property, holder, type);
    }

    private GetProperty GetterCall(object origin, Property property, Operand holder, IMistType type)
    {
        var target = ProgramFacts.Resolve(MemberBody.Getter(property, holder.Type), OnSelf(holder) ? facts.Writer : null);
        return new GetProperty(origin, target, holder, type);
    }

    private static bool Static(object member)
    {
        return member is Field { Modifiers.IsStatic: true } or Property { Modifiers.IsStatic: true };
    }

    private Operand SelfHolder(object? origin)
    {
        return ClassOf(self!.Type) == TypeClass.Value ? new LocalPlace(origin, self) : new LocalValue(origin, self);
    }

    private Operand Holder(Expression receiver, bool retain = false, bool? address = null)
    {
        var type = TypeOf(receiver);
        if(!OptionalUnionIsUnit(type))
        {
            _ = Supported(type, "receiver");
        }

        var plan = facts.Content.Location(receiver);
        if(!(address ?? plan.ReceiverByAddress) || ClassOf(type) == TypeClass.Primitive)
        {
            var value = Value(receiver);
            return retain ? Snapshot(value) : value;
        }

        if(Acquire(plan, retain: retain) is { } place)
        {
            MarkOwnership(receiver);
            return place;
        }

        var temporary = Temporary(type, receiver);
        Emit(new Declare(receiver, temporary, Lower(receiver)));
        return new LocalPlace(receiver, temporary);
    }

    private static bool SupportedAccess(object site)
    {
        return site is BackingFieldReferenceExpression or FieldReferenceExpression or PropertyReferenceExpression
            or MemberAccessExpression { MovesReceiver: false };
    }
}