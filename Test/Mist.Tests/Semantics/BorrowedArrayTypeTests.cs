using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class BorrowedArrayTypeTests
{
    [Theory]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Frozen)]
    [InlineData(OwnershipKind.ReadonlyRef)]
    public void OwnedAndLeaseQualifiedClosingsCannotConvertInEitherDirection(OwnershipKind mode)
    {
        var f = new OwnedSlotFragments();
        var definition = f.Model.Type("Array<,>");
        var size = new LiftedType(f.Int32, 1);
        var qualified = f.Model.Interner.GetOrCreateQualifiedType(f.Ticket, mode);
        var lender = new ConstructedType(definition, [f.Ticket, size]);
        var holder = new ConstructedType(definition, [qualified, size]);
        var equal = new ConstructedType(definition, [qualified, size]);

        var otherMode = mode == OwnershipKind.Borrowed ? OwnershipKind.Frozen : OwnershipKind.Borrowed;
        var other = new ConstructedType(definition, [f.Model.Interner.GetOrCreateQualifiedType(f.Ticket, otherMode), size]);
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(holder, other));
        Assert.Equal(ConversionKind.Identity, ConversionClassifier.Classify(holder, equal));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(lender, holder));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(holder, lender));
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed)]
    [InlineData(OwnershipKind.Frozen)]
    [InlineData(OwnershipKind.ReadonlyRef)]
    public void AClassReachesItsBaseClosedWithTheSameQualification_AndNoOtherClosing(OwnershipKind mode)
    {
        var f = new OwnedSlotFragments();
        var plain = Array(f, f.Ticket);
        var qualified = Array(f, f.Model.Interner.GetOrCreateQualifiedType(f.Ticket, mode));
        var otherMode = mode == OwnershipKind.Borrowed ? OwnershipKind.Frozen : OwnershipKind.Borrowed;
        var other = Array(f, f.Model.Interner.GetOrCreateQualifiedType(f.Ticket, otherMode));
        var definition = Generic("IHolder<>", "T");
        var holder = HandBuiltModel.Class("Holder");
        holder.BaseAbstractTypes.Add(new ConstructedType(definition, [qualified]));
        var lender = HandBuiltModel.Class("Lender");
        lender.BaseAbstractTypes.Add(new ConstructedType(definition, [plain]));
        var target = new ConstructedType(definition, [qualified]);

        Assert.True(ConversionRelation.IsWithin(holder, target));
        Assert.True(ConversionRelation.IsWithin(HandBuiltModel.Class("Leaf", holder), target));
        Assert.Equal(ConversionKind.Implicit, ConversionClassifier.Classify(holder, target));
        Assert.False(ConversionRelation.IsWithin(target, holder));
        Assert.False(ConversionRelation.IsWithin(holder, new ConstructedType(definition, [plain])));
        Assert.False(ConversionRelation.IsWithin(holder, new ConstructedType(definition, [other])));
        Assert.False(ConversionRelation.IsWithin(lender, target));
    }

    [Fact]
    public void AGenericClassReachesAQualifiedBase_OnlyWhereEveryQualifiedArgumentIsCarried()
    {
        var f = new OwnedSlotFragments();
        var qualified = Array(f, f.Model.Interner.GetOrCreateQualifiedType(f.Ticket, OwnershipKind.Borrowed));
        var definition = Generic("IHolder<>", "T");
        var box = Generic("Box<>", "T");
        box.BaseAbstractTypes.Add(new ConstructedType(definition, [box.TypeParametersList[0]]));
        var pair = Generic("Pair<,>", "A", "B");
        pair.BaseAbstractTypes.Add(new ConstructedType(definition, [pair.TypeParametersList[0]]));
        var target = new ConstructedType(definition, [qualified]);
        var frozen = Array(f, f.Model.Interner.GetOrCreateQualifiedType(f.Ticket, OwnershipKind.Frozen));

        Assert.True(ConversionRelation.IsWithin(new ConstructedType(box, [qualified]), target));
        Assert.True(ConversionRelation.IsWithin(new ConstructedType(pair, [qualified, f.Int32]), target));
        Assert.False(ConversionRelation.IsWithin(new ConstructedType(pair, [qualified, frozen]), target));
    }

    [Fact]
    public void AUnionTakesAnUpcastByOneQualifiedBase_NotByAChoiceOfTwo()
    {
        var f = new OwnedSlotFragments();
        var definition = Generic("IHolder<>", "T");
        var borrowed = new ConstructedType(definition, [Array(f, f.Model.Interner.GetOrCreateQualifiedType(f.Ticket, OwnershipKind.Borrowed))]);
        var frozen = new ConstructedType(definition, [Array(f, f.Model.Interner.GetOrCreateQualifiedType(f.Ticket, OwnershipKind.Frozen))]);
        var root = HandBuiltModel.Class("IRoot");
        var holder = HandBuiltModel.Class("Holder");
        holder.BaseAbstractTypes.AddRange([borrowed, frozen, root]);
        var text = f.Model.Type("String");

        Assert.True(ConversionRelation.IsWithin(holder, new UnionType([borrowed, text])));
        Assert.True(ConversionRelation.IsWithin(new UnionType([holder, text]), new UnionType([borrowed, text])));
        Assert.True(ConversionRelation.IsWithin(holder, new UnionType([borrowed, frozen, root])));
        Assert.False(ConversionRelation.IsWithin(holder, new UnionType([borrowed, frozen])));
        Assert.False(ConversionRelation.IsWithin(new UnionType([holder, text]), new UnionType([borrowed, frozen, text])));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(holder, new UnionType([borrowed, frozen])));
    }

    [Fact]
    public void AQualifiedBaseOutranksTheWiderTargetsItCannotConvertTo()
    {
        var f = new OwnedSlotFragments();
        var root = HandBuiltModel.Class("IRoot");
        var definition = Generic("IHolder<>", "T");
        definition.BaseAbstractTypes.Add(root);
        var target = new ConstructedType(definition, [Array(f, f.Model.Interner.GetOrCreateQualifiedType(f.Ticket, OwnershipKind.Borrowed))]);
        var holder = HandBuiltModel.Class("Holder");
        holder.BaseAbstractTypes.Add(target);
        var text = f.Model.Type("String");

        assertOutranks(target, UnknownType.Instance);
        assertOutranks(target, root);
        assertOutranks(new UnionType([target, text]), UnknownType.Instance);
        assertOutranks(new UnionType([target, text]), new UnionType([root, text]));
        assertOutranks(new TupleType([target, text]), new TupleType([root, text]));
        Assert.Equal(0, OverloadResolution.CompareConversions(holder, new UnionType([target, text]), root));

        void assertOutranks(IMistType narrower, IMistType wider)
        {
            Assert.False(ConversionRelation.IsWithin(narrower, wider));
            Assert.Equal(-1, OverloadResolution.CompareConversions(holder, narrower, wider));
            Assert.Equal(1, OverloadResolution.CompareConversions(holder, wider, narrower));
        }
    }

    [Fact]
    public void AnErasedRuntimeTypeTestCannotSupplyAMissingLease()
    {
        var f = new OwnedSlotFragments();
        var qualified = f.Model.Interner.GetOrCreateQualifiedType(f.Ticket, OwnershipKind.Borrowed);
        var holder = new ConstructedType(f.Model.Type("Array<,>"), [qualified, new LiftedType(f.Int32, 1)]);
        var test = new TypeTestPattern(HandBuiltModel.Node(), holder, null);

        Assert.Same(Mist.Common.Diagnostics.ProgramAnalysisDiagnostics.UntestableElementQualification,
            PatternAnalyzer.TypeFinding(test, UnknownType.Instance, f.Model.Interner));
        Assert.Null(PatternAnalyzer.TypeFinding(test, holder, f.Model.Interner));
    }
    private static ConstructedType Array(OwnedSlotFragments f, IMistType element)
    {
        return new ConstructedType(f.Model.Type("Array<,>"), [element, new LiftedType(f.Int32, 1)]);
    }

    private static ClassType Generic(string name, params string[] parameters)
    {
        var definition = HandBuiltModel.Class(name);
        definition.TypeParametersList.AddRange(parameters.Select((parameter, ordinal) => new TypeParameter(parameter, ordinal, definition.Scope, definition)));
        return definition;
    }
}