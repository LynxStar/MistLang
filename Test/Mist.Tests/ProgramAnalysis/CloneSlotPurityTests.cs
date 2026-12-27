using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.CloneFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed partial class CloneSlotPurityTests
{
    private readonly CloneFragments f = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConstrainedCallReadsEveryExplicitImplementationsPublishedPromise(bool pure)
    {
        var box = Class("Box");
        box.BaseAbstractTypes.Add(f.ClonableOf(box));
        _ = Method(box, "Clone", box, null, Public with { IsPure = true });
        var other = Class("Other");
        other.BaseAbstractTypes.Add(f.ClonableOf(other));
        _ = Method(other, "Clone", other, null, Public with { IsPure = pure });
        var (scope, parameter, invocation) = Through();

        var findings = Judge([f.Clonable, box, other], [Closing(scope, parameter, box)], [(invocation, scope)], invocation);

        if(pure)
        {
            Assert.Empty(findings);
        }
        else
        {
            var failure = Assert.Single(findings);
            Assert.Equal("MIST0139", failure.Descriptor.Number.Value);
            var message = DiagnosticRenderer.Render(failure.Descriptor, [.. failure.Args]);
            Assert.Contains("Probe.Other.Clone", message, StringComparison.Ordinal);
            Assert.Contains("explicit implementation", message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void AnUnresolvedDispatchKeepsCompatibleDerivedImplementations(bool hasDispatch, bool incompatible, bool generic)
    {
        var derived = Derived(generic);
        var (scope, parameter, invocation) = Through();
        var external = new MethodScope(f.Probe.Scope);
        var argument = new TypeParameter("U", 0, external, f.Probe);
        argument.ConstraintsList.Add(new TypeConstraint(f.ClonableOf(argument)));
        if(incompatible)
        {
            argument.ConstraintsList.Add(new TypeConstraint(Class("Other")));
        }

        MemberClosing[] closings = hasDispatch ? [Closing(scope, parameter, argument)] : [];
        var findings = Judge([f.Clonable, derived], closings, [(invocation, scope)], invocation);
        if(!hasDispatch || incompatible)
        {
            Assert.Empty(findings);
        }
        else
        {
            var failure = Assert.Single(findings);
            Assert.Equal("MIST0139", failure.Descriptor.Number.Value);
            var message = DiagnosticRenderer.Render(failure.Descriptor, [.. failure.Args]);
            Assert.Contains("Probe.Derived.Clone", message, StringComparison.Ordinal);
            Assert.Contains("dispatch unresolved because type argument 'U' is open", message, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AutomaticConformanceContributesWhenAForwardedTypeArgumentReachesIt(bool reached)
    {
        var derived = Derived();
        var (scope, parameter, invocation) = Through();
        var forwarding = new MethodScope(f.Probe.Scope);
        var outer = new TypeParameter("U", 0, forwarding, f.Probe);
        var closing = Closing(forwarding, outer, derived);
        MemberClosing[] closings = reached ? [Closing(scope, parameter, outer, new BodyScope(forwarding)), closing] : [closing];

        var findings = Judge([f.Clonable, derived], closings, [(invocation, scope)], invocation);

        if(reached)
        {
            var failure = Assert.Single(findings);
            var message = DiagnosticRenderer.Render(failure.Descriptor, [.. failure.Args]);
            Assert.Contains("Probe.Derived.Clone", message, StringComparison.Ordinal);
            Assert.Contains("established dispatch", message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyTheBoundSlotCallReachesTheDerivedCloneOfAnAbstractType(bool dispatched)
    {
        var derived = Derived();
        var box = Class("Box");
        box.BaseAbstractTypes.Add(f.ClonableOf(box));
        _ = Method(box, "Clone", box, null, Public with { IsPure = true });
        var (scope, parameter, invocation) = Through();
        var abstractType = f.ClonableOf(derived);
        var typeValue = new TypeReferenceExpression(HandBuiltModel.Node(), abstractType);
        var abstractCall = Call(f.Slot, Ref(new LocalVariable("seed", abstractType)), 20);
        (object, Scope?)[] nodes = dispatched ? [(invocation, scope), (typeValue, null), (abstractCall, null)] : [(invocation, scope), (typeValue, null)];

        var findings = Judge([f.Clonable, box, derived], [Closing(scope, parameter, box)], nodes, invocation);

        if(dispatched)
        {
            var failure = Assert.Single(findings);
            Assert.Contains("Probe.Derived.Clone", DiagnosticRenderer.Render(failure.Descriptor, [.. failure.Args]), StringComparison.Ordinal);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Fact]
    public void ABaseConstructorCanDispatchThroughAnAllocatedTypesGenericBase()
    {
        var derived = Derived();
        var holder = Class("Holder");
        var parameter = new TypeParameter("U", 0, holder.Scope, holder);
        holder.TypeParametersList.Add(parameter);
        parameter.ConstraintsList.Add(new TypeConstraint(f.ClonableOf(parameter)));
        holder.ConstructorsList.Clear();
        var basis = new Constructor(holder.Name, holder, [], Public) { DeclaringType = holder, Scope = new MethodScope(holder.Scope) };
        holder.ConstructorsList.Add(basis);
        var subclass = Class("DerivedHolder");
        subclass.BaseType = f.Model.Interner.GetOrCreateConstructedType(holder, [derived]);
        var constructorCall = Call(f.Slot, Ref(new LocalVariable("seed", parameter)), 20);
        var (scope, _, invocation) = Through();

        var findings = Judge([f.Clonable, derived], [], [(invocation, scope), (constructorCall, basis.Scope), (New(subclass), null)], invocation);

        var failure = Assert.Single(findings);
        Assert.Contains("Probe.Derived.Clone", DiagnosticRenderer.Render(failure.Descriptor, [.. failure.Args]), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, true, true)]
    public void ADefaultInitializedGenericReceiverOnlyClosesTheAbstractMethodItDispatches(bool callsCopy, bool forwarded, bool impure)
    {
        var derived = Derived();
        var box = Class("Box");
        box.BaseAbstractTypes.Add(f.ClonableOf(box));
        _ = Method(box, "Clone", box, null, Public with { IsPure = true });
        var copier = new AbstractType("Copier<>", "Probe", f.Probe.Scope, null, null);
        var abstractParameter = new TypeParameter("T", 0, copier.Scope, copier);
        copier.TypeParametersList.Add(abstractParameter);
        var slot = AddMethod(copier, "Copy", abstractParameter, Public, new Parameter("seed", abstractParameter));
        var size = AddMethod(copier, "Size", f.Int, Public);
        var holder = new StructType("Holder<>", "Probe", f.Probe.Scope, null, null);
        var parameter = new TypeParameter("T", 0, holder.Scope, holder);
        holder.TypeParametersList.Add(parameter);
        holder.BaseAbstractTypes.Add(f.Model.Interner.GetOrCreateConstructedType(copier, [parameter]));
        var copy = AddMethod(holder, "Copy", parameter, Public, new Parameter("seed", parameter));
        _ = AddMethod(holder, "Size", f.Int, Public);
        var copyBody = Call(f.Slot, Ref(new LocalVariable("seed", parameter)), 20);
        var concrete = f.Model.Interner.GetOrCreateConstructedType(holder, [derived]);
        var value = new DefaultExpression(HandBuiltModel.Node(), concrete);
        var forwarder = new MethodScope(f.Probe.Scope);
        var argument = new TypeParameter("U", 0, forwarder, f.Probe);
        var seed = forwarded ? (IMistType)argument : derived;
        var receiver = Ref(new LocalVariable("holder", f.Model.Interner.GetOrCreateConstructedType(copier, [seed])));
        var dispatch = callsCopy ? Call(slot, receiver, 30, Ref(new LocalVariable("seed", seed))) : Call(size, receiver, 30);
        var (scope, _, invocation) = Through();
        MemberClosing[] closings = forwarded ? [Closing(forwarder, argument, impure ? derived : box)] : [];

        var findings = Judge([f.Clonable, box, derived], closings,
            [(invocation, scope), (copyBody, copy.Scope), (value, null), (dispatch, forwarded ? forwarder : null)], invocation);

        if(callsCopy && impure)
        {
            var failure = Assert.Single(findings);
            Assert.Equal("MIST0139", failure.Descriptor.Number.Value);
            Assert.Contains("Probe.Derived.Clone", DiagnosticRenderer.Render(failure.Descriptor, [.. failure.Args]), StringComparison.Ordinal);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Fact]
    public void AnUnrelatedStaticClosingDoesNotCloseAnInstanceCloneCall()
    {
        var derived = Derived();
        var pure = Class("Box");
        pure.BaseAbstractTypes.Add(f.ClonableOf(pure));
        _ = Method(pure, "Clone", pure, null, Public with { IsPure = true });
        var holder = Class("Holder");
        var parameter = new TypeParameter("T", 0, holder.Scope, holder);
        holder.TypeParametersList.Add(parameter);
        var copy = AddMethod(holder, "Copy", parameter, Public, new Parameter("seed", parameter));
        var count = AddMethod(holder, "Count", f.Int, Public with { IsStatic = true });
        var copyBody = Call(f.Slot, Ref(new LocalVariable("seed", parameter)), 20);
        var (scope, through, invocation) = Through();

        var findings = Judge([f.Clonable, pure, derived],
            [Closing(scope, through, pure), Closing(count.Scope, parameter, derived)],
            [(invocation, scope), (copyBody, copy.Scope)], invocation);

        Assert.Empty(findings);
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, true, false)]
    [InlineData(true, true, true, true)]
    [InlineData(true, true, false, true)]
    public void APropertyAccessCarriesItsReceiverClosingIntoTheSelectedAccessor(bool throughAbstract, bool impure, bool cloneInSetter, bool writes)
    {
        var derived = Derived();
        var box = PureBox();
        var copier = new AbstractType("Copier<>", "Probe", f.Probe.Scope, null, null);
        var slotParameter = new TypeParameter("T", 0, copier.Scope, copier);
        copier.TypeParametersList.Add(slotParameter);
        var slot = AddProperty(copier, "Item", slotParameter);
        var holder = Class("Holder");
        var parameter = new TypeParameter("T", 0, holder.Scope, holder);
        holder.TypeParametersList.Add(parameter);
        holder.BaseAbstractTypes.Add(f.Model.Interner.GetOrCreateConstructedType(copier, [parameter]));
        var item = AddProperty(holder, "Item", parameter);
        var copy = Call(f.Slot, Ref(new LocalVariable("seed", parameter)), 20);
        var seed = impure ? derived : box;
        var concreteType = f.Model.Interner.GetOrCreateConstructedType(holder, [seed]);
        var abstractType = f.Model.Interner.GetOrCreateConstructedType(copier, [seed]);
        var receiverType = throughAbstract ? abstractType : concreteType;
        var property = throughAbstract ? slot : item;
        var access = new MemberAccessExpression(HandBuiltModel.Node(), Ref(new LocalVariable("holder", receiverType)), property.Name,
            seed, member: new PropertyResult(property, receiverType, []));
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), access, Ref(new LocalVariable("value", seed)), seed);
        var (scope, through, invocation) = Through();
        var closing = new MemberClosing(property.Scope!, TypeSubstitution.ForParameters([throughAbstract ? slotParameter : parameter], [seed]), access.Node);
        var accessor = cloneInSetter ? item.Setter! : item.Getter!;
        (object, Scope?)[] accessNodes = writes ? [(assignment, null), (access, null)] : [(access, null)];

        var findings = Judge([f.Clonable, box, derived], [Closing(scope, through, box), closing],
            [(copy, item.Scope), .. accessNodes, (Default(holder, seed), null), (invocation, scope)], invocation,
            new Dictionary<object, PropertyAccessor> { [copy] = accessor });

        AssertClonePurity(findings, impure && cloneInSetter == writes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SuccessiveAbstractCallsCarryTheOuterReceiverClosing(bool impure)
    {
        var derived = Derived();
        var box = PureBox();
        var copier = new AbstractType("Copier<>", "Probe", f.Probe.Scope, null, null);
        var copyParameter = new TypeParameter("T", 0, copier.Scope, copier);
        copier.TypeParametersList.Add(copyParameter);
        var copySlot = AddMethod(copier, "Copy", f.Int, Public);
        var holder = Class("Holder");
        var holderParameter = new TypeParameter("T", 0, holder.Scope, holder);
        holder.TypeParametersList.Add(holderParameter);
        holder.BaseAbstractTypes.Add(f.Model.Interner.GetOrCreateConstructedType(copier, [holderParameter]));
        var copy = AddMethod(holder, "Copy", f.Int, Public);
        var cloneCall = Call(f.Slot, Ref(new LocalVariable("seed", holderParameter)), 20);

        var forwarder = new AbstractType("Forwarder<>", "Probe", f.Probe.Scope, null, null);
        var forwardParameter = new TypeParameter("T", 0, forwarder.Scope, forwarder);
        forwarder.TypeParametersList.Add(forwardParameter);
        var runSlot = AddMethod(forwarder, "Run", f.Int, Public);
        var relay = Class("Relay");
        var relayParameter = new TypeParameter("T", 0, relay.Scope, relay);
        relay.TypeParametersList.Add(relayParameter);
        relay.BaseAbstractTypes.Add(f.Model.Interner.GetOrCreateConstructedType(forwarder, [relayParameter]));
        var run = AddMethod(relay, "Run", f.Int, Public);
        var innerType = f.Model.Interner.GetOrCreateConstructedType(copier, [relayParameter]);
        var innerCall = Call(copySlot, Ref(new LocalVariable("copier", innerType)), 30);
        var seed = impure ? derived : box;
        var outerType = f.Model.Interner.GetOrCreateConstructedType(forwarder, [seed]);
        var outerCall = Call(runSlot, Ref(new LocalVariable("relay", outerType)), 40);
        var (scope, through, invocation) = Through();

        var findings = Judge([f.Clonable, box, derived],
            [Closing(scope, through, box),
                new MemberClosing(runSlot.Scope!, TypeSubstitution.ForParameters([forwardParameter], [seed]), outerCall.Node)],
            [(cloneCall, copy.Scope), (innerCall, run.Scope), (outerCall, null), (invocation, scope),
                (Default(holder, derived), null), (Default(holder, box), null), (Default(relay, seed), null)], invocation);

        AssertClonePurity(findings, impure);
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    [InlineData(true, true, false)]
    public void AnIndexAccessClosesOnlyTheAccessorItUses(bool throughAbstract, bool cloneInSetter, bool writes)
    {
        var derived = Derived();
        var box = PureBox();
        var (copier, slotParameter, holder, parameter) = GenericCopier();
        var copy = Call(f.Slot, Ref(new LocalVariable("seed", parameter)), 20);
        var slot = AddIndexer(copier, slotParameter, new PropertyAccessor(), new PropertyAccessor());
        var indexer = AddIndexer(holder, parameter,
            new PropertyAccessor { ExpressionBody = cloneInSetter ? null : copy },
            new PropertyAccessor { ExpressionBody = cloneInSetter ? copy : null });
        var selected = throughAbstract ? slot : indexer;
        var receiver = Ref(new LocalVariable("holder", Closed(throughAbstract ? copier : holder, derived)));
        var index = Ref(new LocalVariable("index", f.Int));
        var access = new IndexExpression(HandBuiltModel.Node(), receiver, index, derived) { Indexer = selected };
        var use = writes ? new AssignmentExpression(HandBuiltModel.Node(), access, Ref(new LocalVariable("value", derived)), derived)
            : (Expression)access;
        var closing = new MemberClosing(selected.Scope!, TypeSubstitution.ForParameters([throughAbstract ? slotParameter : parameter], [derived]), access.Node);

        JudgeAccessor(derived, box, holder, indexer, copy, use, closing, impure: writes == cloneInSetter);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void APropertyPatternClosesItsBoundGetter(bool throughAbstract)
    {
        var derived = Derived();
        var box = PureBox();
        var (copier, slotParameter, holder, parameter) = GenericCopier();
        var copy = Call(f.Slot, Ref(new LocalVariable("seed", parameter)), 20);
        var slot = AddProperty(copier, "Item", slotParameter);
        var property = AddProperty(holder, "Item", parameter);
        property.Getter!.ExpressionBody = copy;
        var selected = throughAbstract ? slot : property;
        var receiverType = Closed(throughAbstract ? copier : holder, derived);
        var receiver = Ref(new LocalVariable("holder", receiverType));
        var part = new CatchAllPattern(HandBuiltModel.Node(), derived, new LocalVariable("copy", derived));
        var subpattern = new PropertySubpattern(HandBuiltModel.Node(), selected.Name, part, derived, new PropertyResult(selected, receiverType, []));
        var pattern = new PropertyPattern(HandBuiltModel.Node(), receiverType, [subpattern]);
        var use = new IsPatternExpression(HandBuiltModel.Node(), receiver, pattern, new StructType("Boolean", "Standard", null, null, null));
        var closing = new MemberClosing(selected.Scope!, TypeSubstitution.ForParameters([throughAbstract ? slotParameter : parameter], [derived]), subpattern.Node);

        JudgeAccessor(derived, box, holder, property, copy, use, closing, impure: true);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AnExtensionPropertyReadCarriesItsClosingIntoTheGetter(bool impureReceiver, bool writes)
    {
        var derived = Derived();
        var box = PureBox();
        var block = new ExtensionBlock("self", "Probe", new ExtensionScope(f.Probe.Scope), null);
        var parameter = ExtensionSignatureFragments.Parameter(block, "T");
        var self = new LocalVariable("self", f.ClonableOf(parameter)) { IsReceiver = true };
        var copy = Call(f.Slot, Ref(self), 20);
        var property = new Property("Copy", parameter, Public)
        {
            DeclaringBlock = block,
            Scope = new MemberScope(block.Scope),
            Getter = new PropertyAccessor { ExpressionBody = copy },
            Setter = new PropertyAccessor(),
        };
        block.PropertiesList.Add(property);

        var argument = impureReceiver ? derived : box;
        var receiver = Ref(new LocalVariable("seed", f.ClonableOf(argument)));
        var substitution = TypeSubstitution.ForParameters([parameter], [argument]);
        var access = new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), receiver, property, block.CarrierName, argument)
        {
            Block = block,
            BlockClosing = substitution,
        };
        var use = writes
            ? new AssignmentExpression(HandBuiltModel.Node(), access, Ref(new LocalVariable("value", argument)), argument)
            : (Expression)access;
        var closing = new MemberClosing(property.Scope, substitution, access.Node);
        var (_, _, invocation) = Through();
        SourceRoot[] bodies =
        [
            new(copy, null, MistAssembly.Synthetic, property),
            new(use, null, MistAssembly.Synthetic, null),
            new(New(argument), null, MistAssembly.Synthetic, null),
        ];
        var findings = Judge([f.Clonable, box, derived], invocation, () =>
            CloneDispatch.OfBodies(new FlowGraphs(), bodies, body => body.ScopedNodes(), [closing], []));

        AssertClonePurity(findings, impureReceiver && !writes);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void AResolvedObjectInitializerClosesOnlyItsSetter(bool cloneInSetter, bool targetFailed)
    {
        var derived = Derived();
        var box = PureBox();
        var (_, _, holder, parameter) = GenericCopier();
        var copy = Call(f.Slot, Ref(new LocalVariable("seed", parameter)), 20);
        var property = AddProperty(holder, "Item", parameter);
        (cloneInSetter ? property.Setter! : property.Getter!).ExpressionBody = copy;

        var created = Closed(holder, derived);
        var value = Ref(new LocalVariable("seed", derived));
        var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), property.Name, value, derived,
            member: new PropertyResult(property, created, []))
        {
            IsTargetFailed = targetFailed,
        };
        var use = new NewExpression(HandBuiltModel.Node(), created, [], holder.ConstructorsList[0], [entry], []);
        var closing = new MemberClosing(property.Scope!, TypeSubstitution.ForParameters([parameter], [derived]), entry.Node);

        JudgeAccessor(derived, box, holder, property, copy, use, closing, impure: cloneInSetter && !targetFailed);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConstrainedReceiverUsesItsClosedTypeBeyondTheAbstractBound(bool impure)
    {
        var derived = Derived();
        var box = PureBox();
        var copier = new AbstractType("Copier", "Probe", f.Probe.Scope, null, null);
        var slot = AddMethod(copier, "Copy", f.Int, Public);
        var holder = Class("Holder");
        var parameter = new TypeParameter("T", 0, holder.Scope, holder);
        holder.TypeParametersList.Add(parameter);
        holder.BaseAbstractTypes.Add(copier);
        var copy = AddMethod(holder, "Copy", f.Int, Public);
        var clone = Call(f.Slot, Ref(new LocalVariable("seed", parameter)), 20);

        var forward = new MethodScope(f.Probe.Scope);
        var receiver = new TypeParameter("C", 0, forward, f.Probe);
        receiver.ConstraintsList.Add(new TypeConstraint(copier));
        var call = Call(slot, Ref(new LocalVariable("copier", receiver)), 30);
        var (scope, through, invocation) = Through();

        var findings = Judge([f.Clonable, box, derived],
            [Closing(scope, through, box), Closing(forward, receiver, Closed(holder, impure ? derived : box))],
            [(invocation, scope), (clone, copy.Scope), (call, forward), (Default(holder, derived), null), (Default(holder, box), null)],
            invocation);

        AssertClonePurity(findings, impure);
    }

    private (AbstractType Copier, TypeParameter SlotParameter, ClassType Holder, TypeParameter Parameter) GenericCopier()
    {
        var copier = new AbstractType("Copier<>", "Probe", f.Probe.Scope, null, null);
        var slotParameter = new TypeParameter("T", 0, copier.Scope, copier);
        copier.TypeParametersList.Add(slotParameter);
        var holder = Class("Holder");
        var parameter = new TypeParameter("T", 0, holder.Scope, holder);
        holder.TypeParametersList.Add(parameter);
        holder.BaseAbstractTypes.Add(Closed(copier, parameter));
        return (copier, slotParameter, holder, parameter);
    }

    private void JudgeAccessor(ClassType derived, ClassType box, ClassType holder, object accessorOwner, InvocationExpression clone,
        Expression use, MemberClosing closing, bool impure)
    {
        var (_, _, invocation) = Through();
        SourceRoot[] bodies =
        [
            new(clone, holder, MistAssembly.Synthetic, accessorOwner),
            new(use, null, MistAssembly.Synthetic, null),
            new(Default(holder, derived), null, MistAssembly.Synthetic, null),
        ];
        var findings = Judge([f.Clonable, box, derived], invocation, () =>
            CloneDispatch.OfBodies(new FlowGraphs(), bodies, body => body.ScopedNodes(), [closing], []));

        AssertClonePurity(findings, impure);
    }

    private Indexer AddIndexer(MemberType owner, IMistType type, PropertyAccessor getter, PropertyAccessor setter)
    {
        var indexer = new Indexer(type, [new Parameter("index", f.Int)], Public)
        {
            DeclaringType = owner,
            Scope = new MemberScope(owner.Scope),
            Getter = getter,
            Setter = setter,
        };
        owner.IndexersList.Add(indexer);
        return indexer;
    }

    private static Property AddProperty(MemberType owner, string name, IMistType type)
    {
        var property = new Property(name, type, Public)
        {
            DeclaringType = owner,
            Scope = new MemberScope(owner.Scope),
            Getter = new PropertyAccessor(),
            Setter = new PropertyAccessor(),
        };
        owner.PropertiesList.Add(property);
        return property;
    }

    private DefaultExpression Default(MemberType owner, IMistType argument)
    {
        return new DefaultExpression(HandBuiltModel.Node(), Closed(owner, argument));
    }

    private ConstructedType Closed(MemberType owner, IMistType argument)
    {
        return f.Model.Interner.GetOrCreateConstructedType(owner, [argument]);
    }

    private ClassType PureBox()
    {
        var box = Class("Box");
        box.BaseAbstractTypes.Add(f.ClonableOf(box));
        _ = Method(box, "Clone", box, null, Public with { IsPure = true });
        return box;
    }

    private static void AssertClonePurity(Finding[] findings, bool impure)
    {
        if(impure)
        {
            var failure = Assert.Single(findings);
            Assert.Equal("MIST0139", failure.Descriptor.Number.Value);
            Assert.Contains("Probe.Derived.Clone", DiagnosticRenderer.Render(failure.Descriptor, [.. failure.Args]), StringComparison.Ordinal);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    private static Method AddMethod(MemberType owner, string name, IMistType returns, MemberModifiers modifiers, params Parameter[] parameters)
    {
        var method = new Method(name, returns, [.. parameters], modifiers) { DeclaringType = owner, Scope = new MethodScope(owner.Scope) };
        owner.MethodsList.Add(method);
        return method;
    }

    private ClassType Derived(bool generic = false)
    {
        var derived = Class("Derived");
        IMistType self = derived;
        if(generic)
        {
            var parameter = new TypeParameter("T", 0, derived.Scope, derived);
            derived.TypeParametersList.Add(parameter);
            self = Closed(derived, parameter);
        }

        var conformance = f.ClonableOf(self);
        derived.BaseAbstractTypes.Add(conformance);
        derived.DerivedCloneConformance = conformance;
        derived.DerivedClone = new Method("Clone", self, [], Public) { DeclaringType = derived, IsDerivedClone = true };
        return derived;
    }

    private static MemberClosing Closing(Scope target, TypeParameter parameter, IMistType argument, Scope? boundIn = null)
    {
        return new MemberClosing(target, TypeSubstitution.ForParameters([parameter], [argument]), HandBuiltModel.Node(), boundIn);
    }

    private (Scope Scope, TypeParameter Parameter, InvocationExpression Invocation) Through()
    {
        var scope = new MethodScope(f.Probe.Scope);
        var parameter = new TypeParameter("T", 0, scope, f.Probe);
        parameter.ConstraintsList.Add(new TypeConstraint(f.ClonableOf(parameter)));
        var seed = new LocalVariable("seed", parameter) { Parameter = new Parameter("seed", parameter) };
        return (scope, parameter, Call(f.Slot, Ref(seed), 12));
    }

    private Finding[] Judge(MistType[] types, MemberClosing[] closings, (object Node, Scope? Scope)[] nodes, InvocationExpression invocation,
        IReadOnlyDictionary<object, PropertyAccessor>? accessors = null)
    {
        return Judge(types, invocation, () => CloneDispatch.Of(CloneDerivation.Empty, nodes, closings, accessors, candidates: types.OfType<ConcreteType>()));
    }

    private Finding[] Judge(MistType[] types, InvocationExpression invocation, Func<ImmutableDictionary<ConcreteType, CloneDispatch.Evidence>> dispatch)
    {
        var program = new AnalysisScope(types, [], [], []) { DerivedCloneDispatch = new(dispatch) };
        var inference = new PurityInference(new FlowGraphs(), program, f.Model.Interner);
        return [.. PurityJudge.Judge(invocation, ScopeKind.Pure, ScopeDescription.Of(ScopeKind.Pure, null),
            new Origins(new FlowGraphs(), invocation, null, ScopeKind.Pure), inference.Of, inference.RefusingCloneImplementation)];
    }
}