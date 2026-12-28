using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter.Steps;

internal sealed partial class BodyLowering
{
    private sealed record AccessTarget(Operand? Holder, IReadOnlyList<LoweredArgument>? Indices, MethodKey? Getter, MethodKey? Setter)
    {
        public List<LoweredArgument> Keys { get; init; } = [];

        public Operation Read(object? site, IMistType type)
        {
            if(Keys.Count > 0)
            {
                return new Call(site, Getter!, null, Keys, type);
            }

            return Indices is null ? new GetProperty(site, Getter!, Holder, type) : new Call(site, Getter!, Holder, Indices, type);
        }

        public Call Store(object site, Operand value)
        {
            var method = Setter!.Declaration;
            var input = new LoweredArgument(value, ArgumentPassing.Value, method.ParametersList[^1], value.Type);
            return new Call(site, Setter, Holder, Indices is null ? [input, .. Keys] : [.. Indices, input], method.ReturnType);
        }
    }

    private sealed record WriteTarget(IMistType Type, Place? Storage, AccessTarget? Access)
    {
        public Operation Read(object? site)
        {
            return Storage is null ? Access!.Read(site, Type) : new Read(site, Storage);
        }

        public LoweredStatement Store(object site, Operand value)
        {
            return Storage is null ? new Evaluate(site, Access!.Store(site, value)) : new Store(site, Storage, value);
        }
    }

    private Operation InitializeMembers(StepScope frame, StepContent content, Operation construction)
    {
        if(!content.HasEntries)
        {
            return construction;
        }

        var instance = Capture(construction);
        var receiver = Reached(instance);
        foreach(var action in content.Construction.Where(action => action.Phase == ConstructionPhase.Entry))
        {
            var entry = facts.Content.Of(action.Site);
            if(entry.Runs is [{ Kind: RunKind.Call, Member: Method add } run])
            {
                if(add.Modifiers.IsStatic || add.TypeParametersList.Count > 0 || add.ContextBindingsList.Count > 0)
                {
                    throw new UnsupportedConstructException("construction: initializer Add with a closing or context");
                }

                var key = ProgramFacts.Resolve(new MethodKey(add, TypeClasses.Unaliased(receiver.Type), []), null);
                Emit(new Evaluate(action.Site, new Call(action.Site, key, receiver, Inputs(frame, run, null), key.Close(values: facts.Values).Result)));
                continue;
            }

            if(entry.Writes is not [{ Kind: WriteKind.Initialize, Incoming: { } input, Destination: var target }])
            {
                throw new UnsupportedConstructException("construction: initializer block");
            }

            var value = Hold(Entering(frame, input, facts.Values.Canonical(target.Type)));
            if(entry.Runs is [{ Kind: RunKind.Set, Member: Property property }])
            {
                var setter = MemberBody.Setter(property, receiver.Type, facts.Unit!);
                Emit(new Evaluate(action.Site, new AccessTarget(receiver, null, null, setter).Store(action.Site, value)));
            }
            else if(target.Member is Field field)
            {
                Emit(new Store(action.Site, new MemberPlace(action.Site, receiver, field, value.Type), value));
            }
            else
            {
                throw new UnsupportedConstructException("construction: initializer block");
            }
        }

        return new Copy(construction.Origin, instance);
    }

    private WriteTarget? Destination(StepScope frame, FlowWrite write)
    {
        var plan = write.Destination;
        if(plan.Access == Acquisition.Accessor && !plan.Conditional)
        {
            var use = facts.Content.Accessors(plan, write);
            if(use.Set is not null && (write.OldRead is null || use.Get is not null))
            {
                return new WriteTarget(TypeOf(plan.Source), null, PrepareAccess(frame, plan, use));
            }

            return null;
        }

        var storage = Acquire(frame, plan, retain: true) ?? IndexedCopy(frame, plan);
        if(write.Kind == WriteKind.Assign && plan.Source is not BackingFieldReferenceExpression
            && storage is MemberPlace { Property: { } property } member && MemberBody.ReplacesStorage(property, member.Holder.Type))
        {
            var setter = ResolveAccessor(MemberBody.Setter(property, member.Holder.Type, facts.Unit!), member.Holder);
            return new WriteTarget(storage.Type, null, new AccessTarget(member.Holder, null, null, setter));
        }

        return storage is null ? null : new WriteTarget(storage.Type, storage, null);
    }

