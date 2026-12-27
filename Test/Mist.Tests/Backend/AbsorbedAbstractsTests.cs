using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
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

/// <summary>
/// A derived struct converts to an abstract its base implements (specs/struct-inheritance 1.2, 3.4 and 6.4), so the C#
/// struct lists that interface itself: C# structs inherit none.
/// </summary>
[Trait("Tier", "2")]
public sealed class AbsorbedAbstractsTests
{
    private readonly HandBuiltModel model = new();

    [Fact]
    public void ADerivedStruct_AnswersItsOwnAbstractsThenEachAncestors_AndASharedOneOnce()
    {
        var (first, second, own) = (Abstract("IFirst"), Abstract("ISecond"), Abstract("IOwn"));
        var root = Struct("Root", null, first, second);
        var middle = Struct("Middle", root, second);
        var leaf = Struct("Leaf", middle, own, first);

        Assert.Equal(["Probe.IOwn", "Probe.IFirst", "Probe.ISecond"], Names(AbsorbedAbstracts.Declared(leaf)));
    }

    [Fact]
    public void AnAbstractOfAGenericAncestor_IsClosedByEveryBaseClauseOnTheWay()
    {
        var hold = Abstract("IHold<>");
        hold.TypeParametersList.Add(new TypeParameter("T", 0, hold.Scope, hold));
        var root = Generic("Root<>");
        root.BaseAbstractTypes.Add(new ConstructedType(hold, [root.TypeParametersList[0]]));
        var middle = Generic("Middle<>");
        middle.BaseType = new ConstructedType(root, [middle.TypeParametersList[0]]);
        var leaf = Struct("Leaf", new ConstructedType(middle, [model.Type("Int32")]));

        var reached = Assert.IsType<ConstructedType>(Assert.Single(SlotLift.Reached(leaf)));

        Assert.Same(hold, reached.Definition);
        Assert.Same(model.Type("Int32"), Assert.Single(reached.TypeArguments));
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public void ASpecializedProjection_ListsOnlyTheAbstractsItsElementLetsItAnswer(bool ownedElement, int expected)
    {
        var walk = Abstract("IWalk<>");
        walk.TypeParametersList.Add(new TypeParameter("U", 0, walk.Scope, walk));
        var holder = HandBuiltModel.Class("Rack<>");
        var slot = new TypeParameter("T", 0, holder.Scope, holder) { ProjectedOwnership = OwnershipKind.Owned };
        holder.TypeParametersList.Add(slot);
        holder.BaseAbstractTypes.Add(new ConstructedType(walk, [CopyingMembers.CopiedSlot(holder)]));
        IMistType element = ownedElement ? HandBuiltModel.OwnedClass("Engine") : model.Type("String");

        using var specialization = UnionSpecialization.Enter(model.Model, new DiagnosticBag());
        using var copy = UnionSpecialization.For(new ConstructedType(holder, [element]));

        Assert.Equal(expected, AbsorbedAbstracts.Declared(holder).Count);
        Assert.Equal(expected, AbsorbedAbstracts.WithWithheld(holder).Count);
    }

    [Fact]
    public void AWithBlockOnTheBase_ReachesTheDerivedStruct()
    {
        var shown = Abstract("IShow");
        var root = Struct("Root");
        var conformance = new ConformanceDeclaration(root, shown, "Probe", [], [], HandBuiltModel.Node());
        root.ConformancesList.Add(conformance);
        var leaf = Struct("Leaf", root);

        Assert.Same(conformance, Assert.Single(AbsorbedAbstracts.Conformances(leaf)));
        Assert.Same(shown, Assert.Single(SlotLift.Reached(leaf)));
    }

    [Fact]
    public void TheCopyAnAncestorPromisesOfItself_IsNotPromisedByTheDerivedStruct()
    {
        var (clone, shown) = (Abstract("ICopy"), Abstract("IShow"));
        var root = Struct("Root", null, clone, shown);
        root.DerivedCloneConformance = clone;

        Assert.Equal(["Probe.IShow"], Names(AbsorbedAbstracts.Declared(Struct("Leaf", root))));
        Assert.Equal(["Probe.ICopy", "Probe.IShow"], Names(AbsorbedAbstracts.Declared(root)));
    }

    [Fact]
    public void ADerivedClass_AnswersOnlyItsOwnAbstracts()
    {
        var root = HandBuiltModel.Class("Root");
        root.BaseAbstractTypes.Add(Abstract("IFirst"));
        var leaf = HandBuiltModel.Class("Leaf", root);

        Assert.Empty(AbsorbedAbstracts.Declared(leaf));
        Assert.Empty(SlotLift.Reached(leaf));
    }

    [Fact]
    public void TheEmittedDerivedStruct_ListsTheBasesInterfaceAndCarriesTheMemberThatFillsIt()
    {
        var hold = Abstract("IHold");
        hold.MethodsList.Add(new Method("Held", model.Type("Int32"), [], DeclarationFragments.Public) { DeclaringType = hold });
        var root = Struct("Root", null, hold);
        root.MethodsList.Add(new Method("Held", model.Type("Int32"), [], DeclarationFragments.Public)
        {
            DeclaringType = root,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(model.Type("Int32"), 4L), model.Type("Int32"))),
        });

        var text = Emit(Struct("Leaf", root));

        Assert.Contains("struct Leaf : IHold", text, StringComparison.Ordinal);
        Assert.Contains("public readonly int Held()", text, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOperatorSlotOfTheBasesAbstract_IsFilledThroughTheBasesOperator()
    {
        var sums = Abstract("ISums");
        var root = Struct("Root", null, sums);
        sums.OperatorsList.AddRange([slot(OperatorKind.Plus, "left", "right"), slot(OperatorKind.Minus, "value")]);
        root.OperatorsList.AddRange([declared(OperatorKind.Plus, "a", "b"), declared(OperatorKind.Minus, "a")]);

        var text = Emit(Struct("Leaf", Struct("Middle", root)));

        Assert.Contains("static Root ISums.operator +(Root a, Root b) => a + b;", text, StringComparison.Ordinal);
        Assert.Contains("static Root ISums.operator -(Root a) => -a;", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ISums.operator", Emit(root), StringComparison.Ordinal);

        Operator slot(OperatorKind kind, params string[] names)
        {
            return new Operator(kind, root, operands(names), new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public }) { DeclaringType = sums, IsClrStaticInterfaceSlot = true };
        }

        Operator declared(OperatorKind kind, params string[] names)
        {
            return new Operator(kind, root, operands(names), new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public }) { DeclaringType = root, Body = HandBuiltModel.Block() };
        }

        List<Parameter> operands(string[] names)
        {
            return [.. names.Select(name => new Parameter(name, root))];
        }
    }

