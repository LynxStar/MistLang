using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.Common.Source;
using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class SlotLiftErasureTests
{
    private readonly HandBuiltModel built = new();

    [Fact]
    public void AParameterizedSlot_IsSpelledAsItsAbstractBound_ClosedByTheUseSitesArgument()
    {
        var sequence = Generic("ISeq<>", "T");
        var functor = Abstract("IFunctor");
        var mapped = Slot(functor, "Mapped<>", "TItem");
        mapped.ConstraintsList.Add(new TypeConstraint(new ConstructedType(sequence, [mapped.TypeParametersList[0]])));

        Assert.Equal("Probe.ISeq<int>", TypeNameEmitter.Emit(new ConstructedType(mapped, [built.Type("Int32")])));
    }

    [Fact]
    public void ErasureSubstitutesEachSlotParameterByPosition_NotByTheBoundsArgumentOrder()
    {
        var pair = Generic("IPair<>", "TFirst", "TSecond");
        var owner = Abstract("IPairs");
        var swapped = Slot(owner, "Swapped<>", "A", "B");
        swapped.ConstraintsList.Add(new TypeConstraint(
            new ConstructedType(pair, [swapped.TypeParametersList[1], swapped.TypeParametersList[0]])));

        Assert.Equal(
            "Probe.IPair<string, int>",
            TypeNameEmitter.Emit(new ConstructedType(swapped, [built.Type("Int32"), built.Type("String")])));
    }

    [Fact]
    public void AnErasedReturnNeedsRestorationWhenTheCallHasAConcreteFiller()
    {
        var projected = ParameterizedSlot();
        var filler = HandBuiltModel.Class("Item");

        Assert.Equal(new AssociatedResult(filler), AssociatedResult.For(projected, filler));
        Assert.Null(AssociatedResult.For(projected, projected));
        Assert.Null(AssociatedResult.For(filler, filler));
    }

    [Fact]
    public void OptionalResultRestoresTheFillerAndPreservesItsAbsence()
    {
        var projected = new UnionType([ParameterizedSlot(), built.Type("Void")]);
        var concrete = new UnionType([HandBuiltModel.Struct("Item"), built.Type("Void")]);

        Assert.Equal(new AssociatedResult(concrete), AssociatedResult.For(projected, concrete));
        Assert.Null(AssociatedResult.For(projected, projected));
    }

    [Fact]
    public void ArrayResultRestoresItsElementsAndPreservesTheOuterType()
    {
        var definition = built.Type("Array<,>");
        var projected = new ConstructedType(definition, [ParameterizedSlot(), UnknownType.Instance]);
        var filler = HandBuiltModel.Class("Item");
        var concrete = new ConstructedType(definition, [filler, UnknownType.Instance]);
        var optionalProjected = new UnionType([projected, built.Type("Void")]);
        var optionalConcrete = new UnionType([concrete, built.Type("Void")]);

        Assert.Equal(new AssociatedResult(concrete, new AssociatedResult(filler)), AssociatedResult.For(projected, concrete));
        Assert.Equal(new AssociatedResult(optionalConcrete, new AssociatedResult(filler)),
            AssociatedResult.For(optionalProjected, optionalConcrete));
        Assert.Null(AssociatedResult.For(projected, projected));
    }

    [Fact]
    public void ACompoundSignatureLiftsEachApplicationOnceForItsOwnReceiver()
    {
        var application = ParameterizedSlot();
        var first = application.Receiver;
        var second = new TypeParameter("U", 1, first.Scope, null);
        var anotherArgument = new AssociatedType(first, application.Slot, application.Closing, [built.Type("String")]);
        var anotherReceiver = new AssociatedType(second, application.Slot, application.Closing, application.Arguments);
        var repeat = new AssociatedType(first, application.Slot, application.Closing, application.Arguments);
        var signature = new TupleType([application, anotherArgument, repeat, anotherReceiver]);
        _ = MethodWithReturn(signature, first, second);

        Assert.Equal(new[] { application, anotherArgument }, AppliedSlotLifts.Through(first));
        Assert.Same(anotherReceiver, Assert.Single(AppliedSlotLifts.Through(second)));
    }

    [Theory]
    [InlineData(ByRefDirection.None, false)]
    [InlineData(ByRefDirection.Ref, true)]
    [InlineData(ByRefDirection.In, true)]
    public void AScalarAppliedParameterLiftsWhenPassedByReference(ByRefDirection direction, bool expected)
    {
        var application = ParameterizedSlot();
        var method = MethodWithReturn(built.Type("Void"), application.Receiver);
        var modifier = new ParameterModifier(direction == ByRefDirection.In, direction != ByRefDirection.None, default, direction);
        method.ParametersList.Add(new Parameter("item", application, modifier));

        Assert.Equal(expected ? [application] : Array.Empty<AssociatedType>(), AppliedSlotLifts.Through(application.Receiver));
    }

    [Fact]
    public void AScalarRefReturnLiftsItsAppliedSlot()
    {
        var application = ParameterizedSlot();
        var method = new Method("ReferTo", application, [], new MemberModifiers { IsRef = true });
        method.TypeParametersList.Add(application.Receiver);
        application.Receiver.DeclaringMethod = method;

        Assert.Same(application, Assert.Single(AppliedSlotLifts.Through(application.Receiver)));
    }

    [Fact]
    public void ACallSuppliesTheFillerAtTheCallsSlotArgument()
    {
        var template = ParameterizedSlot();
        var receiver = template.Receiver;
        var item = new TypeParameter("V", 1, receiver.Scope, null);
        var application = new AssociatedType(receiver, template.Slot, template.Closing, [item]);
        var method = MethodWithReturn(new ConstructedType(built.Type("Array<,>"), [application, UnknownType.Instance]), receiver, item);
        var filler = Generic("Crate<>", "V");
        var concrete = HandBuiltModel.Class("Boxer");
        var alias = new TypeAlias("Held<>", "Probe", concrete.Scope, concrete, null!);
        alias.TypeParametersList.Add(new TypeParameter("V", 0, alias.Scope, alias));
        alias.AliasedType = new ConstructedType(filler, [alias.TypeParametersList[0]]);
        concrete.NestedTypes.Add(alias);

        var argument = built.Type("String");
        var supplied = Assert.IsType<ConstructedType>(Assert.Single(SlotLift.Fillers([concrete, argument], method.TypeParametersList)));
        Assert.Same(filler, supplied.Definition);
        Assert.Same(argument, Assert.Single(supplied.TypeArguments));
    }

    [Fact]
    public void AResultAlreadyCarriedByTheMethodNeedsNoContainerConversion()
    {
        var application = ParameterizedSlot();
        var definition = built.Type("Array<,>");
        var declared = new ConstructedType(definition, [application, UnknownType.Instance]);
        _ = MethodWithReturn(declared, application.Receiver);
        var concrete = new ConstructedType(definition, [HandBuiltModel.Struct("Item"), UnknownType.Instance]);

        Assert.Null(AssociatedResult.For(declared, concrete));
        Assert.Equal(new AssociatedResult(application), AssociatedResult.For(ParameterizedSlot(), application));
    }

    [Fact]
    public void AnOptionalOfALiftedSlotWithUnknownKindKeepsItsErasedStorage()
    {
        var application = ParameterizedSlot();
        var optional = new UnionType([application, built.Type("Void")]);
        var array = new ConstructedType(built.Type("Array<,>"), [application, UnknownType.Instance]);
        var method = MethodWithReturn(optional, application.Receiver);
        method.ParametersList.Add(new Parameter("items", array));

        Assert.Null(AppliedSlotLifts.Erased(application));
        Assert.Same(SlotLift.Erased(application), AppliedSlotLifts.Erased(application, optional: true));
    }

    [Fact]
    public void ANonAbstractTypeConstraint_IsNotABound_SoErasureTakesTheAbstractOneAfterIt()
    {
        var shown = Abstract("IShow");
        var owner = Abstract("IHolder");
        var held = Slot(owner, "Held<>", "T");
        held.ConstraintsList.Add(new TypeConstraint(HandBuiltModel.Class("Item")));
        held.ConstraintsList.Add(new TypeConstraint(shown));
        var classOnly = Slot(owner, "Boxed<>", "T");
        classOnly.ConstraintsList.Add(new TypeConstraint(HandBuiltModel.Class("Item")));

        Assert.Same(shown, SlotLift.Erased(new ConstructedType(held, [built.Type("Int32")])));
        Assert.Null(SlotLift.Erased(new ConstructedType(classOnly, [built.Type("Int32")])));
    }

    [Fact]
    public void EveryParameterizedSlotWithoutAnAbstractBound_IsRefusedOnce_AtTheDeclaration_ByItsBareName()
    {
        var declaration = new BodyTypeTypeDeclarationNode
        {
            Span = new Storm.Runtime.SourceSpan(7, 5),
            Origin = new ParsedOrigin(new SourceText("store.mist", new string(' ', 20))),
        };
        var store = new AbstractType("IStore", "Probe", new Scope(null), null, declaration);
        _ = Slot(store, "Element");
        Slot(store, "Mapped<>", "T").ConstraintsList.Add(new TypeConstraint(Abstract("IShow")));
        _ = Slot(store, "Raw<>", "T");
        Slot(store, "Boxed<>", "T").ConstraintsList.Add(new TypeConstraint(HandBuiltModel.Class("Item")));
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        SlotLift.ReportUnboundedParameterized(store, diagnostics);

        var refusals = diagnostics.Admitted;
        Assert.All(refusals, refusal =>
        {
            Assert.Equal(BackendDiagnostics.UnboundedParameterizedTypeSlot.Number, refusal.Number);
            Assert.Equal(DiagnosticSeverity.Error, refusal.Severity);
            var range = Assert.IsType<SourceRange>(refusal.Location);
            Assert.Equal((7, 5), (range.Offset, range.Length));
        });
        Assert.Equal(["Raw", "Boxed"], refusals.Select(refusal => Assert.IsType<NameValue>(refusal.Arguments[1]).Name));
        Assert.Contains("'IStore.Raw'", refusals[0].Message);
    }

    [Fact]
    public void AnUnboundedParameterizedSlotOnATypeWithNoDeclaration_IsRefusedAtItsAssemblyAndQualifiedName()
    {
        var store = new AbstractType("IStore", "Probe", new Scope(null), null, null)
        {
            Assembly = new MistAssembly("Library", MistAssemblyKind.Reference),
        };
        _ = Slot(store, "Raw<>", "T");
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        SlotLift.ReportUnboundedParameterized(store, diagnostics);

        var refusal = Assert.Single(diagnostics.Admitted);
        Assert.Equal(BackendDiagnostics.UnboundedParameterizedTypeSlot.Number, refusal.Number);
        Assert.Equal(new ExternalLocation("Library", "Probe.IStore"), refusal.Location);
    }

    [Fact]
    public void AConstraintOnAConstructedAbstract_KeepsItsWrittenArgumentsAheadOfTheLiftedSlot()
    {
        var keyed = KeyedBag();

        Assert.Equal(
            "Probe.IKeyedBag<int, Element>",
            TypeNameEmitter.Emit(SlotLift.Constraint(new ConstructedType(keyed, [built.Type("Int32")]))));
    }

    [Fact]
    public void AConformerOfAConstructedAbstract_PassesItsFillerAfterTheWrittenArguments()
    {
        var keyed = KeyedBag();
        var strings = HandBuiltModel.Class("Strings");
        strings.NestedTypes.Add(new TypeAlias("Element", "Probe", new Scope(null), strings, null!) { AliasedType = built.Type("String") });

        Assert.Equal(
            "Probe.IKeyedBag<int, string>",
            TypeNameEmitter.Emit(SlotLift.Base(new ConstructedType(keyed, [built.Type("Int32")]), strings)!));
    }

    private static Method MethodWithReturn(IMistType type, params TypeParameter[] parameters)
    {
        var method = new Method("Read", type, [], default);
        method.TypeParametersList.AddRange(parameters);
        foreach(var parameter in parameters)
        {
            parameter.DeclaringMethod = method;
        }

        return method;
    }

    private static AbstractType KeyedBag()
    {
        var keyed = Generic("IKeyedBag<>", "K");
        _ = Slot(keyed, "Element");
        return keyed;
    }

    private AssociatedType ParameterizedSlot()
    {
        var owner = Abstract("IHolder");
        var held = Slot(owner, "Held<>", "T");
        held.ConstraintsList.Add(new TypeConstraint(Abstract("IShow")));
        var receiver = new TypeParameter("T", 0, owner.Scope, null);
        return new AssociatedType(receiver, held, owner, [built.Type("Int32")]);
    }

    private static AbstractType Abstract(string name)
    {
        return new AbstractType(name, "Probe", new Scope(null), null, null);
    }

    private static AbstractType Generic(string name, params string[] parameters)
    {
        var type = Abstract(name);
        type.TypeParametersList.AddRange(parameters.Select((parameter, ordinal) => new TypeParameter(parameter, ordinal, type.Scope, type)));
        return type;
    }

    private static TypeSlot Slot(AbstractType owner, string name, params string[] parameters)
    {
        var slot = new TypeSlot(name, owner.TypeSlotsList.Count, owner.Scope, owner);
        slot.TypeParametersList.AddRange(parameters.Select((parameter, ordinal) => new TypeParameter(parameter, ordinal, owner.Scope, slot)));
        owner.TypeSlotsList.Add(slot);
        return slot;
    }
}