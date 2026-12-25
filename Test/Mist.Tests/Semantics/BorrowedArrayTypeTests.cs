using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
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
        Assert.True(ConversionRelation.IsWithin(holder, new UnionType([borrowed, frozen, root])));
        Assert.False(ConversionRelation.IsWithin(holder, new UnionType([borrowed, frozen])));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(holder, new UnionType([borrowed, frozen])));
    }

    [Fact]
    public void AUnionDoesNotReachAnotherByAQualifiedUpcast_AtAnyDepth()
    {
        var f = new OwnedSlotFragments();
        var (holder, target, _) = Upcast(f);
        var text = f.Model.Type("String");
        var source = new UnionType([holder, text]);
        var wider = new UnionType([target, text]);

        assertRefused(source, wider);
        assertRefused(source, new UnionType([target, text, f.Int32]));
        assertRefused(new UnionType([holder, f.Void]), new UnionType([target, text, f.Void]));
        assertRefused(new TupleType([source, f.Int32]), new TupleType([wider, f.Int32]));
        assertRefused(new UnionType([new TupleType([holder, f.Int32]), text]), new UnionType([new TupleType([target, f.Int32]), text]));
        assertRefused(new UnionType([new TupleType([holder, f.Int32]), text]), new UnionType([new TupleType([wider, f.Int32]), text]));
        assertRefused(new TupleType([holder, f.Int32]), new UnionType([new TupleType([wider, f.Int32]), text]));
        assertRefused(new UnionType([new TupleType([holder, f.Int32]), f.Void]), new UnionType([new TupleType([wider, f.Int32]), f.Void]));
        Assert.True(ConversionRelation.IsWithin(new TupleType([holder, f.Int32]), new TupleType([wider, f.Int32])));
        Assert.True(ConversionRelation.IsWithin(new UnionType([holder, f.Void]), new UnionType([target, f.Void])));
        Assert.True(ConversionRelation.IsWithin(new TupleType([holder, f.Int32]), new UnionType([new TupleType([target, f.Int32]), text])));

        static void assertRefused(IMistType from, IMistType to)
        {
            Assert.False(ConversionRelation.IsWithin(from, to));
            Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(from, to));
        }
    }

    [Fact]
    public void ATupleUpcastIsRefusedBesideAnElementTheEmittedCodeCannotConvert_AtAnyDepth()
    {
        var f = new OwnedSlotFragments();
        var (holder, target, _) = Upcast(f);
        var text = f.Model.Type("String");
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        var named = new AbstractType("INamed", "Probe", new Scope(null), null, null);
        var odd = new AbstractType("IOdd", "Probe", new Scope(null), null, null);
        var twin = HandBuiltModel.Class("Twin");
        twin.BaseAbstractTypes.AddRange([named, odd]);
        var narrow = new UnionType([dog, text]);
        var wide = new UnionType([animal, text]);
        var entered = new UnionType([named, text]);

        assertBeside(false, narrow, wide);
        assertBeside(false, new TupleType([narrow, f.Int32]), new TupleType([wide, f.Int32]));
        assertBeside(false, narrow, new UnionType([dog, text, f.Int32]));
        assertBeside(false, narrow, new UnionType([dog, text, f.Void]));
        assertBeside(false, new UnionType([dog, twin]), new UnionType([animal, twin]));
        assertBeside(false, twin, new UnionType([named, odd]));
        assertBeside(false, new TupleType([twin, f.Int32]), new UnionType([new TupleType([entered, f.Int32]), text]));
        assertBeside(false, new TupleType([twin, f.Int32]), new UnionType([new TupleType([entered, f.Int32]), f.Void]));
        assertBeside(false, new UnionType([twin, f.Void]), new UnionType([named, text, f.Void]));

        assertBeside(true, dog, animal);
        assertBeside(true, dog, wide);
        assertBeside(true, twin, entered);
        assertBeside(true, narrow, narrow);
        assertBeside(true, new UnionType([dog, f.Void]), new UnionType([animal, f.Void]));
        assertBeside(true, new UnionType([dog, f.Void]), new UnionType([animal, text, f.Void]));
        assertBeside(true, new TupleType([dog, f.Int32]), new UnionType([new TupleType([wide, f.Int32]), text]));

        void assertBeside(bool converts, IMistType from, IMistType to)
        {
            Assert.True(ConversionRelation.IsWithin(from, to));
            Assert.Equal(converts, ConversionRelation.IsWithin(new TupleType([holder, from]), new TupleType([target, to])));
            Assert.Equal(converts, ConversionRelation.IsWithinAsItself(new TupleType([from, holder]), new TupleType([to, target])));
            Assert.Equal(converts ? ConversionKind.Implicit : ConversionKind.None,
                ConversionClassifier.Classify(new TupleType([holder, from]), new TupleType([target, to])));
        }
    }

    [Fact]
    public void AnOverloadAUnionCouldOnlyReachByAQualifiedUpcastIsNotChosen()
    {
        var f = new OwnedSlotFragments();
        var (holder, target, _) = Upcast(f);
        var text = f.Model.Type("String");
        var narrow = new UnionType([holder, text]);
        var qualified = Over(new UnionType([target, text]));
        var top = Over(UnknownType.Instance);
        var exact = Over(narrow);

        Assert.Same(top, selected([qualified, top], narrow));
        Assert.Same(qualified, selected([qualified, top], holder));
        Assert.Same(exact, selected([qualified, exact], holder));

        Method? selected(IReadOnlyList<Method> candidates, IMistType argument)
        {
            return OverloadResolution.Select(candidates, [HandBuiltModel.Literal(argument)], null, null, f.Model.Interner).Selected;
        }
    }

    [Fact]
    public void AQualifiedBaseOutranksTheWiderTargetsItCannotConvertTo()
    {
        var f = new OwnedSlotFragments();
        var (holder, target, root) = Upcast(f);
        var text = f.Model.Type("String");

        assertOutranks(target, UnknownType.Instance);
        assertOutranks(target, root);
        assertOutranks(new UnionType([target, text]), UnknownType.Instance);
        assertOutranks(new UnionType([target, text]), new UnionType([root, text]));
        assertOutranks(new TupleType([target, text]), new TupleType([root, text]));
        assertOutranks(new UnionType([holder, text]), new UnionType([target, text]));
        Assert.Equal(0, OverloadResolution.CompareConversions(holder, new UnionType([target, text]), root));

        void assertOutranks(IMistType narrower, IMistType wider)
        {
            Assert.False(ConversionRelation.IsWithin(narrower, wider));
            Assert.Equal(-1, OverloadResolution.CompareConversions(holder, narrower, wider));
            Assert.Equal(1, OverloadResolution.CompareConversions(holder, wider, narrower));
        }
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed, OwnershipKind.Frozen)]
    [InlineData(OwnershipKind.Frozen, OwnershipKind.Borrowed)]
    public void ATypeParameterReachesWhatItsQualifiedConstraintReaches_AndNoOtherClosing(OwnershipKind mode, OwnershipKind otherMode)
    {
        var f = new OwnedSlotFragments();
        var root = HandBuiltModel.Class("IRoot");
        var definition = Generic("IHolder<>", "T");
        var carrier = Generic("ICarrier<>", "T");
        definition.BaseAbstractTypes.AddRange([root, new ConstructedType(carrier, [definition.TypeParametersList[0]])]);
        var bound = new ConstructedType(definition, [Array(f, f.Model.Interner.GetOrCreateQualifiedType(f.Ticket, mode))]);
        var equal = new ConstructedType(definition, [Array(f, f.Model.Interner.GetOrCreateQualifiedType(f.Ticket, mode))]);
        var parameter = new TypeParameter("T", 0, new Scope(null), null);
        parameter.ConstraintsList.Add(new TypeConstraint(bound));
        var narrower = new TypeParameter("U", 1, new Scope(null), null);
        narrower.ConstraintsList.Add(new TypeConstraint(parameter));
        var free = new TypeParameter("V", 2, new Scope(null), null);

        Assert.Equal(ConversionKind.Implicit, ConversionClassifier.Classify(parameter, bound));
        Assert.Equal(ConversionKind.Implicit, ConversionClassifier.Classify(parameter, equal));
        Assert.Equal(ConversionKind.Implicit, ConversionClassifier.Classify(narrower, bound));
        Assert.Equal(ConversionKind.Implicit, ConversionClassifier.Classify(parameter, new ConstructedType(carrier, bound.TypeArguments)));

        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(bound, root));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(parameter, root));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(free, bound));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(bound, parameter));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(parameter, new ConstructedType(definition, [Array(f, f.Ticket)])));
        Assert.Equal(ConversionKind.None, ConversionClassifier.Classify(parameter,
            new ConstructedType(definition, [Array(f, f.Model.Interner.GetOrCreateQualifiedType(f.Ticket, otherMode))])));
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

    private static (ClassType Holder, ConstructedType Target, ClassType Root) Upcast(OwnedSlotFragments f)
    {
        var root = HandBuiltModel.Class("IRoot");
        var definition = Generic("IHolder<>", "T");
        definition.BaseAbstractTypes.Add(root);
        var target = new ConstructedType(definition, [Array(f, f.Model.Interner.GetOrCreateQualifiedType(f.Ticket, OwnershipKind.Borrowed))]);
        var holder = HandBuiltModel.Class("Holder");
        holder.BaseAbstractTypes.Add(target);
        return (holder, target, root);
    }

    private static Method Over(IMistType parameter)
    {
        return new Method("Over", UnknownType.Instance, [new Parameter("value", parameter)], new MemberModifiers());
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