    [Theory]
    [InlineData(Accessibility.Public, true)]
    [InlineData(Accessibility.Private, false)]
    public void AQualifiedMemberOfTheBase_ImplementsItsClosingOnlyWhereTheDerivedStructListsIt(Accessibility access, bool listed)
    {
        var outer = HandBuiltModel.Class("Outer");
        var hidden = new AbstractType("IHidden", "Probe", new Scope(null), outer, null) { Modifiers = new MemberModifiers { Accessibility = access } };
        hidden.MethodsList.Add(new Method("Held", model.Type("Int32"), [], DeclarationFragments.Public) { DeclaringType = hidden });
        var root = Struct("Root", null, hidden);
        root.MethodsList.Add(new Method("Held", model.Type("Int32"), [], DeclarationFragments.Public)
        {
            DeclaringType = root,
            ImplementedClosing = hidden,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(model.Type("Int32"), 4L), model.Type("Int32"))),
        });

        var text = Emit(Struct("Leaf", root));

        Assert.Contains("int __Held_Root0()", text, StringComparison.Ordinal);
        Assert.Equal(listed, text.Contains("struct Leaf :", StringComparison.Ordinal));
        Assert.Equal(listed, text.Contains("IHidden.Held()", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false, false, true)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    public void AQualifiedMemberOfTheBase_YieldsToTheMemberOfAStructThatListsTheClosingAgain(bool lists, bool declares, bool implements)
    {
        var hold = Contract("IHold");
        var child = Abstract("IChild");
        child.BaseAbstractTypes.Add(hold);
        var root = Struct("Root", null, hold);
        _ = Held(root, hold);
        _ = Size(root, hold);
        var again = Struct("Again", root, lists ? [child] : []);
        if(declares)
        {
            _ = Held(again);
            _ = Size(again);
        }

        foreach(var text in new[] { Emit(again), Emit(Struct("Leaf", again)) })
        {
            Assert.Equal(implements, text.Contains("IHold.Held()", StringComparison.Ordinal));
            Assert.Equal(implements, text.Contains("IHold.Size", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void AClosingListedAgain_IsAnsweredByTheNearestStructThatFillsIt()
    {
        var hold = Contract("IHold");
        var root = Struct("Root", null, hold);
        var qualified = Held(root, hold);
        var middle = Struct("Middle", root);
        _ = Held(middle);

        Assert.Same(qualified, answer(middle));
        Assert.Null(answer(Struct("Leaf", middle, hold)));
        Assert.Same(qualified, answer(Struct("Other", root, hold)));

        Method? answer(StructType type)
        {
            return QualifiedAnswers.Method(CloneDerivation.Empty, type, hold, hold.MethodsList[0], TypeSubstitution.Empty, interner: null);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWithBlockOnTheDerivedStruct_AnswersAheadOfTheBaseThatListsTheAbstract(bool qualified)
    {
        var hold = Contract("IHold");
        var root = Struct("Root", null, hold);
        _ = Held(root, qualified ? hold : null);
        _ = Size(root, qualified ? hold : null);
        var middle = Struct("Middle", root);
        var own = Map(middle, hold);

        foreach(var type in new[] { middle, Struct("Leaf", middle) })
        {
            var text = Emit(type);
            Assert.Contains("int IHold.Held() => this.Own();", text, StringComparison.Ordinal);
            Assert.Contains("int IHold.Size { get => this.Wide; }", text, StringComparison.Ordinal);
            Assert.DoesNotContain("this.__", text, StringComparison.Ordinal);
        }

        Assert.Equal(qualified ? own.Name : null, QualifiedCall.Name(middle, hold.MethodsList[0]));
    }

    [Theory]
    [InlineData(false, false, 2)]
    [InlineData(false, true, 2)]
    [InlineData(true, false, 2)]
    [InlineData(true, true, 0)]
    public void AWithBlockOnTheBase_AnswersUnlessANearerStructListsTheClosingAgainAndFillsIt(bool lists, bool fills, int answered)
    {
        var hold = Contract("IHold");
        var child = Abstract("IChild");
        child.BaseAbstractTypes.Add(hold);
        var root = Struct("Root");
        _ = Map(root, hold);
        var again = Struct("Again", root, lists ? [child] : []);
        if(fills)
        {
            _ = Held(again);
            _ = Size(again);
        }

        Assert.Equal(answered, AbsorbedAbstracts.Mappings(again).Count);
        Assert.Equal(answered > 0, Emit(again).Contains("IHold.Held()", StringComparison.Ordinal));
    }

    [Fact]
    public void AWithBlockOnTheBase_YieldsTheSlotANearerStructQualifiesAndKeepsTheOther()
    {
        var hold = Contract("IHold");
        var root = Struct("Root");
        _ = Map(root, hold);
        var again = Struct("Again", root, hold);
        _ = Held(again, hold);

        _ = Assert.IsType<PropertyMapping>(Assert.Single(AbsorbedAbstracts.Mappings(again)));
    }

    [Theory]
    [InlineData("listed", "__Held_Root0", "__Size_Root0")]
    [InlineData("mapped", "__Held_Root0", "__Size_Root0")]
    [InlineData("qualified", "__Held_Root0", "__Size_Root0")]
    public void ABodyOfTheBase_CallsTheSlotsQualifiedMemberWhateverTheDerivedStructAnswers(string answer, string held, string size)
    {
        var hold = Contract("IHold");
        var root = Struct("Root", null, hold);
        _ = Held(root, hold);
        _ = Size(root, hold);
        Calls(root, hold);
        var again = Struct("Again", root, answer == "mapped" ? [] : [hold]);
        if(answer == "mapped")
        {
            _ = Map(again, hold);
        }
        else
        {
            _ = Held(again, answer == "qualified" ? hold : null);
            _ = Size(again, answer == "qualified" ? hold : null);
        }

        foreach(var text in new[] { Emit(again), Emit(Struct("Leaf", again)) })
        {
            Assert.Contains($"return {held}();", text, StringComparison.Ordinal);
            Assert.Contains($"return this.{size};", text, StringComparison.Ordinal);
            Assert.Contains($"return {held};", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ABodyOfTheBase_RunsTheDefaultItWasWrittenAgainstWhereTheDerivedStructQualifiesTheSlot()
    {
        var hold = Contract("IHold", answered: true);
        var root = Struct("Root", null, hold);
        Calls(root, hold);
        var again = Struct("Again", root, hold);
        _ = Held(again, hold);
        _ = Size(again, hold);

        var copy = Assert.Single(DefaultMemberDuplication.For(again, again.MethodsList));

        Assert.Equal([root], copy.CalledFrom);
        Assert.Contains($"return {copy.GeneratedName}();", Emit(again), StringComparison.Ordinal);
    }

    [Fact]
    public void AQualifiedMemberNoAncestorBodyCalls_IsNotCopiedBesideTheDerivedStructsOwn()
    {
        var hold = Contract("IHold");
        var root = Struct("Root", null, hold);
        _ = Held(root, hold);
        _ = Size(root, hold);
        var again = Struct("Again", root, hold);
        _ = Held(again, hold);
        _ = Size(again, hold);

        Assert.DoesNotContain("_Root0", Emit(again), StringComparison.Ordinal);
    }

    [Fact]
    public void ABodyOfAStructWithAWithBlock_CallsThatBlocksMemberWhereAFurtherStructMapsTheSlotAgain()
    {
        var hold = Contract("IHold");
        var root = Struct("Root", null, hold);
        _ = Held(root, hold);
        _ = Size(root, hold);
        var middle = Struct("Middle", root);
        _ = Map(middle, hold);
        Calls(middle, hold);
        var leaf = Struct("Leaf", middle);
        _ = Map(leaf, hold, "Other", "Broad");

        var text = Emit(leaf);

        Assert.Contains("return Own();", text, StringComparison.Ordinal);
        Assert.Contains("return this.Wide;", text, StringComparison.Ordinal);
        Assert.Contains("int IHold.Held() => this.Other();", text, StringComparison.Ordinal);
    }

    [Fact]
    public void ACallAnAncestorWrote_RunsTheAncestorsAnswerWhateverOtherClosingTheDerivedStructQualifies()
    {
        var shape = new QualifiedFixture();
        var root = Struct("Root", null, shape.OfInt);
        var kept = QualifiedFixture.Qualified(root, shape.OfInt, "Pick", shape.Integer);
        var more = Struct("More", root, shape.OfInt, shape.OfText);
        var other = QualifiedFixture.Qualified(more, shape.OfText, "Pick", shape.Text);
        _ = DeclarationFragments.Method(more, "Pick", shape.Integer);

        Assert.Equal(QualifiedCall.HiddenName(kept), QualifiedCall.Name(root, shape.Slot, writer: root));
        Assert.Equal(QualifiedCall.HiddenName(kept), QualifiedCall.Name(more, shape.Slot, writer: root));
        Assert.Equal(QualifiedCall.HiddenName(other), QualifiedCall.Name(more, shape.Slot, writer: more));
        Assert.Equal(QualifiedCall.HiddenName(kept), QualifiedCall.Name(more, shape.Slot, shape.OfInt, writer: root));
    }

    [Fact]
    public void ADefaultOfAWithheldAbstract_IsStillRestatedOnTheDerivedStruct()
    {
        var hidden = new AbstractType("IHidden", "Probe", new Scope(null), HandBuiltModel.Class("Outer"), null)
        {
            Modifiers = new MemberModifiers { Accessibility = Accessibility.Private },
        };
        var label = new Method("Label", model.Type("Int32"), [], DeclarationFragments.Public) { DeclaringType = hidden, Body = HandBuiltModel.Block() };
        hidden.MethodsList.Add(label);
        var leaf = Struct("Leaf", Struct("Root", null, hidden));

        Assert.Empty(AbsorbedAbstracts.Declared(leaf));
        Assert.Same(label, Assert.Single(DefaultMemberDuplication.For(leaf, [])).Method);
    }

    [Fact]
    public void ADefaultOfTheBasesAbstract_IsRestatedOnTheDerivedStruct()
    {
        var shown = Abstract("IShow");
        var label = new Method("Label", model.Type("Int32"), [], DeclarationFragments.Public)
        {
            DeclaringType = shown,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(model.Type("Int32"), 4L), model.Type("Int32"))),
        };
        shown.MethodsList.Add(label);

        Assert.Same(label, Assert.Single(DefaultMemberDuplication.For(Struct("Leaf", Struct("Root", null, shown)), [])).Method);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("field")]
    [InlineData("property")]
    [InlineData("type")]
    public void ADefaultOfTheBasesAbstract_LeavesItsNameToTheDerivedStruct(string? taken)
    {
        var shown = Abstract("IShow");
        var label = Default(shown, "Label");
        var root = Struct("Root", null, shown);
        root.MethodsList.Add(new Method("Again", label.ReturnType, [], DeclarationFragments.Public)
        {
            DeclaringType = root,
            Body = HandBuiltModel.Block(CloneFragments.Return(CloneFragments.Call(label, new ThisExpression(HandBuiltModel.Node(), root), 40))),
        });
        var leaf = Struct(taken == "type" ? "Label" : "Leaf", root);
        if(taken == "field")
        {
            leaf.FieldsList.Add(new Field("Label", model.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = leaf });
        }
        else if(taken == "property")
        {
            _ = Size(leaf, name: "Label");
        }

        var called = QualifiedCall.Name(leaf, label);

        Assert.StartsWith("__mistDefault", called, StringComparison.Ordinal);
        var text = Emit(leaf);
        Assert.Contains($"int {called}()", text, StringComparison.Ordinal);
        Assert.Contains($"return this.{called}();", text, StringComparison.Ordinal);
        Assert.DoesNotContain("int Label()", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Byte")]
    [InlineData("String")]
    public void AnOverloadOfTheDerivedStruct_LeavesACallMistResolvedToTheBasesDefaultToItsGeneratedName(string parameter)
    {
        var shown = Abstract("IShow");
        var label = Default(shown, "Label", new Parameter("value", model.Type("Int32")));
        var root = Struct("Root", null, shown);
        var middle = Struct("Middle", root);
        var overload = Overload(middle, new Parameter("value", model.Type(parameter)));
        middle.MethodsList.Add(overload);

        foreach(var type in new[] { middle, Struct("Leaf", middle) })
        {
            var called = QualifiedCall.Name(type, label);
            Assert.StartsWith("__mistDefault", called, StringComparison.Ordinal);
            Assert.Null(QualifiedCall.Name(type, overload));
            var text = Emit(type);
            Assert.Contains($"public int {called}(int value)", text, StringComparison.Ordinal);
            Assert.DoesNotContain("int Label(int value)", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void AnOverloadOfTheStructThatListsTheAbstract_LeavesACallOfTheDefaultToItsGeneratedName()
    {
        var shown = Abstract("IShow");
        var label = Default(shown, "Label", new Parameter("value", model.Type("Int32")));
        var root = Struct("Root", null, shown);
        root.MethodsList.Add(Overload(root, new Parameter("value", model.Type("Byte"))));
        var leaf = Struct("Leaf", root);

        Assert.StartsWith("__mistDefault", QualifiedCall.Name(leaf, label), StringComparison.Ordinal);
        Assert.DoesNotContain("OverloadResolutionPriority", Emit(leaf), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("field")]
    [InlineData("property")]
    public void ADefaultWithTheSignatureOfAnObjectMember_AnswersItsClosingAndLeavesItsNameToTheDerivedStruct(string? taken)
    {
        var shown = Abstract("IShow");
        var hash = Default(shown, "GetHashCode");
        var leaf = Struct("Leaf", Struct("Root", null, shown));
        if(taken == "field")
        {
            leaf.FieldsList.Add(new Field("GetHashCode", model.Type("Int32"), OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = leaf });
        }
        else if(taken == "property")
        {
            _ = Size(leaf, name: "GetHashCode");
        }

        var (called, text) = (QualifiedCall.Name(leaf, hash), Emit(leaf));

        Assert.StartsWith("__mistDefault", called, StringComparison.Ordinal);
        Assert.Contains($"int IShow.GetHashCode() => this.{called}();", text, StringComparison.Ordinal);
        Assert.DoesNotContain("public int GetHashCode()", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DefaultsOfTwoAbstractsWithTheSignatureOfAnObjectMember_EachAnswerTheirOwn(bool inherited)
    {
        var (say, tag) = (Abstract("ISay"), Abstract("ITag"));
        var defaults = new[] { Default(say, "GetHashCode"), Default(tag, "GetHashCode") };
        var type = inherited ? Struct("Leaf", Struct("Root", null, say), tag) : Struct("Leaf", null, say, tag);

        var names = defaults.Select(method => QualifiedCall.Name(type, method, method.DeclaringType)).ToList();

        Assert.Equal(2, names.Distinct().Count());
        var text = Emit(type);
        Assert.Contains($"int ISay.GetHashCode() => this.{names[0]}();", text, StringComparison.Ordinal);
        Assert.Contains($"int ITag.GetHashCode() => this.{names[1]}();", text, StringComparison.Ordinal);
        Assert.DoesNotContain("public int GetHashCode()", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, false, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    public void ADefaultThatMayWriteItsStruct_AnswersItsClosingOnTheStructItself(bool competing, bool isReadonly, bool isReadonlyDefault, bool answers)
    {
        var (say, tag) = (Abstract("ISay"), Abstract("ITag"));
        var step = new Method("Step", model.Type("Int32"), [], DeclarationFragments.Public) { DeclaringType = say };
        var next = new Method("Next", step.ReturnType, [], DeclarationFragments.Public with { IsReadonly = isReadonlyDefault })
        {
            DeclaringType = say,
            Body = HandBuiltModel.Block(new ReturnStatement(
                new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), step), [], step.ReturnType, step, []), step.ReturnType)),
        };
        say.MethodsList.AddRange([next, step]);
        _ = Default(tag, "Next");
        var type = new StructType("Leaf", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public with { IsReadonly = isReadonly } };
        if(competing)
        {
            type.BaseAbstractTypes.AddRange([say, tag]);
        }
        else
        {
            type.BaseType = Struct("Root", null, say);
        }

        var (called, text) = (QualifiedCall.Name(type, next, say), Emit(type));

        Assert.Equal(answers, text.Contains($"int ISay.Next() => this.{called}();", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, "Int32", "Probe.IVal<int>,Probe.IVal<string>")]
    [InlineData("Int32", "Int32", "Probe.IVal<string>")]
    [InlineData(null, "String", "Probe.IVal<string>")]
    [InlineData("String", "String", "")]
    public void ADefaultWithTheSignatureOfAnObjectMember_AnswersEachCSharpInterfaceNoMemberAnswers(string? qualified, string other, string answered)
    {
        var contract = Abstract("IVal<>");
        contract.TypeParametersList.Add(new TypeParameter("T", 0, contract.Scope, contract));
        _ = Default(contract, "GetHashCode");
        var text = model.Type("String");
        var first = new ConstructedType(contract, [model.Type(other)]);
        var second = new ConstructedType(contract, [other == "String" ? new UnionType([text, model.Type("Void")]) : text]);
        var type = Struct("Leaf", null, first, second);
        if(qualified is not null)
        {
            _ = QualifiedFixture.Qualified(type, first, "GetHashCode", model.Type("Int32"));
        }

        Assert.Equal(answered, string.Join(",", DefaultMemberDuplication.For(type, type.MethodsList)
            .Where(entry => entry.AnswersClosing).Select(entry => TypeNameEmitter.Emit(entry.Closing))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADefaultWithTheSignatureOfAnObjectMember_AnswersAClosingWhoseWithBlockMapsOtherSlots(bool mapped)
    {
        var hold = Contract("IHold");
        var hash = Default(hold, "GetHashCode");
        var root = Struct("Root", null, hold);
        _ = Held(root);
        _ = Size(root);
        var leaf = Struct("Leaf", root);
        _ = Map(leaf, hold);
        if(mapped)
        {
            leaf.ConformancesList[0] = new ConformanceDeclaration(leaf, hold, "Probe",
                [.. leaf.ConformancesList[0].Mappings, new MethodMapping(leaf.MethodsList[0], hash, hold)], [], HandBuiltModel.Node());
        }

        var called = QualifiedCall.Name(leaf, hash);

        Assert.Equal(mapped, !Emit(leaf).Contains($"int IHold.GetHashCode() => this.{called}();", StringComparison.Ordinal));
        Assert.Equal(mapped, called?.StartsWith("__mistDefault", StringComparison.Ordinal) != true);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ADefaultWithTheSignatureOfAnObjectMember_RunsOnACopyTheStructTakesBackWhereOnlyAWithBlockConforms(bool derived, bool isReadonly)
    {
        var hold = Contract("IHold");
        _ = Default(hold, "GetHashCode");
        _ = Default(hold, "Other");
        var root = isReadonly ? new StructType("Root", "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public with { IsReadonly = true } } : Struct("Root");
        _ = Map(root, hold);
        var type = derived ? Struct("Leaf", root) : root;

        var text = Emit(type);

        Assert.Contains("int IHold.GetHashCode()", text, StringComparison.Ordinal);
        Assert.Contains(".GetHashCode\u01C0Default();", text, StringComparison.Ordinal);
        Assert.Equal(!isReadonly, text.Contains($"this = ({type.Name})", StringComparison.Ordinal));
        Assert.DoesNotContain("Other", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("keeps", true)]
    [InlineData("ignores", false)]
    [InlineData("hands out", false)]
    [InlineData("captures", false)]
    [InlineData("calls one that hands out", false)]
    public void ADefaultOnlyAWithBlockReaches_RunsOnTheStructUnlessItsReceiverLeavesTheBody(string body, bool runs)
    {
        var hold = Contract("IHold");
        hold.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        var held = hold.MethodsList[0];
        var node = HandBuiltModel.Node();
        var self = new ThisExpression(node, hold);
        var integer = model.Type("Int32");
        var taken = Default(hold, "Taken", new Parameter("who", hold));
        var shares = written("Shares", new InvocationExpression(node, new MethodReferenceExpression(node, taken), [self], integer, taken, [hold]));
        var label = written("Label", body switch
        {
            "keeps" => bare(held),
            "ignores" => HandBuiltModel.Literal(integer, 4L),
            "hands out" => new InvocationExpression(node, new MethodReferenceExpression(node, taken), [self], integer, taken, [hold]),
            "captures" => new InvocationExpression(node, new LambdaExpression(node, [], bare(held), null, false, new FunctionType([], integer)), [], integer, null, []),
            _ => bare(shares),
        });
        var root = Struct("Root");
        _ = Map(root, hold);

        var entry = DefaultMemberDuplication.For(root, root.MethodsList).Find(each => ReferenceEquals(each.Method, label));

        Assert.Equal(runs, entry?.SelfName is not null);
        if(runs)
        {
            var text = Emit(root).ReplaceLineEndings("\n");
            Assert.Contains($"IHold.Label()\n        => {entry!.SelfName}<Root>(ref this);", text, StringComparison.Ordinal);
            Assert.Contains($"private static int {entry.SelfName}<ǀSelf>(ref ǀSelf @this)", text, StringComparison.Ordinal);
            Assert.Contains("return @this.Held();", text, StringComparison.Ordinal);
        }

        InvocationExpression bare(Method called)
        {
            return new InvocationExpression(node, new MethodReferenceExpression(node, called), [], integer, called, []);
        }

        Method written(string name, Expression value)
        {
            var method = new Method(name, integer, [], DeclarationFragments.Public)
            {
                DeclaringType = hold,
                Body = HandBuiltModel.Block(new ReturnStatement(value, integer)),
            };
            hold.MethodsList.Add(method);
            return method;
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ADefaultTheStructRunsAtClosingsThatDifferOnlyInNullability_AnswersTheirOneCSharpInterfaceOnce(bool competes, bool overloaded)
    {
        var box = Contract("IBox<>");
        box.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        var text = model.Type("String");
        var closings = new[] { new ConstructedType(box, [text]), new ConstructedType(box, [new UnionType([text, model.Type("Void")])]) };
        var type = Struct("Root");
        _ = Held(type);
        _ = Size(type);
        var (integer, wide) = (model.Type("Int32"), new Parameter("by", model.Type("Int64")));
        if(overloaded)
        {
            _ = CloneFragments.Method(box, "Put", integer, null, null, wide);
            _ = CloneFragments.Method(type, "Put", integer, HandBuiltModel.Block(), null, wide);
            _ = CloneFragments.Method(type, "Put", integer, HandBuiltModel.Block(), null, new Parameter("by", integer));
        }

        var note = Calling(box, "Note", box.MethodsList[^1], overloaded ? [HandBuiltModel.Literal(integer, 1L)] : []);
        if(competes)
        {
            foreach(var (closing, name) in closings.Zip(["ILeft", "IRight"]))
            {
                var child = Abstract(name);
                child.BaseAbstractTypes.Add(closing);
                _ = Calling(child, $"{name}Add", note);
                type.BaseAbstractTypes.Add(child);
            }

            var rival = Abstract("IRival");
            _ = Default(rival, "Note");
            type.BaseAbstractTypes.Add(rival);
        }
        else
        {
            type.ConformancesList.AddRange(closings.Select(closing => new ConformanceDeclaration(type, closing, "Probe", [], [], HandBuiltModel.Node())));
        }

        var running = DefaultMemberDuplication.For(type, type.MethodsList).FindAll(entry => ReferenceEquals(entry.Method, note));

        Assert.Equal(competes ? 2 : 1, running.Count);
        Assert.All(running, entry => Assert.Equal(competes && !overloaded, entry.SelfName is null));
        _ = Assert.Single(Regex.Matches(Emit(type), @"int \S*IBox<string\??>\.Note\(\)"));
    }

    [Theory]
    [InlineData("mapped", false, "this.Own()")]
    [InlineData("mapped", true, "this.Own()")]
    [InlineData("inherited", false, null)]
    [InlineData("inherited", true, null)]
    [InlineData("withheld", false, null)]
    [InlineData("listed again", false, "this.__Note_Root0()")]
    public void ADefaultBesideAnotherAnswerAtAClosingThatDiffersOnlyInNullability_AnswersOnlyWhereTheStructWritesNone(
        string other, bool competes, string? answer)
    {
        var box = Contract("IBox<>");
        box.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        var text = model.Type("String");
        var first = new ConstructedType(box, [text]);
        var second = new ConstructedType(box, [new UnionType([text, model.Type("Void")])]);
        var note = Calling(box, "Note", box.MethodsList[0]);
        var root = Struct("Root");
        _ = Held(root);
        _ = Size(root);
        if(other != "mapped")
        {
            root.BaseAbstractTypes.Add(first);
        }

        if(other is "inherited" or "listed again")
        {
            _ = QualifiedFixture.Qualified(root, first, "Note", model.Type("Int32"));
        }

        var type = other == "mapped" ? root : Struct("Leaf", root);
        if(other == "listed again")
        {
            type.BaseAbstractTypes.Add(first);
        }

        if(other == "mapped")
        {
            var own = CloneFragments.Method(type, "Own", model.Type("Int32"), HandBuiltModel.Block());
            type.ConformancesList.Add(new ConformanceDeclaration(type, first, "Probe", [new MethodMapping(own, note, first)], [], HandBuiltModel.Node()));
        }

        if(competes)
        {
            var child = Abstract("IChild");
            child.BaseAbstractTypes.Add(second);
            _ = Calling(child, "Add", note);
            var rival = Abstract("IRival");
            _ = Default(rival, "Note");
            type.BaseAbstractTypes.AddRange([child, rival]);
        }
        else
        {
            type.ConformancesList.Add(new ConformanceDeclaration(type, second, "Probe", [], [], HandBuiltModel.Node()));
        }

        var kept = DefaultMemberDuplication.For(type, type.MethodsList);
        var emitted = Emit(type);

        Assert.Equal(kept.Select(entry => entry.GeneratedName), DefaultMemberDuplication.For(type, DefaultMemberDuplication.Emitted(type)).Select(entry => entry.GeneratedName));
        var written = Assert.Single(Regex.Matches(emitted, @"int \S*IBox<string\??>\.Note\(\)\s+=> (.+);")).Groups[1].Value;
        if(answer is not null)
        {
            Assert.Equal(answer, written);
        }
        else
        {
            var running = Assert.Single(kept, entry => ReferenceEquals(entry.Method, note) && ContextKeys.Same(entry.Closing, second));
            Assert.Contains(running.Explicit ? running.SelfName! : running.GeneratedName!, written, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("mapped")]
    [InlineData("below")]
    [InlineData("child")]
    public void ADefaultOfTheBasesAbstract_CallsTheMemberTheDerivedStructsWithBlockNames(string shape)
    {
        var hold = Contract("IHold");
        var child = Abstract("IChild");
        child.BaseAbstractTypes.Add(hold);
        var root = Struct("Root", null, shape == "child" ? child : hold);
        _ = Held(root);
        _ = Size(root);
        var both = Default(shape == "child" ? child : hold, "Both");
        var middle = Struct("Middle", root);
        _ = Map(middle, hold);
        var type = shape == "below" ? Struct("Leaf", middle) : middle;

        Assert.DoesNotContain("int Both()", Emit(type), StringComparison.Ordinal);
        using var restating = QualifiedCall.Restating(type, both, []);
        var relay = QualifiedCall.Name(type, hold.MethodsList[0]);
        Assert.NotNull(relay);
        Assert.Contains($"int {relay}() => this.Own();", Emit(type), StringComparison.Ordinal);
        Assert.Equal("Wide", QualifiedCall.Name(type, hold.PropertiesList[0]));
    }

    [Fact]
    public void ADefaultOfAnAbstractTheDerivedStructListsAgain_KeepsItsNameAndCallsTheMappedMember()
    {
        var hold = Contract("IHold");
        var both = Default(hold, "Both");
        var root = Struct("Root", null, hold);
        _ = Held(root);
        _ = Size(root);
        var middle = Struct("Middle", root);
        _ = Map(middle, hold);
        var leaf = Struct("Leaf", middle, hold);

        Assert.Null(Assert.Single(DefaultMemberDuplication.For(leaf, leaf.MethodsList)).GeneratedName);
        using var restating = QualifiedCall.Restating(leaf, both, []);
        Assert.StartsWith("__conformance", QualifiedCall.Name(leaf, hold.MethodsList[0]), StringComparison.Ordinal);
        Assert.Contains("int IHold.Held() => this.Own();", Emit(leaf), StringComparison.Ordinal);
        Assert.Equal("Wide", QualifiedCall.Name(leaf, hold.PropertiesList[0]));
    }

    [Theory]
    [InlineData(false, false, "Wide")]
    [InlineData(true, false, "Wide")]
    [InlineData(false, true, null)]
    [InlineData(true, true, null)]
    public void ADefaultReadsTheMappedPropertyOfTheBaseUntilANearerTypeFillsTheSlot(bool isClass, bool fills, string? read)
    {
        var hold = Contract("IHold");
        var both = Default(hold, "Both");
        ConcreteType root = isClass ? HandBuiltModel.Class("Root") : Struct("Root");
        ConcreteType leaf = isClass ? HandBuiltModel.Class("Leaf") : Struct("Leaf");
        leaf.BaseType = root;
        leaf.BaseAbstractTypes.Add(hold);
        _ = Size(root);
        var wide = Size(root, name: "Wide");
        root.ConformancesList.Add(new ConformanceDeclaration(root, hold, "Probe", [new PropertyMapping(wide, hold.PropertiesList[0], hold)], [], HandBuiltModel.Node()));
        if(fills)
        {
            _ = Size(leaf);
        }

        using var restating = QualifiedCall.Restating(leaf, both, []);

        Assert.Equal(read, QualifiedCall.Name(leaf, hold.PropertiesList[0]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABodyOfTheBase_KeepsTheDefaultItCallsWhereTheDerivedStructsWithBlockMapsIt(bool below)
    {
        var (hold, held, root) = CallingRoot();
        var middle = Struct("Middle", root);
        _ = Map(middle, hold);
        var type = below ? Struct("Leaf", middle) : middle;

        var kept = Assert.Single(DefaultMemberDuplication.For(type, type.MethodsList), entry => ReferenceEquals(entry.Method, held));
        var text = Emit(type);

        Assert.Equal<StructType>([root], kept.CalledFrom!);
        Assert.Contains($"int {kept.GeneratedName}()", text, StringComparison.Ordinal);
        Assert.Contains($"return {kept.GeneratedName}();", text, StringComparison.Ordinal);
        Assert.Contains($"return this.{kept.GeneratedName}();", text, StringComparison.Ordinal);
        Assert.Contains($"return {kept.GeneratedName};", text, StringComparison.Ordinal);
        Assert.Contains("int IHold.Held() => this.Own();", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ABodyOfTheBase_KeepsTheDefaultItCallsWhereTheDerivedStructDeclaresThatMember(bool lists, bool below)
    {
        var (hold, held, root) = CallingRoot();
        var middle = Struct("Middle", root, lists ? [hold] : []);
        var own = Held(middle);
        var type = below ? Struct("Leaf", middle) : middle;

        var kept = Assert.Single(DefaultMemberDuplication.For(type, type.MethodsList), entry => ReferenceEquals(entry.Method, held));
        var text = Emit(type);

        Assert.Equal<StructType>([root], kept.CalledFrom!);
        Assert.False(kept.AnswersClosing);
        Assert.Contains($"return {kept.GeneratedName}();", text, StringComparison.Ordinal);
        Assert.Contains($"return this.{kept.GeneratedName}();", text, StringComparison.Ordinal);
        Assert.Contains($"return {kept.GeneratedName};", text, StringComparison.Ordinal);
        Assert.Contains($"int {own.Name}()", text, StringComparison.Ordinal);
        Assert.Null(QualifiedCall.Name(type, held));
    }

    [Fact]
    public void ACallOnThisInABodyOfTheBase_NamesTheCopyOfTheDefaultTheDerivedStructTakes()
    {
        var (_, held, root) = CallingRoot();
        var type = Struct("Leaf", root);

        var copy = Assert.Single(DefaultMemberDuplication.For(type, type.MethodsList), entry => ReferenceEquals(entry.Method, held));

        Assert.Contains($"return this.{copy.GeneratedName}();", Emit(type), StringComparison.Ordinal);
    }

    [Fact]
    public void ACallThatSelectsAClosing_NamesTheKeptCopyOfThatClosing()
    {
        var shape = new QualifiedFixture(withDefault: true);
        shape.Slot.ParametersList.Add(new Parameter("value", shape.Slot.ReturnType));
        var root = Struct("Root", null, shape.OfInt, shape.OfText);
        var node = HandBuiltModel.Node();
        Expression[] callees = [
            new MethodReferenceExpression(node, shape.Slot) { DefaultClosing = shape.OfInt },
            new MemberAccessExpression(node, new ThisExpression(node, root), "Pick", shape.Integer, [])];
        root.MethodsList.AddRange(callees.Select((callee, index) => new Method($"Go{index}", shape.Integer, [], DeclarationFragments.Public)
        {
            DeclaringType = root,
            Body = HandBuiltModel.Block(new ReturnStatement(
                new InvocationExpression(node, callee, [HandBuiltModel.Literal(shape.Integer, 1L)], shape.Integer, shape.Slot, []) { DefaultClosing = shape.OfInt }, shape.Integer)),
        }));
        var again = new Method("Again", shape.Integer, [], DeclarationFragments.Public)
        {
            DeclaringType = shape.Contract,
            Body = HandBuiltModel.Block(new ReturnStatement(new InvocationExpression(
                node, new MethodReferenceExpression(node, shape.Slot), [], shape.Integer, shape.Slot, []), shape.Integer)),
        };
        shape.Contract.MethodsList.Add(again);
        var type = Struct("Leaf", root);
        _ = DeclarationFragments.Method(type, "Pick", shape.Integer, shape.Integer);

        var kept = Assert.Single(DefaultMemberDuplication.For(type, type.MethodsList), entry => ReferenceEquals(entry.Method, shape.Slot) && ReferenceEquals(entry.Closing, shape.OfInt));
        var text = Emit(type);

        Assert.Equal<StructType>([root], kept.CalledFrom!);
        Assert.Contains($"return {kept.GeneratedName}(", text, StringComparison.Ordinal);
        Assert.Contains($"return this.{kept.GeneratedName}(", text, StringComparison.Ordinal);

        var restated = DefaultMemberDuplication.For(type, type.MethodsList).Find(entry => ReferenceEquals(entry.Method, again) && ReferenceEquals(entry.Closing, shape.OfInt))!;
        var copies = DefaultMemberDuplication.For(type, type.MethodsList).FindAll(entry => ReferenceEquals(entry.Method, shape.Slot));
        using var scope = QualifiedCall.Restating(type, again, restated.Path);
        Assert.DoesNotContain(QualifiedCall.Name(type, shape.Slot), copies.Select(entry => entry.GeneratedName));
    }

    [Fact]
    public void ABodyOfTheBase_CallsItsQualifiedMemberAheadOfTheDefaultWhereTheDerivedStructsWithBlockMapsTheSlot()
    {
        var hold = Contract("IHold", answered: true);
        var root = Struct("Root", null, hold);
        _ = Held(root, hold);
        _ = Size(root, hold);
        Calls(root, hold);
        CallsThroughThis(root, hold.MethodsList[0]);
        var middle = Struct("Middle", root);
        _ = Map(middle, hold);

        foreach(var type in new[] { middle, Struct("Leaf", middle) })
        {
            var text = Emit(type);
            Assert.Contains("return __Held_Root0();", text, StringComparison.Ordinal);
            Assert.Contains("return this.__Held_Root0();", text, StringComparison.Ordinal);
            Assert.Contains("return __Held_Root0;", text, StringComparison.Ordinal);
            Assert.Contains("int IHold.Held() => this.Own();", text, StringComparison.Ordinal);
            Assert.DoesNotContain("__mistDefault", text, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("plain")]
    [InlineData("listed")]
    [InlineData("qualified")]
    public void ABodyOfTheBase_KeepsTheDefaultItCallsWhereTheDerivedStructAnswersItsSlot(string answer)
    {
        var hold = Contract("IHold", answered: true);
        var held = hold.MethodsList[0];
        var root = Struct("Root", null, hold);
        _ = Size(root);
        Calls(root, hold);
        CallsThroughThis(root, held);
        var again = Struct("Again", root, answer == "plain" ? [] : [hold]);
        _ = Held(again, answer == "qualified" ? hold : null);

        foreach(var type in new[] { again, Struct("Leaf", again) })
        {
            var kept = Assert.Single(DefaultMemberDuplication.For(type, type.MethodsList), entry => ReferenceEquals(entry.Method, held));
            var text = Emit(type);

            Assert.Equal<StructType>([root], kept.CalledFrom!);
            Assert.Contains($"int {kept.GeneratedName}()", text, StringComparison.Ordinal);
            Assert.Contains($"return {kept.GeneratedName}();", text, StringComparison.Ordinal);
            Assert.Contains($"return this.{kept.GeneratedName}();", text, StringComparison.Ordinal);
            Assert.Contains($"return {kept.GeneratedName};", text, StringComparison.Ordinal);
            Assert.DoesNotContain($"int IHold.Held() => this.{kept.GeneratedName}", text, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ABodyOfTheBase_CallsTheDerivedStructsCopyOfADefaultThroughThis(bool listed)
    {
        var hold = Contract("IHold", answered: true);
        var held = hold.MethodsList[0];
        var root = Struct("Root", null, hold);
        _ = Size(root);
        var middle = Struct("Middle", root);
        CallsThroughThis(middle, held);
        var leaf = Struct("Leaf", middle, listed ? [hold] : []);

        var copy = Assert.Single(DefaultMemberDuplication.For(leaf, leaf.MethodsList));

        Assert.Equal(listed, copy.GeneratedName is null);
        Assert.Contains($"return this.{copy.GeneratedName ?? held.Name}();", Emit(leaf), StringComparison.Ordinal);
    }

    [Fact]
    public void ABodyOfTheBase_KeepsTheDefaultOfTheClosingItsCallSelected()
    {
        var shape = new QualifiedFixture();
        var slot = Default(shape.Contract, "Read", new Parameter("value", shape.Contract.TypeParametersList[0]));
        var root = Struct("Root", null, shape.OfInt, shape.OfText);
        CallsThroughThis(root, slot, shape.OfText);
        var leaf = Struct("Leaf", root);
        _ = DeclarationFragments.Method(leaf, "Read", model.Type("Int32"), shape.Text);

        var kept = Assert.Single(DefaultMemberDuplication.For(leaf, leaf.MethodsList), entry => entry.CalledFrom is not null);

        Assert.True(ContextKeys.Same(shape.OfText, kept.Closing));
        Assert.Contains($"return this.{kept.GeneratedName}();", Emit(leaf), StringComparison.Ordinal);
    }

    [Fact]
    public void ABodyOfTheBaseThatCallsADefaultOnThis_NamesTheDerivedStructsCopyAsABareCallDoes()
    {
        var hold = Contract("IHold", answered: true);
        var root = Struct("Root", null, hold);
        _ = Size(root);
        Calls(root, hold);
        CallsThroughThis(root, hold.MethodsList[0]);
        var leaf = Struct("Leaf", root);

        var copy = Assert.Single(DefaultMemberDuplication.For(leaf, leaf.MethodsList)).GeneratedName;
        var text = Emit(leaf);

        Assert.Contains($"return {copy}();", text, StringComparison.Ordinal);
        Assert.Contains($"return this.{copy}();", text, StringComparison.Ordinal);
        Assert.Contains("return this.Held();", Emit(root), StringComparison.Ordinal);
    }

    [Fact]
    public void ACallByNameOnAStructWhoseWithBlockMapsAnInheritedDefault_RunsTheDefault()
    {
        var hold = Contract("IHold", answered: true);
        var root = Struct("Root", null, hold);
        var middle = Struct("Middle", root);
        _ = Map(middle, hold);
        Calls(middle, hold);
        using var named = NamedDefaults.Enter(SourceBodies.OfMembers(middle).Select(body => new SourceRoot(body.Root, middle, MistAssembly.Synthetic, body.Member)));

        var kept = Assert.Single(DefaultMemberDuplication.For(middle, middle.MethodsList));

        Assert.Empty(kept.CalledFrom!);
        Assert.Equal(kept.GeneratedName, QualifiedCall.Name(middle, hold.MethodsList[0]));
        Assert.Contains($"int {kept.GeneratedName}()", Emit(middle), StringComparison.Ordinal);
    }

    [Fact]
    public void ADefaultNoBaseStructHasAsAMember_IsNotCarriedWhereAWithBlockMapsIt()
    {
        var hold = Contract("IHold", answered: true);
        var root = Struct("Root", null);
        _ = Map(root, hold);
        var leaf = Struct("Leaf", root);

        Assert.Empty(DefaultMemberDuplication.For(leaf, leaf.MethodsList));
    }

    private (AbstractType Hold, Method Held, StructType Root) CallingRoot()
    {
        var hold = Contract("IHold", answered: true);
        var held = hold.MethodsList[0];
        var root = Struct("Root", null, hold);
        _ = Size(root);
        Calls(root, hold);
        CallsThroughThis(root, held);
        return (hold, held, root);
    }

    private Method Calling(AbstractType owner, string name, Method called, params Expression[] arguments)
    {
        return CloneFragments.Method(owner, name, model.Type("Int32"),
            HandBuiltModel.Block(new ReturnStatement(CloneFragments.Call(called, receiver: null, 30, arguments), model.Type("Int32"))));
    }

    private Method Default(AbstractType owner, string name, params Parameter[] parameters)
    {
        var method = new Method(name, model.Type("Int32"), [.. parameters], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(model.Type("Int32"), 4L), model.Type("Int32"))),
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private Method Overload(StructType owner, Parameter parameter)
    {
        return new Method("Label", model.Type("Int32"), [parameter], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(model.Type("Int32"), 5L), model.Type("Int32"))),
        };
    }

    private AbstractType Contract(string name, bool answered = false)
    {
        var contract = Abstract(name);
        contract.MethodsList.Add(new Method("Held", model.Type("Int32"), [], DeclarationFragments.Public)
        {
            DeclaringType = contract,
            Body = answered ? HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(model.Type("Int32"), 6L), model.Type("Int32"))) : null,
        });
        contract.PropertiesList.Add(new Property("Size", model.Type("Int32"), DeclarationFragments.Public)
        {
            DeclaringType = contract,
            Getter = new PropertyAccessor { IsAuto = true, Accessibility = Accessibility.Public },
        });
        return contract;
    }

    private Method Held(StructType owner, IMistType? closing = null, string name = "Held")
    {
        var method = new Method(name, model.Type("Int32"), [], Declared(closing))
        {
            DeclaringType = owner,
            ImplementedClosing = closing,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(model.Type("Int32"), 4L), model.Type("Int32"))),
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private Property Size(ConcreteType owner, IMistType? closing = null, string name = "Size")
    {
        var property = new Property(name, model.Type("Int32"), Declared(closing))
        {
            DeclaringType = owner,
            ImplementedClosing = closing,
            Getter = new PropertyAccessor
            {
                Accessibility = Accessibility.Public,
                Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(model.Type("Int32"), 5L), model.Type("Int32"))),
            },
        };
        owner.PropertiesList.Add(property);
        return property;
    }

    private static MemberModifiers Declared(IMistType? closing)
    {
        return closing is null ? DeclarationFragments.Public : new MemberModifiers { Accessibility = Accessibility.Private };
    }

    private void Calls(StructType owner, AbstractType contract)
    {
        var (held, integer) = (contract.MethodsList[0], model.Type("Int32"));
        add("Call", CloneFragments.Call(held, receiver: null, 40));
        add("Read", new PropertyReferenceExpression(HandBuiltModel.Node(), contract.PropertiesList[0]));
        add("Group", new FunctionReferenceExpression(HandBuiltModel.Node(), null, held, new FunctionType([], integer)));

        void add(string name, Expression value)
        {
            owner.MethodsList.Add(new Method(name, value.Type, [], DeclarationFragments.Public)
            {
                DeclaringType = owner,
                Body = HandBuiltModel.Block(new ReturnStatement(value, value.Type)),
            });
        }
    }

    private static void CallsThroughThis(StructType owner, Method slot, IMistType? closing = null)
    {
        var node = HandBuiltModel.Node();
        var through = new MemberAccessExpression(node, new ThisExpression(node, owner), slot.Name, slot.ReturnType, []);
        owner.MethodsList.Add(new Method("Through", slot.ReturnType, [], DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Body = HandBuiltModel.Block(new ReturnStatement(new InvocationExpression(node, through, [], slot.ReturnType, slot, []) { DefaultClosing = closing }, slot.ReturnType)),
        });
    }

    private Method Map(StructType owner, AbstractType contract, string heldName = "Own", string sizeName = "Wide")
    {
        var (held, size) = (Held(owner, name: heldName), Size(owner, name: sizeName));
        owner.ConformancesList.Add(new ConformanceDeclaration(owner, contract, "Probe",
            [new MethodMapping(held, contract.MethodsList[0], contract), new PropertyMapping(size, contract.PropertiesList[0], contract)], [], HandBuiltModel.Node()));
        return held;
    }

    private string Emit(StructType type)
    {
        var (writer, diagnostics, anyEmitted) = (new CSharpWriter(), new DiagnosticBag(), false);
        TypeEmitter.Emit(type, ConstraintClosureMap.Build(model.Model, diagnostics), model.Model.VariadicUses,
            writer, diagnostics, ref anyEmitted);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private static IEnumerable<string> Names(IEnumerable<IMistType> types)
    {
        return types.Select(type => type.FullyQualifiedName);
    }

    private static AbstractType Abstract(string name)
    {
        return new AbstractType(name, "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
    }

    private static StructType Struct(string name, MistType? baseType = null, params MistType[] abstracts)
    {
        var type = HandBuiltModel.Struct(name);
        type.BaseType = baseType;
        type.BaseAbstractTypes.AddRange(abstracts);
        return type;
    }

    private static StructType Generic(string name)
    {
        var type = new StructType(name, "Probe", new Scope(null), null, null);
        type.TypeParametersList.Add(new TypeParameter("T", 0, type.Scope, type));
        return type;
    }
}