    private Operation AccessorRead(StepScope frame, FlowPlace plan, IMistType type, Operand? opened = null)
    {
        var use = facts.Content.Accessors(plan);
        if(use.Get is null)
        {
            throw new UnsupportedConstructException("access without a getter");
        }

        return PrepareAccess(frame, plan, use, opened).Read(plan.Source, type);
    }

    private MethodKey ResolveAccessor(MethodKey key, Operand? holder, MemberRun? run = null)
    {
        var writer = OnSelf(holder) ? facts.Writer : null;
        var context = run?.Site is IndexExpression { ParameterTypes: not null } ? run.Closing : writer is null ? null : facts.Closing;
        return ProgramFacts.Resolve(key, writer, context);
    }

    private AccessTarget PrepareAccess(StepScope frame, FlowPlace plan, AccessorUse use, Operand? opened = null)
    {
        var run = use.Get ?? use.Set!;
        var member = run.Member!;
        if((member is Property && !SupportedAccess(plan.Site)) || (member is Indexer && plan.Site is not IndexExpression { Slice: null }))
        {
            throw new UnsupportedConstructException("access: dependent captures");
        }

        Operand? holder = null;
        IReadOnlyList<LoweredArgument>? indices = null;
        void receive()
        {
            if(opened is null && plan.Receiver is null && Self is null)
            {
                throw new UnsupportedConstructException("call: instance member without a receiver");
            }

            holder = opened ?? (plan.Receiver is { } receiver ? Holder(frame, receiver, retain: true, plan.ReceiverStorage) : SelfHolder(plan.Site));
        }

        void read(int _, BoundInput input)
        {
            if(input.Role == InputRole.SetterValue)
            {
                return;
            }

            if(use.Offset is { } offset)
            {
                var position = offset.Compute(distance => Snapshot(Value(frame, distance ?? throw new UnsupportedConstructException("indexer: computed Index"))),
                    count => Hold(GetterCall(plan.Site, count, holder!, facts.Integer)),
                    (kind, left, right) => Hold(new BinaryOperation(plan.Site, kind, left, right, facts.Integer)));
                indices = [new LoweredArgument(position, ProgramFacts.Transport(input.Mode), input.Formal, facts.Integer)];
                return;
            }

            if(input.Source is null || input.Mode is InputMode.Open or InputMode.Output or InputMode.Clone)
            {
                throw new UnsupportedConstructException("indexer: unbound, output or cloned index");
            }

            var argument = ReadInput(frame, input);
            indices = [new LoweredArgument(argument.Value, ProgramFacts.Transport(input.Mode), input.Formal, argument.Slot)];
        }

        ReadCaptures(frame, facts.Content.Of(plan.Site));
        if(run.Site is IndexExpression { ParameterTypes: not null })
        {
            indices = Inputs(frame, run, receive);
        }
        else
        {
            run.Follow(receive, read, (_, _) => { });
        }

        var owner = holder?.Type ?? StaticHolder(DeclaringOf(member), plan.Receiver, "access");
        member = ProgramFacts.Accessor(member, plan.Receiver, owner);
        MethodKey? getter = null;
        MethodKey? setter = null;
        if(use.Get is not null)
        {
            getter = ResolveAccessor(member is Property property ? MemberBody.Getter(property, owner)
                : MemberBody.Index((Indexer)member, owner), holder, run);
        }

        if(use.Set is not null)
        {
            setter = ResolveAccessor(MemberBody.Setter(member, owner, facts.Unit!), holder, run);
        }

        return new AccessTarget(holder, indices, getter is null ? null : duties.Receiving(getter, run), setter is null ? null : duties.Receiving(setter, run))
        {
            Keys = holder is null ? ClosingArguments(plan.Site, owner, WrittenOwner(plan.Receiver)) : [],
        };
    }
}