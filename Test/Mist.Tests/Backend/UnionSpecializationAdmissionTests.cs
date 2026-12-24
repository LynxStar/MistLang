using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class UnionSpecializationAdmissionTests
{
    private const int BlockOffset = 4;

    private const int MethodOffset = 20;

    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly HandBuiltModel built = new();

    [Theory]
    [InlineData(ByRefDirection.None, false, "scalar", null, false)]
    [InlineData(ByRefDirection.Ref, false, "scalar", null, true)]
    [InlineData(ByRefDirection.In, false, "scalar", null, true)]
    [InlineData(ByRefDirection.None, true, "scalar", null, true)]
    [InlineData(ByRefDirection.Ref, false, "tuple", null, true)]
    [InlineData(ByRefDirection.None, false, "tuple", null, true)]
    [InlineData(ByRefDirection.None, false, "callbackParameter", null, true)]
    [InlineData(ByRefDirection.None, false, "callbackResult", null, true)]
    [InlineData(ByRefDirection.Ref, false, "scalar", TypeParameterConstraintKind.Struct, false)]
    [InlineData(ByRefDirection.Ref, false, "scalar", TypeParameterConstraintKind.Class, false)]
    public void OptionalAssociatedStorageSpecializesWhenItsSignatureNeedsTheFillersKind(
        ByRefDirection direction, bool refReturn, string position, TypeParameterConstraintKind? kind, bool expected)
    {
        var helpers = HandBuiltModel.Class("Helpers");
        var application = AppliedSlot(helpers.Scope);
        var slot = application.Slot;
        slot.ConstraintsList.Add(new TypeConstraint(new AbstractType("IValue", "Probe", new Scope(null), null, null)));
        if(kind is { } known)
        {
            slot.ConstraintsList.Add(new KeywordConstraint(known));
        }

        var receiver = application.Receiver;
        var optional = built.Interner.GetOrCreateUnionType([application, built.Type("Void")]);
        var integer = built.Type("Int32");
        var shape = position switch
        {
            "tuple" => new TupleType([integer, optional]),
            "callbackParameter" => new FunctionType([optional], integer),
            "callbackResult" => new FunctionType([integer], optional),
            _ => optional,
        };
        var modifier = new ParameterModifier(direction == ByRefDirection.In, direction != ByRefDirection.None, default, direction);
        var method = new Method("Use", refReturn ? optional : built.Type("Void"), [new Parameter("held", shape, modifier)],
            Public with { IsRef = refReturn })
        { DeclaringType = helpers };
        method.TypeParametersList.Add(receiver);
        receiver.DeclaringMethod = method;
        helpers.MethodsList.Add(method);
        Register(helpers);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(expected, UnionSpecialization.Specializes(method));
    }

    // F<T>(T held) and F<T>(int held), each holding a T?
    [Theory]
    [InlineData(false, "Int32", "F__Standard_Int32__o0", "F__Standard_Int32__o1")]
    [InlineData(false, "String", "F__Standard_String", "F__Standard_String")]
    [InlineData(true, "Int32", "F__Standard_Int32__s0", "F__Standard_Int32__s1")]
    [InlineData(true, "String", "F__Standard_String", "F__Standard_String")]
    public void CopiesThatCloseToOneSignature_HaveNamesOfTheirOwn_WhichAnAnswerSharesWithItsSlot(bool dispatched, string closing, string ofParameter, string ofInteger)
    {
        var helpers = HandBuiltModel.Class("Helpers");
        var contract = new AbstractType("IHelpers", "Probe", new Scope(null), null, null);
        List<Method> named = [overload(helpers, open: true), overload(helpers, open: false)];
        if(dispatched)
        {
            helpers.BaseAbstractTypes.Add(contract);
            named.AddRange([overload(contract, open: true), overload(contract, open: false)]);
        }

        Register(contract, helpers);
        helpers.Assembly = contract.Assembly = built.Model.AddSelfAssembly("Probe");
        helpers.Assembly.CompilationUnits.Add(new CompilationUnit { SourcePath = "helpers.mist", Types = { contract, helpers } });
        foreach(var method in named)
        {
            built.Model.GenericCalls.Record(method, [built.Type(closing)]);
        }

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(dispatched ? [ofParameter, ofInteger, ofParameter, ofInteger] : [ofParameter, ofInteger],
            named.Select(method => UnionSpecialization.Name(method, [built.Type(closing)])));

        Method overload(MemberType owner, bool open)
        {
            var parameter = new TypeParameter("T", 0, owner.Scope, null);
            _ = built.Interner.GetOrCreateUnionType([parameter, built.Type("Void")]);
            var method = new Method("F", built.Type("Void"), [new Parameter("held", open ? parameter : built.Type("Int32"))], Public)
            {
                DeclaringType = owner,
                Body = owner is AbstractType ? null : HandBuiltModel.Block(),
            };
            parameter.DeclaringMethod = method;
            method.TypeParametersList.Add(parameter);
            owner.MethodsList.Add(method);
            return method;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ByValueOptionalOfAnUnappliedSlotRequiresClosedStorage(bool isReturnType)
    {
        var helpers = HandBuiltModel.Class("Helpers");
        var producer = new AbstractType("IProducer", "Probe", new Scope(null), null, null);
        var slot = new TypeSlot("Output", 0, producer.Scope, producer);
        producer.TypeSlotsList.Add(slot);
        var receiver = new TypeParameter("T", 0, helpers.Scope, null);
        receiver.ConstraintsList.Add(new TypeConstraint(producer));
        var output = new AssociatedType(receiver, slot, producer, []);
        var voidType = built.Type("Void");
        var optional = built.Interner.GetOrCreateUnionType([output, voidType]);
        var method = new Method("Use", isReturnType ? optional : voidType,
            isReturnType ? [] : [new Parameter("output", optional)], Public)
        { DeclaringType = helpers };
        method.TypeParametersList.Add(receiver);
        receiver.DeclaringMethod = method;
        helpers.MethodsList.Add(method);
        Register(producer, helpers);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.True(UnionSpecialization.Specializes(method));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheSpecializedExtensionKeepsItsBlockArgumentAndUsesTheClosedRefStorage(bool forwarded)
    {
        var unit = new CompilationUnit { SourcePath = "extensions.mist" };
        var assembly = built.Model.AddSelfAssembly("Probe");
        assembly.CompilationUnits.Add(unit);
        var holder = Generic("Holder<>", "K");
        var block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            CarrierName = "HolderExtensions",
        };
        var key = new TypeParameter("A", 0, block.Scope, null);
        block.TypeParametersList.Add(key);
        block.ResolvedReceiverType = built.Interner.GetOrCreateConstructedType(holder, [key]);
        unit.Extensions.Add(block);

        var application = AppliedSlot(block.Scope);
        var optional = built.Interner.GetOrCreateUnionType([application, built.Type("Void")]);
        var method = new Method("Use", built.Type("Void"), [new Parameter("held", optional, new ParameterModifier(false, true, default, ByRefDirection.Ref))], Public)
        { DeclaringBlock = block };
        method.TypeParametersList.Add(application.Receiver);
        application.Receiver.DeclaringMethod = method;
        block.MethodsList.Add(method);
        var boxer = HandBuiltModel.Class("Boxer");
        boxer.BaseAbstractTypes.Add(Assert.IsType<AbstractType>(application.Closing));
        var alias = new TypeAlias("Held<>", "Probe", boxer.Scope, boxer, null!)
        {
            AliasedType = new StructType("Int32", "Standard", null, null, null),
        };
        alias.TypeParametersList.Add(new TypeParameter("Item", 0, alias.Scope, alias));
        boxer.NestedTypes.Add(alias);
        var blockArgument = built.Type("String");
        var blockClosing = TypeSubstitution.ForParameters([key], [blockArgument]);

        Method bindBlock(Method source)
        {
            var boundMethod = new Method(source.Name, source.ReturnType, source.ParametersList, source.Modifiers)
            {
                DeclaringBlock = block,
                ClosedBlock = block,
                BlockClosing = blockClosing,
                SourceDeclaration = source,
            };
            boundMethod.TypeParametersList.AddRange(source.TypeParametersList);
            return boundMethod;
        }

        var bound = bindBlock(method);
        if(forwarded)
        {
            var forward = new Method("Forward", built.Type("Void"), [], Public) { DeclaringBlock = block };
            var box = new TypeParameter("U", 0, block.Scope, null) { DeclaringMethod = forward };
            forward.TypeParametersList.Add(box);
            block.MethodsList.Add(forward);
            built.Model.GenericCalls.Record(bindBlock(forward), [boxer]);
            built.Model.GenericCalls.Record(bound, [box]);
        }
        else
        {
            built.Model.GenericCalls.Record(bound, [boxer]);
        }

        var diagnostics = new DiagnosticBag();

        using var specialization = UnionSpecialization.Enter(built.Model, diagnostics);
        var writer = new CSharpWriter();
        var emitted = false;
        ExtensionBlockEmitter.Emit(block, writer, diagnostics, ref emitted);
        var (arguments, parameters) = ExtensionBlockEmitter.CallTypeArguments(bound, [boxer]);
        var name = TypeNameEmitter.SpecializedCallName(arguments, parameters, out _);

        Assert.Equal("Use__Probe_Boxer", name);
        Assert.Contains($"{name}<A>(this Probe.Holder<A> self, ref int? held)", writer.ToString());
        Assert.Equal("<string>", BodyEmitter.EmitTypeArguments(arguments, parameters));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("union", true)]
    [InlineData("construction", true)]
    [InlineData("optional", false)]
    public void AnExtensionMethodWritingAUnionOverItsOwnParameterIsEmittedPerInstantiation(string written, bool specializes)
    {
        var block = Extension();
        var method = new Method("Run", built.Type("Void"), [], Public) { DeclaringBlock = block };
        var own = new TypeParameter("T", 0, block.Scope, null) { DeclaringMethod = method };
        method.TypeParametersList.Add(own);
        block.MethodsList.Add(method);
        method.ParametersList.Add(new Parameter("value", written switch
        {
            "union" => built.Interner.GetOrCreateUnionType([own, built.Type("String")]),
            "optional" => built.Interner.GetOrCreateUnionType([own, built.Type("Void")]),
            _ => HoldingAUnion(own),
        }));
        var argument = built.Type("Boolean");
        built.Model.GenericCalls.Record(method, [argument]);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(specializes, UnionSpecialization.Specializes(method));
        Assert.Equal(specializes ? [argument] : [], UnionSpecialization.InstancesOf(method).SelectMany(arguments => arguments));
    }

    [Theory]
    [InlineData("void", null, true)]
    [InlineData("default", null, true)]
    [InlineData("conditional", null, true)]
    [InlineData("discarded", null, false)]
    [InlineData("value", null, false)]
    [InlineData("void", TypeParameterConstraintKind.Class, false)]
    [InlineData("void", TypeParameterConstraintKind.Struct, false)]
    [InlineData("void", TypeParameterConstraintKind.Type, false)]
    public void AnExtensionMethodProducingAbsenceOfItsUnconstrainedParameterIsEmittedPerInstantiation(
        string returned, TypeParameterConstraintKind? constraint, bool specializes)
    {
        var block = Extension();
        var own = new TypeParameter("T", 0, block.Scope, null);
        if(constraint is { } kind)
        {
            own.ConstraintsList.Add(kind == TypeParameterConstraintKind.Type ? new TypeConstraint(HandBuiltModel.Class("Animal")) : new KeywordConstraint(kind));
        }

        var optional = built.Interner.GetOrCreateUnionType([own, built.Type("Void")]);
        var held = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", optional));
        var access = new MemberAccessExpression(HandBuiltModel.Node(), held, "Value", optional, null, isConditional: true);
        var method = new Method("Maybe", optional, [], Public)
        {
            DeclaringBlock = block,
            Body = HandBuiltModel.Block(returned switch
            {
                "void" => new ReturnStatement(new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optional), optional),
                "default" => new ReturnStatement(new DefaultExpression(HandBuiltModel.Node(), optional), optional),
                "conditional" => new ReturnStatement(access, optional),
                "discarded" => new ExpressionStatement(new InvocationExpression(HandBuiltModel.Node(), access, [], optional, null, null)),
                _ => new ReturnStatement(held, optional),
            }),
        };
        own.DeclaringMethod = method;
        method.TypeParametersList.Add(own);
        block.MethodsList.Add(method);
        built.Model.GenericCalls.Record(method, [built.Type("Int32")]);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(specializes ? ["Int32"] : [], UnionSpecialization.InstancesOf(method).SelectMany(arguments => arguments).Select(argument => argument.Name));
    }

    [Theory]
    [InlineData("construction", true)]
    [InlineData("optional", false)]
    public void AMethodConstructingACopiedTypeOverItsParametersSlotIsCopiedWithIt(string written, bool specializes)
    {
        var store = new AbstractType("IStore", "Probe", new Scope(null), null, null);
        var slot = new TypeSlot("Key", 0, store.Scope, store);
        store.TypeSlotsList.Add(slot);
        var tool = HandBuiltModel.Class("Tool");
        var go = new Method("Go", built.Type("Void"), [], Public) { DeclaringType = tool };
        var own = new TypeParameter("T", 0, tool.Scope, null) { DeclaringMethod = go };
        own.ConstraintsList.Add(new TypeConstraint(store));
        go.TypeParametersList.Add(own);
        tool.MethodsList.Add(go);
        var filler = HandBuiltModel.Class("Shop");
        filler.BaseAbstractTypes.Add(store);
        filler.NestedTypes.Add(new TypeAlias("Key", "Probe", filler.Scope, filler, null!) { AliasedType = built.Type("Boolean") });
        Register(store, tool, filler);
        var key = new AssociatedType(own, slot, store, []);
        var holding = written == "construction" ? HoldingAUnion(key) : null;
        if(holding is null)
        {
            _ = built.Interner.GetOrCreateUnionType([key, built.Type("Void")]);
        }

        built.Model.GenericCalls.Record(go, [filler]);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(specializes, UnionSpecialization.Specializes(go));
        Assert.Equal(specializes ? ["Boolean"] : [],
            holding is null ? [] : UnionSpecialization.InstancesOf((MemberType)holding.Definition).Select(instance => instance.TypeArguments[0].Name));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACopyAtATypeNestedInAnOpenGenericIsMadeOnlyWithTheEnclosingArguments(bool isMethod)
    {
        var outer = Generic("Outer<>", "T");
        var node = new ClassType("Node", "Probe", outer.Scope, outer, null);
        outer.NestedTypes.Add(node);
        Register(outer, node);
        var closedOuter = built.Interner.GetOrCreateConstructedType(outer, [built.Type("Boolean")]);
        var closedNode = built.Interner.GetOrCreateConstructedType(node, [], closedOuter);
        IEnumerable<IMistType> arguments;

        if(isMethod)
        {
            var tool = HandBuiltModel.Class("Tool");
            var show = new Method("Show", built.Type("Void"), [], Public) { DeclaringType = tool };
            show.TypeParametersList.Add(new TypeParameter("K", 0, tool.Scope, null) { DeclaringMethod = show });
            Writes(show.TypeParametersList[0]);
            tool.MethodsList.Add(show);
            Register(tool);
            built.Model.GenericCalls.Record(show, [node]);
            using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());
            arguments = UnionSpecialization.InstancesOf(show).SelectMany(each => each);
        }
        else
        {
            var holder = Assert.IsType<ClassType>(HoldingAUnion(node).Definition);
            _ = built.Interner.GetOrCreateConstructedType(holder, [closedNode]);
            using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());
            arguments = UnionSpecialization.InstancesOf(holder).SelectMany(each => each.TypeArguments);
        }

        Assert.Same(closedNode, Assert.Single(arguments));
    }

    [Fact]
    public void AMethodOfACopiedGenericCalledAtItsOwnNestedTypeIsCopiedAtThatTypeInEachCopyOfTheGeneric()
    {
        var outer = Generic("Outer<>", "T");
        var node = new ClassType("Node", "Probe", outer.Scope, outer, null);
        outer.NestedTypes.Add(node);
        Writes(outer.TypeParametersList[0]);
        var show = new Method("Show", built.Type("Void"), [], Public) { DeclaringType = outer };
        show.TypeParametersList.Add(new TypeParameter("K", 0, outer.Scope, null) { DeclaringMethod = show });
        Writes(show.TypeParametersList[0]);
        outer.MethodsList.Add(show);
        Register(outer, node);
        _ = built.Interner.GetOrCreateConstructedType(outer, [built.Type("Boolean")]);
        built.Model.GenericCalls.Record(show, [node]);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Equal(["Outer<bool>.Node"], UnionSpecialization.InstancesOf(show).Select(arguments => TypeDisplay.Mist(Assert.Single(arguments))));
    }

    [Fact]
    public void ACopyNestedInTheSameGenericAsItsArgumentKeepsTheBareArgument()
    {
        var outer = Generic("Outer<>", "T");
        var node = new ClassType("Node", "Probe", outer.Scope, outer, null);
        var inner = new ClassType("Inner<>", "Probe", outer.Scope, outer, null);
        inner.TypeParametersList.Add(new TypeParameter("U", 0, inner.Scope, inner));
        outer.NestedTypes.Add(node);
        outer.NestedTypes.Add(inner);
        Writes(inner.TypeParametersList[0]);
        Register(outer, node, inner);
        _ = built.Interner.GetOrCreateConstructedType(inner, [node]);

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.False(UnionSpecialization.Specializes(outer));
        Assert.Same(node, Assert.Single(Assert.Single(UnionSpecialization.InstancesOf(inner)).TypeArguments));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheBoundASignatureSpellsForAnAppliedSlot_HasItsCopyAndItsCarrier(bool throughAnotherSlot)
    {
        var integer = built.Type("Int32");
        var holder = Assert.IsType<ClassType>(HoldingAUnion(built.Type("String")).Definition);
        var thing = new AbstractType("IThing<>", "Probe", new Scope(null), null, null);
        thing.TypeParametersList.Add(new TypeParameter("A", 0, thing.Scope, thing));
        var owner = new AbstractType("IIn", "Probe", new Scope(null), null, null);
        var inner = applied("Lock<>", key => new ConstructedType(thing, [new ConstructedType(holder, [key])]));
        var used = throughAnotherSlot ? applied("Key<>", key => new ConstructedType(thing, [new ConstructedType(inner, [key])])) : inner;
        Register(thing, owner);
        owner.MethodsList.Add(new Method("Go", built.Interner.GetOrCreateConstructedType(used, [integer]), [], Public) { DeclaringType = owner });

        using var specialization = UnionSpecialization.Enter(built.Model, new DiagnosticBag());

        Assert.Contains("Holder__Standard_Int32", InstanceNames(holder));
        Assert.Contains(built.Interner.UnionTypes, union => union.Constituents.Contains(integer));

        TypeSlot applied(string name, Func<TypeParameter, IMistType> bound)
        {
            var slot = new TypeSlot(name, owner.TypeSlotsList.Count, owner.Scope, owner);
            slot.TypeParametersList.Add(new TypeParameter("B", 0, slot.Scope, slot));
            slot.ConstraintsList.Add(new TypeConstraint(bound(slot.TypeParametersList[0])));
            owner.TypeSlotsList.Add(slot);
            return slot;
        }
    }

    private ConstructedType HoldingAUnion(IMistType argument)
    {
        var holder = Generic("Holder<>", "K");
        Writes(holder.TypeParametersList[0]);
        Register(holder);
        return built.Interner.GetOrCreateConstructedType(holder, [argument]);
    }

    private AssociatedType AppliedSlot(Scope scope)
    {
        var boxer = new AbstractType("IBoxer", "Probe", new Scope(null), null, null);
        var slot = new TypeSlot("Held<>", 0, boxer.Scope, boxer);
        slot.TypeParametersList.Add(new TypeParameter("Item", 0, slot.Scope, slot));
        boxer.TypeSlotsList.Add(slot);
        Register(boxer);
        var receiver = new TypeParameter("T", 0, scope, null);
        receiver.ConstraintsList.Add(new TypeConstraint(boxer));
        return new AssociatedType(receiver, slot, boxer, [built.Type("Int32")]);
    }

    [Fact]
    public void AMethodInstanceInASpecializedType_ClosesItsTypesAtEveryInstanceOfThatTypeAlreadyKnown()
    {
        var (pair, pick) = MethodInGenericType();

        using(UnionSpecialization.Enter(built.Model, new DiagnosticBag()))
        {
            var pairs = InstanceNames(pair);

            Assert.Contains("Pair__Standard_Boolean__Standard_Int32", pairs);
            Assert.Contains("Pair__Standard_Boolean__Standard_String", pairs);
            Assert.Equal(
                ["Pick__Standard_Boolean"],
                UnionSpecialization.InstancesOf(pick).Select(arguments => UnionSpecialization.Name("Pick", arguments)));
        }
    }

    [Fact]
    public void ATypeInstanceReachedAfterAMethodInstance_StillClosesThatMethodsTypesAtIt()
    {
        var (pair, _) = MethodInGenericType();

        using(UnionSpecialization.Enter(built.Model, new DiagnosticBag()))
        {
            Assert.Contains("Pair__Standard_Boolean__Standard_Int64", InstanceNames(pair));
        }
    }

    [Fact]
    public void ACallThroughAClosedDerivedReceiver_IsNamedAtTheConstructionItsBaseChainReaches()
    {
        var integer = built.Type("Int32");
        var lifted = Generic("Lifted<>", "K");
        var key = lifted.TypeParametersList[0];
        Writes(key);
        _ = Take(lifted, "key", key);
        var byNumber = Take(lifted, "number", integer);
        var derived = Generic("Derived<>", "D");
        derived.BaseType = built.Interner.GetOrCreateConstructedType(lifted, [derived.TypeParametersList[0]]);
        var closed = HandBuiltModel.Class("IntDerived", built.Interner.GetOrCreateConstructedType(derived, [integer]));
        Register(lifted, derived, closed);

        using(UnionSpecialization.Enter(built.Model, new DiagnosticBag()))
        {
            Assert.Equal("Take__o1", UnionSpecialization.CollidingName(byNumber, closed));
        }
    }

    [Theory]
    [InlineData("Int32", "Take__o0", "Take__o1")]
    [InlineData("String", null, null)]
    public void MembersOfANestedTypeThatCoincideWhereItsEnclosingTypeIsClosed_AreNamedApartInThatCopy(string argument, string? first, string? second)
    {
        var (owner, nested) = Enclosing();
        var byKey = Take(nested, "key", owner.TypeParametersList[0]);
        var byNumber = Take(nested, "number", built.Type("Int32"));
        var receiver = Within(nested, built.Interner.GetOrCreateConstructedType(owner, [built.Type(argument)]));

        using(UnionSpecialization.Enter(built.Model, new DiagnosticBag()))
        {
            Assert.Equal(first, UnionSpecialization.CollidingName(byKey, receiver));
            Assert.Equal(second, UnionSpecialization.CollidingName(byNumber, receiver));
        }
    }

    [Theory]
    [InlineData(true, true, false, null, null)]
    [InlineData(false, true, false, null, null)]
    [InlineData(true, true, true, "Take__o0", "Take__o1")]
    public void MembersOfOneCopy_AreNamedApartOnlyWhereBothOrNeitherIsTakenByReference(
        bool isNested, bool byReference, bool otherByReference, string? first, string? second)
    {
        var (owner, nested) = Enclosing();
        var declaring = isNested ? nested : owner;
        var byKey = Take(declaring, "key", owner.TypeParametersList[0], new ParameterModifier(false, byReference, OwnershipKind.Unrestricted));
        var byNumber = Take(declaring, "number", built.Type("Int32"), new ParameterModifier(true, otherByReference, OwnershipKind.Unrestricted));
        var closed = built.Interner.GetOrCreateConstructedType(owner, [built.Type("Int32")]);
        var receiver = isNested ? Within(nested, closed) : closed;

        using(UnionSpecialization.Enter(built.Model, new DiagnosticBag()))
        {
            Assert.Equal(first, UnionSpecialization.CollidingName(byKey, receiver));
            Assert.Equal(second, UnionSpecialization.CollidingName(byNumber, receiver));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnUnqualifiedCallFromAClassDerivedOutsideTheCopy_TakesTheNameTheCopyDeclares(bool isNested)
    {
        var (owner, nested) = Enclosing();
        var declaring = isNested ? nested : owner;
        _ = Take(declaring, "key", owner.TypeParametersList[0]);
        var byNumber = Take(declaring, "number", built.Type("Int32"));
        var closed = built.Interner.GetOrCreateConstructedType(owner, [built.Type("Int32")]);
        var receiver = isNested ? Within(nested, closed) : closed;
        var derived = new ClassType("Derived", "Probe", new Scope(null), null, null) { BaseType = Assert.IsType<ConstructedType>(receiver) };
        Register(derived);
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), byNumber),
            [HandBuiltModel.Literal(built.Type("Int32"), 2L)], byNumber.ReturnType, byNumber, [built.Type("Int32")]);
        var caller = new Method("Go", built.Type("Int32"), [], Public)
        {
            DeclaringType = derived,
            Body = HandBuiltModel.Block(new ReturnStatement(call, built.Type("Int32"))),
        };
        var writer = new CSharpWriter();

        using(UnionSpecialization.Enter(built.Model, new DiagnosticBag()))
        {
            MethodEmitter.Emit(caller, emitReadonly: false, writer, new DiagnosticBag());
        }

        Assert.Contains("return Take__o1(2);", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void AParameterANestedTypeDeclares_StaysOpenInTheCopyWhereTheEnclosingOneIsClosed()
    {
        var (owner, nested) = Enclosing();
        var own = new TypeParameter("U", 0, nested.Scope, nested);
        nested.TypeParametersList.Add(own);
        var byOwn = Take(nested, "own", own);
        var byKey = Take(nested, "key", owner.TypeParametersList[0]);
        var byNumber = Take(nested, "number", built.Type("Int32"));
        var integer = built.Type("Int32");
        var receiver = new ConstructedType(nested, [integer], built.Interner.GetOrCreateConstructedType(owner, [integer]));

        using(UnionSpecialization.Enter(built.Model, new DiagnosticBag()))
        {
            Assert.Null(UnionSpecialization.CollidingName(byOwn, receiver));
            Assert.Equal("Take__o1", UnionSpecialization.CollidingName(byKey, receiver));
            Assert.Equal("Take__o2", UnionSpecialization.CollidingName(byNumber, receiver));
        }
    }

    [Fact]
    public void TheOverloadAnsweringASlotInheritedThroughAnotherAbstract_KeepsItsName()
    {
        var integer = built.Type("Int32");
        var taker = new AbstractType("ITaker<>", "Probe", new Scope(null), null, null);
        var slotKey = new TypeParameter("S", 0, taker.Scope, taker);
        taker.TypeParametersList.Add(slotKey);
        taker.MethodsList.Add(new Method("Take", integer, [new Parameter("key", slotKey)], Public) { DeclaringType = taker });
        var more = new AbstractType("IMore<>", "Probe", new Scope(null), null, null);
        var moreKey = new TypeParameter("M", 0, more.Scope, more);
        more.TypeParametersList.Add(moreKey);
        more.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(taker, [moreKey]));
        var filler = Generic("Filler<>", "K");
        var key = filler.TypeParametersList[0];
        Writes(key);
        filler.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(more, [key]));
        var byKey = Take(filler, "key", key);
        var byNumber = Take(filler, "number", integer);
        Register(taker, more, filler);
        var instance = built.Interner.GetOrCreateConstructedType(filler, [integer]);

        using(UnionSpecialization.Enter(built.Model, new DiagnosticBag()))
        {
            Assert.Null(UnionSpecialization.CollidingName(byKey, instance));
            Assert.Equal("Take__o1", UnionSpecialization.CollidingName(byNumber, instance));
        }
    }

    [Fact]
    public void OfTwoConstructionsOfOneAbstract_OnlyTheFirstDecidesWhichOverloadKeepsItsName()
    {
        var integer = built.Type("Int32");
        var abstractPair = new AbstractType("IPair<,>", "Probe", new Scope(null), null, null);
        var first = new TypeParameter("A", 0, abstractPair.Scope, abstractPair);
        abstractPair.TypeParametersList.Add(first);
        abstractPair.TypeParametersList.Add(new TypeParameter("B", 1, abstractPair.Scope, abstractPair));
        abstractPair.MethodsList.Add(new Method("Take", integer, [new Parameter("key", first)], Public) { DeclaringType = abstractPair });
        var filler = Generic("Filler<>", "K");
        var key = filler.TypeParametersList[0];
        Writes(key);
        filler.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(abstractPair, [key, built.Type("String")]));
        filler.BaseAbstractTypes.Add(built.Interner.GetOrCreateConstructedType(abstractPair, [integer, key]));
        var byKey = Take(filler, "key", key);
        var byNumber = Take(filler, "number", integer);
        Register(abstractPair, filler);
        var instance = built.Interner.GetOrCreateConstructedType(filler, [integer]);

        using(UnionSpecialization.Enter(built.Model, new DiagnosticBag()))
        {
            Assert.Null(UnionSpecialization.CollidingName(byKey, instance));
            Assert.Equal("Take__o1", UnionSpecialization.CollidingName(byNumber, instance));
        }
    }

    [Theory]
    [InlineData(true, MethodOffset)]
    [InlineData(false, BlockOffset)]
    public void AUnionOverAnExtensionMethodsPackElement_IsRefusedAtTheMethod_OrItsBlockWhenTheMethodHasNoNode(
        bool methodHasNode, int expectedOffset)
    {
        var text = new SourceText("hand-built.mist", new string(' ', 40));
        var unit = new CompilationUnit { SourcePath = text.Path };
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        var block = new ExtensionBlock(
            "self", "Probe", new Scope(null),
            new ExtensionBlockDeclarationNode { Span = new Storm.Runtime.SourceSpan(BlockOffset, 3), Origin = new ParsedOrigin(text) })
        {
            ResolvedReceiverType = HandBuiltModel.Class("Holder"),
            CarrierName = "HolderExtensions",
        };
        var pack = new TypeParameter("T", 0, block.Scope, null) { PackKind = TypePackKind.Unbracketed };
        var maybe = built.Interner.GetOrCreateUnionType([pack.ElementAt(0), built.Type("String")]);
        var method = new Method("Use", built.Type("Int32"), [new Parameter("maybe", maybe)], Public)
        {
            DeclaringBlock = block,
            DeclarationNode = methodHasNode
                ? new TrueLiteralExpressionPrimaryNode { Span = new Storm.Runtime.SourceSpan(MethodOffset, 5), Origin = new ParsedOrigin(text) }
                : null,
        };
        method.TypeParametersList.Add(pack);
        block.MethodsList.Add(method);
        unit.Extensions.Add(block);
        var diagnostics = new DiagnosticBag();

        using(UnionSpecialization.Enter(built.Model, diagnostics))
        {
            var refusal = Assert.Single(diagnostics.ToImmutableArray(), d => d.Number.Value == "MIST0026");
            var location = Assert.IsType<SourceRange>(refusal.Location);

            Assert.Equal(text.Path, location.Path);
            Assert.Equal(expectedOffset, location.Offset);
        }
    }

    // Holder<long> is first reached while substituting Maker<long>, after Pick<bool> was admitted.
    private (ClassType Pair, Method Pick) MethodInGenericType()
    {
        var pair = Generic("Pair<,>", "A", "B");
        _ = built.Interner.GetOrCreateUnionType([pair.TypeParametersList[0], pair.TypeParametersList[1]]);
        var holder = Generic("Holder<>", "K");
        var key = holder.TypeParametersList[0];
        Writes(key);
        var own = new TypeParameter("T", 0, new Scope(holder.Scope), declaringType: null);
        var pick = new Method(
            "Pick", built.Type("Int32"),
            [new Parameter("pair", built.Interner.GetOrCreateConstructedType(pair, [own, key]))], Public)
        { DeclaringType = holder };
        pick.TypeParametersList.Add(own);
        holder.MethodsList.Add(pick);
        var maker = Generic("Maker<>", "M");
        Writes(maker.TypeParametersList[0]);
        _ = built.Interner.GetOrCreateConstructedType(holder, [maker.TypeParametersList[0]]);
        Register(pair, holder, maker);
        _ = built.Interner.GetOrCreateConstructedType(holder, [built.Type("Int32")]);
        _ = built.Interner.GetOrCreateConstructedType(holder, [built.Type("String")]);
        _ = built.Interner.GetOrCreateConstructedType(maker, [built.Type("Int64")]);
        built.Model.GenericCalls.Record(pick, [built.Type("Boolean")]);
        return (pair, pick);
    }

    private ExtensionBlock Extension()
    {
        var unit = new CompilationUnit { SourcePath = "extensions.mist" };
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(unit);
        var block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode()) { ResolvedReceiverType = built.Type("String") };
        unit.Extensions.Add(block);
        return block;
    }

    private static ClassType Generic(string name, params string[] parameters)
    {
        var type = HandBuiltModel.Class(name);

        foreach(var parameter in parameters)
        {
            type.TypeParametersList.Add(new TypeParameter(parameter, type.TypeParametersList.Count, type.Scope, type));
        }

        return type;
    }

    /// <summary>
    /// The union a declaration writes over its own parameter, which no C# generic can spell and so
    /// makes the declaration specialized.
    /// </summary>
    private void Writes(TypeParameter parameter)
    {
        _ = built.Interner.GetOrCreateUnionType([parameter, built.Type("String")]);
    }

    private (ClassType Owner, ClassType Nested) Enclosing()
    {
        var owner = Generic("Outer<>", "K");
        Writes(owner.TypeParametersList[0]);
        var nested = new ClassType("Inner", "Probe", new Scope(owner.Scope), owner, null);
        owner.NestedTypes.Add(nested);
        Register(owner);
        return (owner, nested);
    }

    private static IMistType Within(ClassType nested, ConstructedType enclosing)
    {
        return Assert.IsType<ConstructedType>(TypeSubstitution.ForReceiver(enclosing).Apply(nested, interner: null));
    }

    private Method Take(ClassType owner, string parameter, IMistType type, ParameterModifier modifier = default)
    {
        var take = new Method("Take", built.Type("Int32"), [new Parameter(parameter, type, modifier)], Public) { DeclaringType = owner };
        owner.MethodsList.Add(take);
        return take;
    }

    private void Register(params MistType[] types)
    {
        foreach(var type in types)
        {
            _ = built.Model.RegisterType(type);
        }
    }

    private static List<string> InstanceNames(MemberType definition)
    {
        return [.. UnionSpecialization.InstancesOf(definition).Select(UnionSpecialization.Name)];
    }
}