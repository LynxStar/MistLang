using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed partial class UnknownClosingCopyTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType box;
    private readonly ClassType parent;
    private readonly AbstractType sight = new("ISight<>", "Probe", new Scope(null), null, null) { Assembly = new("Probe", MistAssemblyKind.Self) };
    private readonly IMistType text;

    public UnknownClosingCopyTests()
    {
        box = Generic("Box<>");
        parent = Generic("Base<>");
        sight.TypeParametersList.Add(new TypeParameter("T", 0, sight.Scope, sight));
        text = slots.Refinements.Built.Type("String");
    }

    [Theory]
    [InlineData("view", "view", true)]
    [InlineData("view", "known", true)]
    [InlineData("view", "derived", false)]
    [InlineData("known", "known", false)]
    [InlineData("view", "derived generic", false)]
    [InlineData("view", "derived known", true)]
    [InlineData("view", "derived view", true)]
    [InlineData("unknown", "unknown", false)]
    [InlineData("unknown", "known", false)]
    [InlineData("abstract", "abstract", false)]
    [InlineData("objects", "objects", false)]
    [InlineData("abstracts", "abstracts", false)]
    [InlineData("views", "views", true)]
    public void ABaseIsCopiedOnlyWhereItsConstructorIsHandedAnObjectItsNominalClosingIsNot(string closing, string argument, bool copied)
    {
        Derived(Named(closing), Chained(parent, parent.TypeParametersList[0]), Named(closing), Named(argument));

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABaseTakingATypeOverItsParameterIsCopiedForAViewOfThatType(bool unknown)
    {
        var argument = unknown ? UnknownType.Instance : slots.Int;
        var taken = slots.Closed(box, argument);
        Derived(argument, Chained(parent, slots.Closed(box, parent.TypeParametersList[0])), taken, taken);

        Assert.Equal(unknown, Copied(parent));
    }

    [Theory]
    [InlineData("unknown", "known", false, false)]
    [InlineData("unknown", "known", true, false)]
    [InlineData("view", "derived", false, false)]
    [InlineData("view", "derived", true, false)]
    [InlineData("view", "known", false, true)]
    [InlineData("view", "known", true, true)]
    [InlineData("view", "view", false, true)]
    [InlineData("view", "view", true, false)]
    [InlineData("view", "derived known", true, true)]
    [InlineData("abstract", "abstract", false, false)]
    [InlineData("abstract", "abstract", true, false)]
    public void ATupleIsJudgedByEachElementItHands(string closing, string argument, bool written, bool copied)
    {
        var target = new TupleType([Named(closing), slots.Int]);
        var held = new TupleType([Named(argument), slots.Int]);
        Expression value = written ? Pair(held.ElementTypes[0], target) : HandBuiltRefinements.Local(held, "k");
        Derived(Named(closing), Chained(parent, new TupleType([parent.TypeParametersList[0], slots.Int])), target, value);

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABaseThatImplementsAnAbstractOverItsParameterStaysGenericForAViewInATupleLiteral(bool nested)
    {
        parent.BaseAbstractTypes.Add(slots.Closed(sight, parent.TypeParametersList[0]));
        var view = Named("view");
        var target = new TupleType([view, slots.Int]);
        var taken = new TupleType([parent.TypeParametersList[0], slots.Int]);
        var value = Pair(view, target);
        Derived(view, Chained(parent, nested ? new TupleType([taken, slots.Int]) : taken), nested ? new TupleType([target, slots.Int]) : target,
            nested ? Pair(value, new TupleType([target, slots.Int])) : value);
        _ = slots.Closed(box, slots.Int);

        Assert.False(Copied(parent));
    }

    [Theory]
    [InlineData("derived", "derived generic", false)]
    [InlineData("derived", "derived known", true)]
    public void EachArmOfASwitchIsJudged(string first, string second, bool copied)
    {
        var view = Named("view");
        Derived(view, Chained(parent, parent.TypeParametersList[0]), view, new SwitchExpression(HandBuiltModel.Node(), HandBuiltRefinements.Local(slots.Int, "n"),
            [Arm(Named(first)), Arm(Named(second))], view));

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("view", true)]
    [InlineData("unknown", false)]
    [InlineData("abstract", false)]
    public void AnArrayLiteralIsAViewWhereItsElementsAre(string element, bool copied)
    {
        var target = slots.Closed(slots.Array, Named(element), slots.Literal(1));
        Derived(Named(element), Chained(parent, slots.Closed(slots.Array, parent.TypeParametersList[0], slots.Literal(1))), target,
            new ArrayLiteralExpression(HandBuiltModel.Node(), Named(element), [HandBuiltRefinements.Local(Named("derived"), "k")], target));

        Assert.Equal(copied, Copied(parent));
    }

    [Theory]
    [InlineData("view", true, false)]
    [InlineData("view", false, true)]
    [InlineData("known", true, true)]
    public void ABaseWhoseCopiesHaveNoEndStaysGenericWhereCSharpConvertsWhatItIsHanded(string argument, bool written, bool refused)
    {
        var target = new TupleType([Named("view"), slots.Int]);
        var held = new TupleType([Named(argument), slots.Int]);
        Expression value = written ? Pair(held.ElementTypes[0], target) : HandBuiltRefinements.Local(held, "k");
        Derived(Named("view"), Chained(parent, new TupleType([parent.TypeParametersList[0], slots.Int])), target, value);
        _ = slots.Closed(parent, slots.Closed(box, parent.TypeParametersList[0]));
        _ = slots.Closed(box, slots.Int);
        var diagnostics = new DiagnosticBag(PipelineStage.Backend);

        Assert.Equal(refused, Copied(parent, diagnostics));
        Assert.Equal(refused ? [BackendDiagnostics.UnboundedSpecialization.Number] : [], diagnostics.Admitted.Select(reported => reported.Number));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACopyThatHandsItsOwnBaseAViewCopiesThatBaseToo(bool unknown)
    {
        var middle = Generic("Mid<>");
        var held = slots.Closed(box, middle.TypeParametersList[0]);
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([middle.TypeParametersList[0], text]);
        middle.BaseType = slots.Closed(parent, held);
        Chain(middle, Chained(parent, parent.TypeParametersList[0]), held, HandBuiltRefinements.Local(held, "k"));
        _ = slots.Closed(middle, unknown ? UnknownType.Instance : slots.Int);

        Assert.Equal(unknown, Copied(parent));
    }

    [Theory]
    [InlineData("view", "method", true)]
    [InlineData("view", "parameter", true)]
    [InlineData("view", "property", true)]
    [InlineData("view", "indexer", true)]
    [InlineData("view", "qualified", true)]
    [InlineData("view", "other", false)]
    [InlineData("view", "none", false)]
    [InlineData("unknown", "method", false)]
    [InlineData("known", "method", false)]
    public void AnAbstractIsCopiedWithAClassWhoseCopyAnswersItAsDynamic(string closing, string slot, bool copied)
    {
        Answers(slot);
        parent.BaseAbstractTypes.Add(slots.Closed(sight, parent.TypeParametersList[0]));
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([parent.TypeParametersList[0], text]);
        _ = slots.Closed(parent, Named(closing));

        Assert.True(Copied(parent));
        Assert.Equal(copied, Copied(sight));
    }

    [Fact]
    public void AnAbstractProjectedFromAnAssemblyIsNotCopied()
    {
        var projected = new AbstractType("ISight<>", "Probe", new Scope(null), null, null) { Assembly = new("Clr", MistAssemblyKind.Ambient) };
        projected.TypeParametersList.Add(new TypeParameter("T", 0, projected.Scope, projected));
        Method(projected, "Read", projected.TypeParametersList[0]);
        Method(parent, "Read", parent.TypeParametersList[0]);
        parent.BaseAbstractTypes.Add(slots.Closed(projected, parent.TypeParametersList[0]));
        Derived(Named("view"), Chained(parent, parent.TypeParametersList[0]), Named("view"), Named("view"));

        Assert.True(Copied(parent));
        Assert.False(Copied(projected));
    }

    [Theory]
    [InlineData("view", "base", Accessibility.Public, true)]
    [InlineData("view", "base", Accessibility.Private, false)]
    [InlineData("view", "class", Accessibility.Public, false)]
    [InlineData("known", "base", Accessibility.Public, false)]
    public void AnAbstractIsCopiedWithTheBaseWhoseCopyAnswersItForAClassThatInheritsTheMember(string closing, string copy, Accessibility access, bool copied)
    {
        var middle = Generic("Mid<>");
        var element = middle.TypeParametersList[0];
        middle.BaseType = slots.Closed(parent, element);
        middle.BaseAbstractTypes.Add(slots.Closed(sight, element));
        Method(sight, "Read", sight.TypeParametersList[0]);
        Method(parent, "Read", parent.TypeParametersList[0], access);
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([copy == "base" ? parent.TypeParametersList[0] : element, text]);
        _ = slots.Closed(middle, Named(closing));

        Assert.True(Copied(middle));
        Assert.Equal(copy == "base", Copied(parent));
        Assert.Equal(copied, Copied(sight));
    }

    [Theory]
    [InlineData("view", "Read", true)]
    [InlineData("view", "overload", false)]
    [InlineData("known", "Read", false)]
    public void AnAbstractIsCopiedForAClassEmittedOnceThatInheritsItsAnswerFromACopiedBase(string closing, string member, bool copied)
    {
        var derived = HandBuiltModel.Class("H", slots.Closed(parent, Named(closing)));
        derived.BaseAbstractTypes.Add(slots.Closed(sight, Named(closing)));
        _ = slots.Refinements.Built.Model.RegisterType(derived);
        Method(sight, "Read", sight.TypeParametersList[0], slots.Int);
        Method(parent, "Read", parent.TypeParametersList[0], member == "overload" ? text : slots.Int);
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([parent.TypeParametersList[0], text]);

        Assert.True(Copied(parent));
        Assert.False(Copied(derived));
        Assert.Equal(copied, Copied(sight));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAnswerThatNamesTheClosingItselfIsBridgedOnlyToAnAbstractEmittedOnce(bool copied)
    {
        Answers("method");
        parent.BaseAbstractTypes.Add(slots.Closed(sight, parent.TypeParametersList[0]));
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([parent.TypeParametersList[0], text]);
        _ = slots.Closed(parent, Named(copied ? "view" : "known"));
        var answer = new Method("Read", Named("view"), [], new MemberModifiers());
        var closing = TypeSubstitution.Empty.With(sight.TypeParametersList[0], Named("view"));
        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());

        Assert.Equal(copied, UnionSpecialization.Specializes(sight));
        Assert.Equal(!copied, ConstraintSlotBridgeEmitter.Bridges(sight.MethodsList[0], answer, closing, TypeSubstitution.Empty));
    }

    [Theory]
    [InlineData("inherited", true)]
    [InlineData("qualified", false)]
    [InlineData("arity", false)]
    [InlineData("mapped", true)]
    [InlineData("weaker", true)]
    [InlineData("tuple names", true)]
    public void AnAbstractIsCopiedOnlyWhereTheMemberOfTheCopyAnswersIt(string answer, bool copied)
    {
        var view = Named("view");
        var closing = slots.Closed(sight, view);
        var derived = HandBuiltModel.Class("H", slots.Closed(parent, view));
        _ = slots.Refinements.Built.Model.RegisterType(derived);
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([parent.TypeParametersList[0], text]);
        var slot = Read(sight, answer);
        var inherited = Read(parent, answer);

        switch(answer)
        {
            case "qualified":
                derived.MethodsList.Add(new Method("Read", view, [], new MemberModifiers()) { DeclaringType = derived, ImplementedClosing = closing });
                break;
            case "arity":
                inherited.TypeParametersList.Add(new TypeParameter("U", 0, parent.Scope, parent));
                Method(derived, "Read", view);
                break;
            default:
                break;
        }

        if(answer == "mapped")
        {
            derived.ConformancesList.Add(new ConformanceDeclaration(derived, closing, "Probe", [new MethodMapping(inherited, slot, closing)], [], HandBuiltModel.Node()));
        }
        else
        {
            derived.BaseAbstractTypes.Add(closing);
        }

        Assert.True(Copied(parent));
        Assert.Equal(copied, Copied(sight));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAbstractIsNotCopiedForACopiedClassWhoseMemberNamesTheClosingItself(bool named)
    {
        var closing = named ? Named("view") : parent.TypeParametersList[0];
        parent.BaseAbstractTypes.Add(slots.Closed(sight, closing));
        Method(sight, "Read", sight.TypeParametersList[0]);
        Method(parent, "Read", closing);
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([parent.TypeParametersList[0], text]);
        _ = slots.Closed(parent, Named("view"));

        Assert.True(Copied(parent));
        Assert.Equal(!named, Copied(sight));
    }

    [Theory]
    [InlineData(true, Accessibility.Public)]
    [InlineData(true, Accessibility.Internal)]
    [InlineData(true, Accessibility.Internal, Accessibility.Public)]
    [InlineData(false)]
    public void AGenericSlotAsksForACopyOfItsAbstractOnlyWhereItIsCalled(bool copied, params Accessibility[] calledWith)
    {
        var built = slots.Refinements.Built;
        _ = built.Model.RegisterType(sight);
        parent.BaseAbstractTypes.Add(slots.Closed(sight, parent.TypeParametersList[0]));
        _ = built.Interner.GetOrCreateUnionType([parent.TypeParametersList[0], text]);
        _ = slots.Closed(parent, Named("view"));
        var (slot, answer) = (Taking(sight), Taking(parent));
        built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(new CompilationUnit { SourcePath = "hand-built.mist", Types = { sight, parent } });
        _ = built.Interner.GetOrCreateUnionType([answer.TypeParametersList[0], text]);

        foreach(var access in calledWith)
        {
            var argument = HandBuiltModel.Class($"{access}Key");
            argument.Modifiers = new MemberModifiers { Accessibility = access };
            _ = built.Model.RegisterType(argument);
            built.Model.GenericCalls.Record(slot, [argument]);
        }

        Assert.True(Copied(parent));
        Assert.Equal(copied, Copied(sight));
    }

    [Theory]
    [InlineData(Accessibility.Protected, true)]
    [InlineData(Accessibility.Protected, false)]
    [InlineData(Accessibility.Public, true)]
    public void AMemberConfinedByAProtectedTypeAsksForACopyOfTheAbstractItAnswers(Accessibility key, bool taken)
    {
        var outer = HandBuiltModel.Class("Out");
        outer.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        _ = slots.Refinements.Built.Model.RegisterType(outer);
        var root = Within(outer, "Root<>", Accessibility.Protected);
        root.TypeParametersList.Add(new TypeParameter("T", 0, root.Scope, root));
        var carried = slots.Closed(box, Within(outer, "Key", key));
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([box.TypeParametersList[0], text]);
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([root.TypeParametersList[0], text]);
        root.BaseAbstractTypes.Add(slots.Closed(sight, root.TypeParametersList[0]));
        Method(sight, "Read", sight.TypeParametersList[0], taken ? carried : slots.Int);
        Method(root, "Read", root.TypeParametersList[0], taken ? carried : slots.Int);
        _ = slots.Closed(root, Named("view"));

        Assert.True(Copied(root));
        Assert.True(Copied(sight));
    }

    [Theory]
    [InlineData("element", "nothing", true)]
    [InlineData("element", "growing closing", false)]
    [InlineData("element", "tuple closing", false)]
    [InlineData("known", "nothing", false)]
    public void AForwardedResultHasItsAbstractCopiedOnlyWhereACopyCanStandIn(string returned, string beside, bool copied)
    {
        Forwarded(sight, returned);
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([parent.TypeParametersList[0], text]);
        _ = slots.Closed(parent, Named("view"));

        switch(beside)
        {
            case "growing closing":
                _ = slots.Closed(sight, slots.Closed(box, sight.TypeParametersList[0]));
                break;
            case "tuple closing":
                _ = slots.Closed(sight, new NamedTupleType(new TupleType([slots.Int, slots.Int]), ["a", "b"]));
                break;
            default:
                break;
        }

        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        Assert.True(Copied(parent, diagnostics));
        Assert.Equal(copied, Copied(sight));
        Assert.Empty(diagnostics.Admitted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACallThroughAForwardedResultKeepsTheAbstractGenericOnlyWhereItCouldReachAnotherOverload(bool rivalled)
    {
        Forwarded(sight, "element");
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([parent.TypeParametersList[0], text]);
        _ = slots.Closed(parent, Named("view"));
        Method(box, "Id", slots.Int);
        if(rivalled)
        {
            Method(box, "Id", slots.Int, text);
        }

        var read = Call(HandBuiltRefinements.Local(slots.Closed(sight, Named("view")), "s"), sight.MethodsList[0], Named("view"));
        Runs(HandBuiltRefinements.Evaluate(Call(read, box.MethodsList[0], slots.Int)));

        Assert.True(Copied(parent));
        Assert.Equal(!rivalled, Copied(sight));
    }

    [Fact]
    public void AnAbstractThatCannotBeCopiedLeavesTheCopyOfAnother()
    {
        var other = new AbstractType("ISound<>", "Probe", new Scope(null), null, null) { Assembly = sight.Assembly };
        other.TypeParametersList.Add(new TypeParameter("T", 0, other.Scope, other));
        Forwarded(other, "element");
        Forwarded(sight, "element");
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([parent.TypeParametersList[0], text]);
        _ = slots.Closed(parent, Named("view"));
        _ = slots.Closed(other, slots.Closed(box, other.TypeParametersList[0]));

        Assert.False(Copied(other));
        Assert.True(Copied(sight));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASlotWhoseResultIsAnErasedTypeSlotAsksForNoCopyOfItsAbstract(bool erased)
    {
        var row = new TypeSlot("Row<>", 0, sight.Scope, sight);
        row.TypeParametersList.Add(new TypeParameter("U", 0, sight.Scope, row));
        row.ConstraintsList.Add(new TypeConstraint(new AbstractType("IRow", "Probe", new Scope(null), null, null)));
        sight.TypeSlotsList.Add(row);
        IMistType own = slots.Closed(Generic("Line<>"), slots.Int);
        var promised = erased ? slots.Closed(row, slots.Int) : own;
        parent.BaseAbstractTypes.Add(slots.Closed(sight, parent.TypeParametersList[0]));
        Method(sight, "Read", promised, sight.TypeParametersList[0]);
        Method(parent, "Read", own, parent.TypeParametersList[0]);
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([parent.TypeParametersList[0], text]);
        _ = slots.Closed(parent, Named("view"));

        Assert.True(Copied(parent));
        Assert.Equal(!erased, Copied(sight));
    }

    [Theory]
    [InlineData("method", "nothing", true)]
    [InlineData("parameter", "nothing", true)]
    [InlineData("method", "no member", false)]
    [InlineData("parameter", "no member", false)]
    [InlineData("method", "tuple closing", false)]
    [InlineData("method", "forwarded slot", true)]
    [InlineData("parameter", "forwarded slot", true)]
    [InlineData("method", "growing closing", false)]
    [InlineData("parameter", "growing closing", false)]
    [InlineData("parameter", "required slot", true)]
    [InlineData("qualified", "nothing", true)]
    public void ASlotWithADefaultBodyHasItsAbstractCopiedWhereAMemberOfTheCopyAnswersIt(string slot, string beside, bool copied)
    {
        Answers(slot);
        var promised = sight.MethodsList[0];
        sight.MethodsList[0] = new Method(promised.Name, promised.ReturnType, promised.ParametersList, promised.Modifiers) { DeclaringType = sight, Body = HandBuiltModel.Block() };
        parent.BaseAbstractTypes.Add(slots.Closed(sight, parent.TypeParametersList[0]));
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([parent.TypeParametersList[0], text]);
        _ = slots.Closed(parent, Named("view"));

        switch(beside)
        {
            case "no member":
                parent.MethodsList.Clear();
                break;
            case "tuple closing":
                _ = slots.Closed(sight, new NamedTupleType(new TupleType([slots.Int, slots.Int]), ["a", "b"]));
                break;
            case "forwarded slot":
                Method(sight, "Item", sight.TypeParametersList[0], new NamedTupleType(new TupleType([slots.Int, slots.Int]), ["a", "b"]));
                Method(parent, "Item", parent.TypeParametersList[0], new NamedTupleType(new TupleType([slots.Int, slots.Int]), ["x", "y"]));
                break;
            case "required slot":
                Method(sight, "Item", sight.TypeParametersList[0]);
                Method(parent, "Item", parent.TypeParametersList[0]);
                break;
            case "growing closing":
                _ = slots.Closed(sight, slots.Closed(box, sight.TypeParametersList[0]));
                break;
            default:
                break;
        }

        var diagnostics = new DiagnosticBag(PipelineStage.Backend);
        Assert.True(Copied(parent, diagnostics));
        Assert.Equal(copied, Copied(sight));
        Assert.Empty(diagnostics.Admitted);
    }

    [Theory]
    [InlineData("view")]
    [InlineData("unknown")]
    public void AViewOfACopiedGenericIsAContextKeyApartFromTheGenericsOtherViews(string closing)
    {
        Derived(Named("view"), Chained(parent, parent.TypeParametersList[0]), Named("view"), Named("known"));
        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());
        var copy = UnionSpecialization.Name(Assert.Single(UnionSpecialization.InstancesOf(parent)));

        var key = TypeNameEmitter.EmitContextKey(slots.Closed(parent, Named(closing)));

        Assert.Equal(closing == "view" ? $"Probe.{copy}" : $"MistContext.Pure<(Probe.{copy}, object)>", key);
    }

    [Theory]
    [InlineData("member", true)]
    [InlineData("default", false)]
    public void ADefaultThatCreatesOverTheParameterKeepsTheAbstractGenericWhereAClassKeepsIt(string answeredBy, bool copied)
    {
        _ = slots.Refinements.Built.Model.RegisterType(sight);
        var element = sight.TypeParametersList[0];
        var creation = new NewExpression(HandBuiltModel.Node(), slots.Closed(box, element), [], null, [], null);
        sight.MethodsList.Add(new Method("All", slots.Closed(box, element), [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = sight,
            Body = HandBuiltModel.Block(HandBuiltRefinements.Evaluate(creation)),
        });
        Method(parent, "All", slots.Closed(box, parent.TypeParametersList[0]));
        parent.BaseAbstractTypes.Add(slots.Closed(sight, parent.TypeParametersList[0]));
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([parent.TypeParametersList[0], text]);
        _ = slots.Closed(parent, Named("view"));

        var other = HandBuiltModel.Class("Other");
        other.BaseAbstractTypes.Add(slots.Closed(sight, answeredBy == "default" ? Named("view") : slots.Int));
        _ = slots.Refinements.Built.Model.RegisterType(other);
        Runs();

        Assert.True(Copied(parent));
        Assert.Equal(copied, Copied(sight));
    }

    [Theory]
    [InlineData("sound", false)]
    [InlineData("local", true)]
    public void AnAnsweredDefaultKeepsTheAbstractGenericWhereItsResultBecomesAView(string target, bool copied)
    {
        var sound = new AbstractType("ISound<>", "Probe", new Scope(null), null, null) { Assembly = sight.Assembly };
        sound.TypeParametersList.Add(new TypeParameter("T", 0, sound.Scope, sound));
        box.BaseAbstractTypes.Add(slots.Closed(sound, box.TypeParametersList[0]));
        _ = slots.Refinements.Built.Model.RegisterType(sight);
        var element = sight.TypeParametersList[0];
        sight.MethodsList.Add(new Method("All", slots.Closed(box, element), [], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = sight, Body = HandBuiltModel.Block() });
        Method(parent, "All", slots.Closed(box, parent.TypeParametersList[0]));
        parent.BaseAbstractTypes.Add(slots.Closed(sight, parent.TypeParametersList[0]));
        _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([parent.TypeParametersList[0], text]);
        _ = slots.Closed(parent, Named("view"));

        var result = slots.Closed(box, Named("view"));
        var read = Call(HandBuiltRefinements.Local(slots.Closed(sight, Named("view")), "s"), sight.MethodsList[0], result);
        Runs(HandBuiltRefinements.Need(read, target == "sound" ? slots.Closed(sound, Named("view")) : result));

        Assert.True(Copied(parent));
        Assert.Equal(copied, Copied(sight));
    }

    [Theory]
    [InlineData("element", true)]
    [InlineData("element", false)]
    [InlineData("tuple", true)]
    [InlineData("array", true)]
    [InlineData("function", true)]
    [InlineData("known", true)]
    [InlineData("known", false)]
    public void AForwarderIsSpelledAsTheAbstractItImplementsDeclaresTheSlot(string returned, bool copied)
    {
        var element = sight.TypeParametersList[0];
        Answers("method");
        Method(sight, "Pick", returned switch
        {
            "tuple" => new TupleType([element, slots.Int]),
            "array" => slots.Closed(slots.Array, element, slots.Literal(1)),
            "function" => new FunctionType([element], element),
            _ => element,
        }, element);
        if(copied)
        {
            parent.BaseAbstractTypes.Add(slots.Closed(sight, parent.TypeParametersList[0]));
            _ = slots.Refinements.Built.Interner.GetOrCreateUnionType([parent.TypeParametersList[0], text]);
            _ = slots.Closed(parent, Named("view"));
        }

        var closing = slots.Closed(sight, Named(returned == "known" ? "known" : "view"));
        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, new DiagnosticBag());
        Assert.Equal(copied, UnionSpecialization.Specializes(sight));

        var slot = sight.MethodsList[1];
        var forwarder = MethodEmitter.Forwarder(slot, slot, "Pick", new DiagnosticBag(), TypeSubstitution.ForReceiver(closing)).Signature;
        Assert.Equal(copied ? Declared(slot, closing) : returned == "known" ? "Box<int> Pick(Box<int> x)" : "Box<object> Pick(Box<object> x)", forwarder.Replace("Probe.", "", StringComparison.Ordinal));
    }

    private static InvocationExpression Call(Expression receiver, Method method, IMistType result)
    {
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, result, member: new MethodGroupResult([method])), [], result, method, []);
    }

    private void Runs(params Statement[] statements)
    {
        var caller = HandBuiltModel.Class("Caller");
        caller.MethodsList.Add(new Method("Run", slots.Int, [], new MemberModifiers()) { DeclaringType = caller, Body = HandBuiltModel.Block(statements) });
        _ = slots.Refinements.Built.Model.RegisterType(caller);
        slots.Refinements.Built.Model.AddSelfAssembly("Probe").CompilationUnits.Add(new CompilationUnit { SourcePath = "hand-built.mist", Types = { sight, parent, box, caller } });
    }

    private void Forwarded(AbstractType type, string returned)
    {
        var name = $"Read{type.Name}";
        Method(type, name, returned == "known" ? slots.Int : type.TypeParametersList[0], type.TypeParametersList[0], new NamedTupleType(new TupleType([slots.Int, slots.Int]), ["a", "b"]));
        Method(parent, name, returned == "known" ? slots.Int : parent.TypeParametersList[0], parent.TypeParametersList[0], new NamedTupleType(new TupleType([slots.Int, slots.Int]), ["x", "y"]));
        parent.BaseAbstractTypes.Add(slots.Closed(type, parent.TypeParametersList[0]));
    }

    private static string Declared(Method slot, ConstructedType closing)
    {
        using var copy = TypeEmitter.Specializing(closing);
        return MethodEmitter.EmitSignature(slot, new DiagnosticBag()).Replace("Probe.", "", StringComparison.Ordinal);
    }

    private static Method Taking(MemberType type)
    {
        var element = new TypeParameter("U", 0, type.Scope, null);
        var method = new Method("Take", type.TypeParametersList[0], [new Parameter("u", element)], new MemberModifiers { Accessibility = Accessibility.Public }) { DeclaringType = type };
        element.DeclaringMethod = method;
        method.TypeParametersList.Add(element);
        type.MethodsList.Add(method);
        return method;
    }

    private ClassType Within(ClassType outer, string name, Accessibility access)
    {
        var nested = new ClassType(name, "Probe", outer.Scope, outer, null) { Modifiers = new MemberModifiers { Accessibility = access } };
        outer.NestedTypes.Add(nested);
        _ = slots.Refinements.Built.Model.RegisterType(nested);
        return nested;
    }

    private Method Read(MemberType type, string answer)
    {
        var element = type.TypeParametersList[0];
        var isSlot = type is AbstractType;
        IMistType pair = new NamedTupleType(new TupleType([slots.Int, slots.Int]), isSlot ? ["a", "b"] : ["x", "y"]);
        Method(type, "Read", element, answer == "tuple names" ? [pair] : []);
        var method = type.MethodsList[^1];

        if(answer == "weaker")
        {
            var parameter = new TypeParameter("U", 0, type.Scope, type);
            parameter.ConstraintsList.AddRange(isSlot ? [new KeywordConstraint(TypeParameterConstraintKind.Class)] : []);
            method.TypeParametersList.Add(parameter);
        }

        return method;
    }

    private void Answers(string slot)
    {
        foreach(var type in new MemberType[] { sight, parent })
        {
            var element = type.TypeParametersList[0];

            switch(slot)
            {
                case "method":
                    Method(type, "Read", element);
                    break;
                case "qualified":
                    type.MethodsList.Add(new Method("Read", element, [], new MemberModifiers())
                    {
                        DeclaringType = type,
                        ImplementedClosing = type is AbstractType ? null : slots.Closed(sight, element),
                    });
                    break;
                case "parameter":
                    Method(type, "Take", slots.Int, element);
                    break;
                case "property":
                    type.PropertiesList.Add(new Property("Held", element, new MemberModifiers()) { DeclaringType = type });
                    break;
                case "indexer":
                    type.IndexersList.Add(new Indexer(element, [new Parameter("i", slots.Int)], new MemberModifiers()) { DeclaringType = type });
                    break;
                case "other":
                    Method(type, "Size", slots.Int);
                    Method(type, type is AbstractType ? "Size" : "Read", type is AbstractType ? slots.Int : element);
                    break;
                default:
                    break;
            }
        }
    }

    private static void Method(MemberType type, string name, IMistType returns, params IMistType[] taken)
    {
        Method(type, name, returns, Accessibility.Public, taken);
    }

    private static void Method(MemberType type, string name, IMistType returns, Accessibility access, params IMistType[] taken)
    {
        type.MethodsList.Add(new Method(name, returns, [.. taken.Select(each => new Parameter("x", each))], new MemberModifiers { Accessibility = access }) { DeclaringType = type });
    }

    private bool Copied(MemberType type, DiagnosticBag? diagnostics = null)
    {
        using var specialization = UnionSpecialization.Enter(slots.Refinements.Built.Model, diagnostics ?? new DiagnosticBag());
        return UnionSpecialization.Specializes(type);
    }

    private TupleLiteralExpression Pair(IMistType first, TupleType target)
    {
        return Pair(HandBuiltRefinements.Local(first, "k"), target);
    }

    private TupleLiteralExpression Pair(Expression first, TupleType target)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), [first, HandBuiltModel.Literal(slots.Int, 3L)], [null, null], target);
    }

    private IMistType Named(string name)
    {
        return name switch
        {
            "view" => slots.Closed(box, UnknownType.Instance),
            "known" => slots.Closed(box, slots.Int),
            "derived" => HandBuiltModel.Class("Y", slots.Closed(box, UnknownType.Instance)),
            "derived known" => HandBuiltModel.Class("Y", slots.Closed(box, slots.Int)),
            "derived generic" => Nested(UnknownType.Instance, slots.Int),
            "derived view" => Nested(UnknownType.Instance, UnknownType.Instance),
            "abstract" => slots.Closed(sight, UnknownType.Instance),
            "objects" or "abstracts" or "views" => slots.Closed(slots.Array, Named(name switch { "objects" => "unknown", "abstracts" => "abstract", _ => "view" }), slots.Literal(1)),
            _ => UnknownType.Instance,
        };
    }

    private IMistType Nested(IMistType held, IMistType argument)
    {
        var type = Generic("Z<>");
        type.BaseType = slots.Closed(box, held);
        return slots.Closed(type, argument);
    }

    private ClassType Generic(string name)
    {
        var type = HandBuiltModel.Class(name);
        type.Modifiers = new MemberModifiers { Accessibility = Accessibility.Public };
        type.TypeParametersList.Add(new TypeParameter("T", 0, type.Scope, type));
        _ = slots.Refinements.Built.Model.RegisterType(type);
        return type;
    }

    private static Constructor Chained(ClassType owner, IMistType taken)
    {
        var constructor = new Constructor(owner.Name, owner, [new Parameter("k", taken)], new MemberModifiers()) { DeclaringType = owner };
        owner.ConstructorsList.Add(constructor);
        return constructor;
    }

    private static SwitchArm Arm(IMistType type)
    {
        return new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), type, null), null, HandBuiltRefinements.Local(type, "v"));
    }

    private void Derived(IMistType closing, Constructor chained, IMistType target, IMistType argument)
    {
        Derived(closing, chained, target, HandBuiltRefinements.Local(argument, "k"));
    }

    private void Derived(IMistType closing, Constructor chained, IMistType target, Expression argument)
    {
        var derived = HandBuiltModel.Class("H", slots.Closed(parent, closing));
        Chain(derived, chained, target, argument);
        _ = slots.Refinements.Built.Model.RegisterType(derived);
    }

    private static void Chain(ClassType derived, Constructor chained, IMistType target, Expression argument)
    {
        var constructor = new Constructor(derived.Name, derived, [new Parameter("k", argument.Type)], new MemberModifiers())
        {
            DeclaringType = derived,
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = chained,
            ChainParameterTypes = [target],
        };
        constructor.ChainArgumentsList.Add(argument);
        derived.ConstructorsList.Add(constructor);
    }
}