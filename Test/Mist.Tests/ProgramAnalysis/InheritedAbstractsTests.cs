using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A derived struct answers its ancestors' abstracts (specs/struct-inheritance 1.2, 3.4 and 6.4) except the ones its C#
/// struct cannot list, which no use of the struct may then rely on.
/// </summary>
[Trait("Tier", "1")]
public sealed class InheritedAbstractsTests
{
    private readonly HandBuiltModel model = new();
    private readonly AbstractType hold = GenericAbstract("IHold<>", 1);

    [Theory]
    [InlineData(Accessibility.Private, false, false)]
    [InlineData(Accessibility.Private, true, true)]
    [InlineData(Accessibility.Protected, false, false)]
    [InlineData(Accessibility.Protected, true, true)]
    [InlineData(Accessibility.Internal, false, true)]
    [InlineData(Accessibility.Public, false, true)]
    public void ANestedAbstract_IsHeldWhereTheStructCanNameIt(Accessibility access, bool inside, bool held)
    {
        var outer = HandBuiltModel.Class("Outer");
        var hidden = Abstract("IHidden", access, outer);
        var leaf = Struct("Leaf", Struct("Root", null, outer, hidden), inside ? outer : null);

        Assert.Equal(held, InheritedAbstracts.Holds(leaf, hidden));
        Assert.Equal(!held, InheritedAbstracts.Withholds(leaf, hidden));
    }

    [Fact]
    public void AProtectedAbstractOfTheBaseStruct_IsPrivateToItInCSharp()
    {
        var root = Struct("Root");
        var hidden = Abstract("IHidden", Accessibility.Protected, root);
        root.BaseAbstractTypes.Add(hidden);

        Assert.False(InheritedAbstracts.Holds(Struct("Leaf", root), hidden));
    }

    [Fact]
    public void AClosingOverATypeTheStructCannotName_IsWithheld()
    {
        var outer = HandBuiltModel.Class("Outer");
        var key = new StructType("Key", "Probe", new Scope(null), outer, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Private } };
        var closing = Hold(key);

        Assert.False(InheritedAbstracts.Holds(Struct("Leaf", Struct("Root", null, outer, closing)), closing));
    }

    [Theory]
    [InlineData(Accessibility.Private, false, false)]
    [InlineData(Accessibility.Public, false, true)]
    [InlineData(Accessibility.Private, true, false)]
    [InlineData(Accessibility.Public, true, true)]
    public void ATypeSlotFilledByANestedType_IsHeldWhereTheStructCanNameTheFiller(Accessibility access, bool generic, bool held)
    {
        var contract = Abstract("IHas");
        contract.TypeSlotsList.Add(new TypeSlot("Element", 0, contract.Scope, contract));
        var root = generic ? GenericStruct("Root<>", null) : Struct("Root");
        root.BaseAbstractTypes.Add(contract);
        root.NestedTypes.Add(new StructType("Element", "Probe", new Scope(null), root, null) { Modifiers = new MemberModifiers { Accessibility = access } });

        Assert.Equal(held, InheritedAbstracts.Holds(Struct("Leaf", generic ? new ConstructedType(root, [model.Type("String")]) : root), contract));
    }

    [Fact]
    public void WhatAWithheldAbstractInherits_IsStillHeld()
    {
        var outer = HandBuiltModel.Class("Outer");
        var shape = Abstract("IShape");
        var hidden = Abstract("IHidden", Accessibility.Private, outer);
        hidden.BaseAbstractTypes.Add(shape);
        var leaf = Struct("Leaf", Struct("Root", null, outer, hidden));

        Assert.Same(shape, Assert.Single(InheritedAbstracts.HeldBy(leaf)).Closing);
        Assert.False(InheritedAbstracts.Withholds(leaf, shape));
    }

    [Fact]
    public void AnInheritedClosing_IsWithheldWhereItMayBecomeTheStructsOwn_AndOnlyForTheClosingsItDiffersAt()
    {
        var leaf = GenericStruct("Leaf<>", Struct("Root", null, null, Hold(model.Type("Int32"))));
        leaf.BaseAbstractTypes.Add(Hold(leaf.TypeParametersList[0]));

        Assert.Empty(InheritedAbstracts.HeldBy(leaf));
        Assert.True(InheritedAbstracts.Withholds(new ConstructedType(leaf, [model.Type("String")]), Hold(model.Type("Int32"))));
        Assert.False(InheritedAbstracts.Withholds(new ConstructedType(leaf, [model.Type("String")]), Hold(model.Type("String"))));
        Assert.False(InheritedAbstracts.Withholds(new ConstructedType(leaf, [model.Type("Int32")]), Hold(model.Type("Int32"))));
    }

    [Fact]
    public void AnOpenReceiver_IsWithheldWhereOnlyAWithheldClosingFitsIt()
    {
        var leaf = GenericStruct("Leaf<>", Struct("Root", null, null, Hold(model.Type("Int32"))));
        leaf.BaseAbstractTypes.Add(Hold(leaf.TypeParametersList[0]));
        var block = GenericStruct("Block<>", null);
        var (hiddenLeaf, hidden) = Withheld();

        Assert.False(InheritedAbstracts.Withholds(new ConstructedType(leaf, [model.Type("String")]), Hold(block.TypeParametersList[0]), toOpen: true));
        Assert.True(InheritedAbstracts.Withholds(new ConstructedType(leaf, [model.Type("String")]), Hold(model.Type("Int32")), toOpen: true));
        Assert.True(InheritedAbstracts.Withholds(hiddenLeaf, hidden, toOpen: true));
    }

    [Fact]
    public void ClosingsCoincide_OnlyWhereOneAssignmentOfTheParametersMakesThemEqual()
    {
        var contract = GenericAbstract("IPair<,>", 2);
        var owner = GenericStruct("Leaf<>", null);
        var (open, number, text) = (owner.TypeParametersList[0], model.Type("Int32"), model.Type("String"));

        Assert.True(InheritedAbstracts.MayCoincide(Hold(open), Hold(number)));
        Assert.True(InheritedAbstracts.MayCoincide(Hold(Hold(open)), Hold(Hold(number))));
        Assert.True(InheritedAbstracts.MayCoincide(pair(open, number), pair(text, number)));
        Assert.False(InheritedAbstracts.MayCoincide(Hold(open), Hold(open)));
        Assert.False(InheritedAbstracts.MayCoincide(Hold(text), Hold(number)));
        Assert.False(InheritedAbstracts.MayCoincide(Hold(open), Hold(Hold(open))));
        Assert.False(InheritedAbstracts.MayCoincide(pair(open, open), pair(text, number)));
        Assert.False(InheritedAbstracts.MayCoincide(pair(open, text), pair(open, number)));

        ConstructedType pair(IMistType first, IMistType second)
        {
            return new ConstructedType(contract, [first, second]);
        }
    }

    [Theory]
    [InlineData("direct", "MIST0157")]
    [InlineData("optional", "MIST0157")]
    [InlineData("tuple", "MIST0157")]
    [InlineData("other", null)]
    public void AStructConvertedToAWithheldAbstract_IsRefused(string shape, string? expected)
    {
        var (leaf, hidden) = Withheld();
        var from = shape == "tuple" ? (IMistType)new TupleType([leaf, model.Type("Int32")]) : leaf;
        var to = shape switch
        {
            "direct" => hidden,
            "optional" => model.Interner.GetOrCreateUnionType([hidden, model.Type("Void")]),
            "tuple" => new TupleType([hidden, model.Type("Int32")]),
            _ => leaf.BaseType!,
        };

        Assert.Equal(expected, Assignability.Boxing(from, to, model.Interner)?.Number.Value);
    }

    [Fact]
    public void AWithheldAbstract_SatisfiesNoConstraint()
    {
        var (leaf, hidden) = Withheld();
        var parameter = new TypeParameter("S", 0, new Scope(null), null);
        var constraint = new TypeConstraint(hidden);

        Assert.Equal("MIST0178", decide(leaf));
        Assert.Null(decide(leaf.BaseType!));

        string? decide(IMistType argument)
        {
            var closing = new TypeArgumentClosing(parameter, argument, HandBuiltModel.Node(), TypeSubstitution.Empty.With(parameter, argument));
            return ConstraintAnalyzer.Decide(closing, constraint, model.Interner, model.Model.Clones)?.Number.Value;
        }
    }

    [Theory]
    [InlineData(false, "MIST0193")]
    [InlineData(true, null)]
    public void ATypeTestForAWithheldAbstract_IsRefusedUnlessItOnlyAsks(bool asksOnly, string? expected)
    {
        var (leaf, hidden) = Withheld();
        var test = new TypeTestPattern(HandBuiltModel.Node(), hidden, binding: null);

        Assert.Equal(expected, PatternAnalyzer.TypeFinding(test, leaf, model.Interner, asksOnly)?.Number.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnExtensionOfAWithheldAbstract_IsRefusedOnTheDerivedStructAlone(bool property)
    {
        var (leaf, hidden) = Withheld();
        var number = model.Type("Int32");
        var block = new ExtensionBlock("self", "Probe", new Scope(null), new ExtensionBlockDeclarationNode())
        {
            ResolvedReceiverType = hidden,
            Receiver = new LocalVariable("self", hidden),
        };
        var twice = new Method("Twice", number, [], new MemberModifiers()) { DeclaringBlock = block };
        var size = new Property("Size", number, default) { DeclaringBlock = block };

        Assert.Equal(["MIST0157"], reported(leaf));
        Assert.Empty(reported(leaf.BaseType!));

        IEnumerable<string> reported(IMistType type)
        {
            var receiver = HandBuiltRefinements.Local(type, "l");
            Expression use = property
                ? new ExtensionPropertyAccessExpression(HandBuiltModel.Node(), receiver, size, "Extensions", number)
                : new InvocationExpression(
                    HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Twice", number), [], number, twice, []);
            return model.Analyze(new AssignabilityAnalyzer(), use).Select(each => each.Number.Value);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConversionToAWithheldAbstract_IsRefusedOnce(bool written)
    {
        var (leaf, hidden) = Withheld();
        var value = HandBuiltRefinements.Local(leaf, "l");
        Expression conversion = written
            ? new CastExpression(HandBuiltModel.Node(), value, hidden, [], hidden)
            : new AsExpression(HandBuiltModel.Node(), value, hidden, AsConversionKind.Widening, null, hidden);

        Assert.Equal(["MIST0157"], model.Analyze(new CastAnalyzer(), conversion).Select(each => each.Number.Value));
    }

    private static (StructType Leaf, AbstractType Hidden) Withheld()
    {
        var outer = HandBuiltModel.Class("Outer");
        var hidden = Abstract("IHidden", Accessibility.Private, outer);
        return (Struct("Leaf", Struct("Root", null, outer, hidden)), hidden);
    }

    private ConstructedType Hold(IMistType argument)
    {
        return new ConstructedType(hold, [argument]);
    }

    private static AbstractType Abstract(string name, Accessibility access = Accessibility.Public, MemberType? outer = null)
    {
        return new AbstractType(name, "Probe", new Scope(null), outer, null) { Modifiers = new MemberModifiers { Accessibility = access } };
    }

    private static AbstractType GenericAbstract(string name, int parameters)
    {
        var type = Abstract(name);
        type.TypeParametersList.AddRange(Enumerable.Range(0, parameters).Select(ordinal => new TypeParameter($"T{ordinal}", ordinal, type.Scope, type)));
        return type;
    }

    private static StructType Struct(string name, MistType? baseType = null, MemberType? outer = null, params MistType[] abstracts)
    {
        var type = new StructType(name, "Probe", new Scope(null), outer, null) { BaseType = baseType };
        type.BaseAbstractTypes.AddRange(abstracts);
        return type;
    }

    private static StructType GenericStruct(string name, MistType? baseType)
    {
        var type = Struct(name, baseType);
        type.TypeParametersList.Add(new TypeParameter("T", 0, type.Scope, type));
        return type;
    }
}