using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

// A slot is declared on the abstract IShape and a filler on the class Thing, so each type parameter belongs to the
// declaration a real one would.
[Trait("Tier", "1")]
public sealed class SlotSignatureDecisionTests
{
    private readonly HandBuiltModel built = new();
    private readonly AbstractType shape = new("IShape", "Probe", new Scope(null), null, null);
    private readonly ClassType thing = HandBuiltModel.Class("Thing");
    private readonly AbstractType show = new("IShow", "Probe", new Scope(null), null, null);
    private readonly AbstractType rank = new("IRank<>", "Probe", new Scope(null), null, null);
    private readonly AbstractType derived = new("IDerived", "Probe", new Scope(null), null, null);

    public SlotSignatureDecisionTests()
    {
        rank.TypeParametersList.Add(new TypeParameter("R", 0, rank.Scope, rank));
        derived.BaseAbstractTypes.Add(show);
    }

    [Theory]
    [InlineData("x", "y", "Int32", true)]
    [InlineData(null, null, "Int32", true)]
    [InlineData("a", "b", "String", false)]
    public void ATuplesElementNamesNeverCountAtAnyDepth(string? first, string? second, string element, bool answers)
    {
        IMistType filled = built.Interner.GetOrCreateTupleType([Int, built.Type(element)]);
        var slot = named(built.Interner.GetOrCreateTupleType([Int, Int]), "a", "b");
        var filler = first is null ? filled : named(filled, first, second);

        Assert.Equal(answers, SlotSignatures.Agree(slot, filler));
        Assert.Equal(answers, SlotSignatures.Agree(
            built.Interner.GetOrCreateTupleType([slot, Int]), built.Interner.GetOrCreateTupleType([filler, Int])));

        static NamedTupleType named(IMistType tuple, params string?[] names)
        {
            return new NamedTupleType((TupleType)tuple, names);
        }
    }

    [Theory]
    [InlineData(OwnershipKind.Unrestricted, OwnershipKind.Borrowed, false)]
    [InlineData(OwnershipKind.Borrowed, OwnershipKind.Borrowed, true)]
    [InlineData(OwnershipKind.Borrowed, OwnershipKind.Unrestricted, true)]
    [InlineData(OwnershipKind.Frozen, OwnershipKind.Borrowed, false)]
    [InlineData(OwnershipKind.Frozen, OwnershipKind.Frozen, true)]
    public void AnImplementationCanRetainOnlyWhatTheSlotDeclares(OwnershipKind declared, OwnershipKind implemented, bool answers)
    {
        var borrowed = LendFragments.Tier("borrowed");
        var slot = new Method("Add", Int, [new Parameter("value", thing, borrowed) { RetainedOwnership = declared }], default);
        var filler = new Method("Add", Int, [new Parameter("value", thing, borrowed) { RetainedOwnership = implemented }], default);

        Assert.Equal(answers, SlotSignatures.Answers(CloneDerivation.Empty, slot, filler, TypeSubstitution.Empty, built.Interner));
    }

    [Theory]
    [InlineData(OwnershipKind.Frozen, OwnershipKind.Borrowed, OwnershipKind.Frozen, false)]
    [InlineData(OwnershipKind.Frozen, OwnershipKind.Borrowed, OwnershipKind.Unrestricted, false)]
    [InlineData(OwnershipKind.Frozen, OwnershipKind.Owned, OwnershipKind.Unrestricted, false)]
    [InlineData(OwnershipKind.Borrowed, OwnershipKind.Frozen, OwnershipKind.Frozen, true)]
    [InlineData(OwnershipKind.Frozen, OwnershipKind.Borrowed, OwnershipKind.Unrestricted, false, false)]
    [InlineData(OwnershipKind.Borrowed, OwnershipKind.Frozen, OwnershipKind.Unrestricted, true, false)]
    public void ALeaseParameterAllowsOnlyTheArgumentAccessOfferedByTheSlot(
        OwnershipKind promised, OwnershipKind required, OwnershipKind retained, bool answers, bool slotCaptures = true)
    {
        var input = new Parameter("value", thing, new ParameterModifier(false, false, promised))
        {
            RetainedOwnership = slotCaptures ? OwnershipKind.Frozen : OwnershipKind.Unrestricted,
        };
        var implementation = new Parameter("value", thing, new ParameterModifier(false, false, required)) { RetainedOwnership = retained };
        var slot = new Method("Add", Int, [input], default);
        var filler = new Method("Add", Int, [implementation], default);

        Assert.Equal(answers, SlotSignatures.Answers(CloneDerivation.Empty, slot, filler, TypeSubstitution.Empty, built.Interner));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConditionalFillerRequiresEvidenceFromThePublicSlot(bool promised)
    {
        var declared = Owned("E", shape);
        var implementing = Owned("T", thing);
        var condition = new TypeParameter("T", 0, thing.Scope, thing) { EnclosingParameter = implementing };
        condition.ConstraintsList.Add(new TypeConstraint(show));
        var slot = Declare(shape, "Use", Int, [], Passed("x", declared, ByRefDirection.None));
        if(promised)
        {
            var exposed = new TypeParameter("E", 0, shape.Scope, shape) { EnclosingParameter = declared };
            exposed.ConstraintsList.Add(new TypeConstraint(show));
            slot.EnclosingConditions.Add(exposed);
        }

        var filler = Declare(thing, "Use", Int, [], Passed("x", condition, ByRefDirection.None));
        filler.EnclosingConditions.Add(condition);

        Assert.Equal(promised, SlotSignatures.Answers(CloneDerivation.Empty, slot, filler, TypeSubstitution.Empty.With(declared, implementing), TypeSubstitution.Empty, built.Interner));
    }

    private IMistType Int => built.Type("Int32");

    private IMistType Text => built.Type("String");

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void OptionalSlotProjectionsAgreeByReceiverAndArguments(bool sameReceiver, bool sameArgument, bool expected)
    {
        var held = new TypeSlot("Held<>", 0, shape.Scope, shape);
        held.TypeParametersList.Add(Owned("Item", shape));
        var receiver = Owned("T", thing);
        var other = sameReceiver ? receiver : Owned("T", thing);
        var left = new AssociatedType(receiver, held, shape, [Int]);
        var right = new AssociatedType(other, held, shape, [sameArgument ? Int : Text]);
        var absence = built.Type("Void");

        Assert.Equal(expected, SlotSignatures.Agree(new UnionType([left, absence]), new UnionType([right, absence])));
    }

    [Theory]
    [InlineData(ByRefDirection.Ref, ByRefDirection.Ref, true)]
    [InlineData(ByRefDirection.In, ByRefDirection.In, true)]
    [InlineData(ByRefDirection.None, ByRefDirection.None, true)]
    [InlineData(ByRefDirection.Ref, ByRefDirection.None, false)]
    [InlineData(ByRefDirection.None, ByRefDirection.Ref, false)]
    [InlineData(ByRefDirection.In, ByRefDirection.Ref, false)]
    [InlineData(ByRefDirection.Ref, ByRefDirection.In, false)]
    public void AParameterAnswersOnlyWhenPassedTheSameWay(ByRefDirection slotPassing, ByRefDirection fillerPassing, bool answers)
    {
        var slot = Declare(shape, "Act", Int, [], Passed("x", Int, slotPassing));
        var filler = Declare(thing, "Act", Int, [], Passed("y", Int, fillerPassing));

        Assert.Equal(answers, SlotSignatures.Answers(CloneDerivation.Empty, slot, filler, TypeSubstitution.Empty, built.Interner));
    }

    [Theory]
    [InlineData(OwnershipKind.Owned, OwnershipKind.Unrestricted)]
    [InlineData(OwnershipKind.Borrowed, OwnershipKind.Frozen)]
    public void AParametersOwnershipIsNoPartOfHowItIsPassed(OwnershipKind slotTier, OwnershipKind fillerTier)
    {
        var slot = Declare(shape, "Act", Int, [], new Parameter("x", Int, new ParameterModifier(false, false, slotTier)));
        var filler = Declare(thing, "Act", Int, [], new Parameter("x", Int, new ParameterModifier(false, false, fillerTier)));

        Assert.True(SlotSignatures.Answers(CloneDerivation.Empty, slot, filler, TypeSubstitution.Empty, built.Interner));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, false, true)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    public void ARefReturnAnswersOnlyARefReturn(bool slotRef, bool fillerRef, bool answers)
    {
        var slot = Declare(shape, "Get", Int, [], modifiers: DeclarationFragments.Public with { IsRef = slotRef });
        var filler = Declare(thing, "Get", Int, [], modifiers: DeclarationFragments.Public with { IsRef = fillerRef });

        Assert.Equal(answers, SlotSignatures.Answers(CloneDerivation.Empty, slot, filler, TypeSubstitution.Empty, built.Interner));
    }

    [Theory]
    [InlineData("T", "T", "U", "U", true)]
    [InlineData("T", "T", "Int32", "Int32", false)]
    [InlineData("T", "T", "U", "Int32", false)]
    [InlineData("Int32", "T", "Int32", "U", true)]
    [InlineData("Int32", "Int32", "U", "U", false)]
    [InlineData("List<T>", "T", "List<U>", "U", true)]
    [InlineData("List<T>", "T", "List<Int32>", "Int32", false)]
    [InlineData("(T, T)", "T", "(U, U)", "U", true)]
    [InlineData("(T, T)", "T", "(Int32, Int32)", "Int32", false)]
    [InlineData("T?", "T", "U?", "U", true)]
    [InlineData("T?", "T", "Int32?", "Int32", false)]
    [InlineData("func<T>", "T", "func<U>", "U", true)]
    [InlineData("func<T>", "T", "func<Int32>", "Int32", false)]
    public void AGenericSlotIsAnsweredByTheFillersOwnParameterInEveryPosition(
        string slotReturns, string slotTakes, string fillerReturns, string fillerTakes, bool answers)
    {
        var t = Owned("T", shape);
        var u = Owned("U", thing);
        var slot = Declare(shape, "Identity", Spelled(slotReturns, t), [t], new Parameter("x", Spelled(slotTakes, t)));
        var filler = Declare(thing, "Identity", Spelled(fillerReturns, u), [u], new Parameter("x", Spelled(fillerTakes, u)));

        Assert.Equal(answers, SlotSignatures.Answers(CloneDerivation.Empty, slot, filler, TypeSubstitution.Empty, built.Interner));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void TwoMethodTypeParametersCorrespondByPosition(int returned, bool answers)
    {
        var (a, b) = (Owned("A", shape, 0), Owned("B", shape, 1));
        var (x, y) = (Owned("A", thing, 0), Owned("B", thing, 1));
        var slot = Declare(shape, "First", a, [a, b], new Parameter("a", a), new Parameter("b", b));
        var filler = Declare(thing, "First", returned == 0 ? x : y, [x, y], new Parameter("a", x), new Parameter("b", y));

        Assert.Equal(answers, SlotSignatures.Answers(CloneDerivation.Empty, slot, filler, TypeSubstitution.Empty, built.Interner));
    }

    [Fact]
    public void AGenericSlotIsNotAnsweredByAMemberWithAnotherCountOfTypeParameters()
    {
        var t = Owned("T", shape);
        var slot = Declare(shape, "Make", t, [t]);
        var filler = Declare(thing, "Make", Int, []);

        Assert.False(SlotSignatures.Answers(CloneDerivation.Empty, slot, filler, TypeSubstitution.Empty, built.Interner));
    }

    [Theory]
    [InlineData("Int32", true)]
    [InlineData("String", false)]
    public void AnAbstractsTypeArgumentClosesTheSlot(string filled, bool answers)
    {
        var t = Owned("T", shape);
        var slot = Declare(shape, "Get", t, []);
        var filler = Declare(thing, "Get", built.Type(filled), []);

        Assert.Equal(answers, SlotSignatures.Answers(CloneDerivation.Empty, slot, filler, TypeSubstitution.ForParameters([t], [Int]), built.Interner));
    }

    [Theory]
    [InlineData("Int32", true)]
    [InlineData("String", false)]
    public void AnInheritedFillerIsReadThroughTheBaseItCameFrom(string baseArgument, bool answers)
    {
        var held = Owned("U", HandBuiltModel.Class("Base"));
        var slot = Declare(shape, "Get", Int, []);
        var filler = Declare(thing, "Get", held, []);
        var throughBase = TypeSubstitution.ForParameters([held], [built.Type(baseArgument)]);

        Assert.Equal(answers, SlotSignatures.Answers(CloneDerivation.Empty, slot, filler, TypeSubstitution.Empty, throughBase, built.Interner));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void AConformersOwnTypeParameterAgreesOnlyWithItself(bool returnsTheOther, bool answers)
    {
        var abstractParameter = Owned("T", shape);
        var (t, u) = (Owned("T", thing, 0), Owned("U", thing, 1));
        var slot = Declare(shape, "Get", abstractParameter, []);
        var filler = Declare(thing, "Get", returnsTheOther ? u : t, []);

        Assert.Equal(answers, SlotSignatures.Answers(CloneDerivation.Empty, slot, filler, TypeSubstitution.ForParameters([abstractParameter], [t]), built.Interner));
    }

    [Fact]
    public void AnAbstractsParameterTheConformerGaveNoArgumentFor_AgreesWithAnything()
    {
        Assert.True(SlotSignatures.Agree(Owned("T", shape), Int));
        Assert.True(SlotSignatures.Agree(Text, Owned("T", shape)));
    }

    [Fact]
    public void AnAssociatedTypeSlot_AgreesWithTheConformersNestedType()
    {
        var kind = new TypeSlot("Kind", 0, shape.Scope, shape);

        Assert.True(SlotSignatures.Agree(kind, HandBuiltModel.Class("Kind")));
    }

    [Theory]
    [InlineData("Element", "String", true)]
    [InlineData("Element", "Int32", false)]
    [InlineData("List<Element>", "List<String>", true)]
    [InlineData("List<Element>", "List<Int32>", false)]
    public void AClosedAssociatedSlot_IsAnsweredOnlyByItsFiller(string slotSpelling, string fillerSpelling, bool answers)
    {
        var element = new TypeSlot("Element", 0, shape.Scope, shape);
        var slot = Declare(shape, "Take", Spelled(slotSpelling, element), [], new Parameter("x", Spelled(slotSpelling, element)));
        var filler = Declare(thing, "Take", Filled(fillerSpelling), [], new Parameter("x", Filled(fillerSpelling)));

        Assert.Equal(answers, SlotSignatures.Answers(CloneDerivation.Empty, slot, filler, TypeSubstitution.ForParameters([element], [Text]), built.Interner));
    }

    [Fact]
    public void AClosedSlotAndARenamedMethodTypeParameter_CloseTogether()
    {
        var element = new TypeSlot("Element", 0, shape.Scope, shape);
        var (t, u) = (Owned("T", shape), Owned("U", thing));
        var slot = Declare(shape, "Echo", t, [t], new Parameter("value", t), new Parameter("tag", element));
        var filler = Declare(thing, "Echo", u, [u], new Parameter("value", u), new Parameter("tag", Text));
        var crossed = Declare(thing, "Echo", u, [u], new Parameter("value", Text), new Parameter("tag", u));

        Assert.True(SlotSignatures.Answers(CloneDerivation.Empty, slot, filler, TypeSubstitution.ForParameters([element], [Text]), built.Interner));
        Assert.False(SlotSignatures.Answers(CloneDerivation.Empty, slot, crossed, TypeSubstitution.ForParameters([element], [Text]), built.Interner));
    }

    [Theory]
    [InlineData("", "IShow", "IShow")]
    [InlineData("IShow", "IShow", "")]
    [InlineData("IShow", "", "")]
    [InlineData("IShow, class", "class", "")]
    [InlineData("class", "IShow, class", "IShow")]
    [InlineData("class", "struct", "struct")]
    [InlineData("stampable", "struct", "")]
    [InlineData("IDerived", "IShow", "")]
    [InlineData("IRank<T>", "IRank<U>", "")]
    [InlineData("IRank<Int32>", "IRank<U>", "IRank<U>")]
    [InlineData("new(Int32)", "new(Int32)", "")]
    [InlineData("", "new(Int32)", "new(Int32)")]
    public void AGenericAnswer_MayRequireOnlyWhatItsSlotPromises(string promised, string required, string strengthened)
    {
        var (t, u) = (Owned("T", shape), Owned("U", thing));
        var slot = Declare(shape, "Pick", t, [t], new Parameter("value", t));
        var filler = Declare(thing, "Pick", u, [u], new Parameter("value", u));
        Constrain(t, promised, t);
        Constrain(u, required, u);

        var found = SlotSignatures.Strengthened(slot, filler, TypeSubstitution.Empty, TypeSubstitution.Empty, HandBuiltModel.Node(), built.Interner).ToList();

        Assert.All(found, each => Assert.Same(u, each.Parameter));
        Assert.Equal(strengthened, string.Join(", ", found.Select(each => Spelling(each.Constraint))));
    }

    [Fact]
    public void AFailedPromise_JudgesNothingAboutItsParameter()
    {
        var (t, u) = (Owned("T", shape), Owned("U", thing));
        var slot = Declare(shape, "Pick", t, [t], new Parameter("value", t));
        var filler = Declare(thing, "Pick", u, [u], new Parameter("value", u));
        t.ConstraintsList.Add(new TypeConstraint(ErrorType.Instance));
        Constrain(u, "IShow", u);

        Assert.Empty(SlotSignatures.Strengthened(slot, filler, TypeSubstitution.Empty, TypeSubstitution.Empty, HandBuiltModel.Node(), built.Interner));
    }

    [Fact]
    public void AnErrorOnEitherSide_AgreesSoNothingCascades()
    {
        Assert.True(SlotSignatures.Agree(ErrorType.Instance, Int));
        Assert.True(SlotSignatures.Agree(Int, ErrorType.Instance));
    }

    [Fact]
    public void UnknownIsATypeAndAgreesOnlyWithItself()
    {
        Assert.True(SlotSignatures.Agree(UnknownType.Instance, UnknownType.Instance));
        Assert.False(SlotSignatures.Agree(UnknownType.Instance, Int));
    }

    [Theory]
    [InlineData("Int32", "Int32", true)]
    [InlineData("String", "Int32", false)]
    [InlineData("Int32", "String", false)]
    public void AnIndexerIsReadThroughBothSubstitutions(string inheritedType, string inheritedParameter, bool answers)
    {
        var (t, k) = (Owned("T", shape, 0), Owned("K", shape, 1));
        var (u, j) = (Owned("U", thing, 0), Owned("J", thing, 1));
        var slot = new Indexer(t, [new Parameter("key", k)], DeclarationFragments.Public);
        var filler = new Indexer(u, [new Parameter("key", j)], DeclarationFragments.Public);
        var slotClosing = TypeSubstitution.ForParameters([t, k], [Int, Int]);
        var throughBase = TypeSubstitution.ForParameters([u, j], [built.Type(inheritedType), built.Type(inheritedParameter)]);

        Assert.Equal(answers, SlotSignatures.Answers(slot, filler, slotClosing, throughBase, built.Interner));
    }

    [Theory]
    [InlineData(ByRefDirection.None, false, true)]
    [InlineData(ByRefDirection.Ref, false, false)]
    [InlineData(ByRefDirection.None, true, false)]
    public void AnIndexerAnswersOnlyWithTheSamePassingAndReturn(ByRefDirection fillerPassing, bool fillerRef, bool answers)
    {
        var slot = new Indexer(Int, [new Parameter("i", Int)], DeclarationFragments.Public);
        var filler = new Indexer(Int, [Passed("i", Int, fillerPassing)], DeclarationFragments.Public with { IsRef = fillerRef });

        Assert.Equal(answers, SlotSignatures.Answers(slot, filler, TypeSubstitution.Empty, TypeSubstitution.Empty, built.Interner));
    }

    [Fact]
    public void ASlotIsDisplayedWithItsTypeParametersAndPassing()
    {
        var t = Owned("T", shape);
        var slot = Declare(shape, "Act", t, [t], Passed("x", t, ByRefDirection.Ref), Passed("y", Int, ByRefDirection.In));
        var indexer = new Indexer(Int, [Passed("i", Int, ByRefDirection.Ref)], DeclarationFragments.Public with { IsRef = true });

        Assert.Equal("T Act<T>(ref T, readonly ref int)", SlotSignatures.Display(slot, TypeSubstitution.Empty, built.Interner));
        Assert.Equal("ref int this[ref int]", SlotSignatures.Display(indexer, TypeSubstitution.Empty, built.Interner));
    }

    [Theory]
    [InlineData("owned-value", true)]
    [InlineData("ordinary", false)]
    [InlineData("copyable-owned-struct", false)]
    public void TheIClonableSlotOwesAnOwnedReturnExactlyWhenItIsClosedOverAnOwnedValue(string argument, bool owed)
    {
        var clones = new CloneFragments();
        var point = new StructType("Point", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { IsOwned = true, IsReadonly = true },
        };
        IMistType closing = argument switch
        {
            "owned-value" => CloneFragments.Class("Engine", owned: true),
            "ordinary" => CloneFragments.Class("Cache"),
            _ => point,
        };
        var substitution = TypeSubstitution.Empty.With(clones.Clonable.TypeParametersList[0], closing);

        Assert.Equal(owed, SlotSignatures.OwesOwnedReturn(clones.Slot, substitution, built.Interner, new CloneDerivation([point])));
        Assert.Equal(owed, SlotSignatures.Display(clones.Slot, substitution, built.Interner, owed).StartsWith("owned ", StringComparison.Ordinal));
    }

    [Fact]
    public void AnOwnedSlotOwesAnOwnedReturnWhateverItIsClosedOver()
    {
        var slot = Declare(shape, "Make", Int, [], DeclarationFragments.Public with { IsOwned = true });

        Assert.True(SlotSignatures.OwesOwnedReturn(slot, TypeSubstitution.Empty, built.Interner, new CloneDerivation([])));
    }

    private static Method Declare(
        MemberType owner, string name, IMistType returns, TypeParameter[] typeParameters, params Parameter[] parameters)
    {
        return Declare(owner, name, returns, typeParameters, DeclarationFragments.Public, parameters);
    }

    private static Method Declare(
        MemberType owner, string name, IMistType returns, TypeParameter[] typeParameters, MemberModifiers modifiers, params Parameter[] parameters)
    {
        var method = new Method(name, returns, [.. parameters], modifiers) { DeclaringType = owner };
        method.TypeParametersList.AddRange(typeParameters);
        return method;
    }

    private static TypeParameter Owned(string name, MistType owner, int ordinal = 0)
    {
        return new TypeParameter(name, ordinal, new Scope(null), owner);
    }

    private void Constrain(TypeParameter parameter, string constraints, TypeParameter self)
    {
        foreach(var constraint in constraints.Split(", ", StringSplitOptions.RemoveEmptyEntries))
        {
            parameter.ConstraintsList.Add(constraint switch
            {
                "class" => new KeywordConstraint(TypeParameterConstraintKind.Class),
                "struct" => new KeywordConstraint(TypeParameterConstraintKind.Struct),
                "stampable" => new KeywordConstraint(TypeParameterConstraintKind.Stampable),
                "new(Int32)" => new ConstructorConstraint([Int]),
                "IRank<Int32>" => new TypeConstraint(built.Interner.GetOrCreateConstructedType(rank, [Int])),
                _ when constraint.StartsWith("IRank<", StringComparison.Ordinal) => new TypeConstraint(built.Interner.GetOrCreateConstructedType(rank, [self])),
                "IDerived" => new TypeConstraint(derived),
                _ => new TypeConstraint(show),
            });
        }
    }

    private static string Spelling(TypeParameterConstraint constraint)
    {
        return constraint switch
        {
            TypeConstraint { ConstraintType: ConstructedType constructed } => $"{MistType.StripArity(constructed.Definition.Name)}<{constructed.TypeArguments[0].Name}>",
            TypeConstraint typed => typed.ConstraintType.Name,
            ConstructorConstraint => "new(Int32)",
            _ => constraint.Kind.ToString().ToLowerInvariant(),
        };
    }

    private IMistType Filled(string spelling)
    {
        var element = built.Type(spelling.Contains("Int32", StringComparison.Ordinal) ? "Int32" : "String");

        return spelling.StartsWith("List<", StringComparison.Ordinal)
            ? built.Interner.GetOrCreateConstructedType(built.Type("List<>"), [element])
            : element;
    }

    private static Parameter Passed(string name, IMistType type, ByRefDirection passing)
    {
        var isRef = passing != ByRefDirection.None;
        return new Parameter(name, type, new ParameterModifier(passing == ByRefDirection.In, isRef, OwnershipKind.Unrestricted, passing));
    }

    private IMistType Spelled(string spelling, TypeParameter parameter)
    {
        var interner = built.Interner;
        var element = spelling.Contains("Int32", StringComparison.Ordinal) ? Int : parameter;

        return spelling switch
        {
            _ when spelling.StartsWith("List<", StringComparison.Ordinal) => interner.GetOrCreateConstructedType(built.Type("List<>"), [element]),
            _ when spelling.StartsWith('(') => interner.GetOrCreateTupleType([element, element]),
            _ when spelling.EndsWith('?') => interner.GetOrCreateUnionType([element, built.Type("None")]),
            _ when spelling.StartsWith("func<", StringComparison.Ordinal) => interner.GetOrCreateFunctionType([], element),
            _ => element,
        };
    }

    [Fact]
    public void AnAsyncAnswerCanShareTheBorrowedLocationOfAnAsyncSlot()
    {
        var value = HandBuiltModel.Struct("Value");
        value.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var asyncMember = new MemberModifiers { IsAsync = true };
        var slot = new Method("Use", Int, [LifetimeFragments.Owned("g", value, OwnershipKind.Borrowed)], asyncMember);
        var answer = new Method("Use", Int, [LifetimeFragments.Owned("g", value, OwnershipKind.Borrowed)], asyncMember);

        Assert.True(SlotSignatures.Answers(CloneDerivation.Empty, slot, answer, TypeSubstitution.Empty, built.Interner));
    }

    [Fact]
    public void AnAsyncAnswerCannotDemandMutableAccessToAFrozenSlot()
    {
        var asyncMember = new MemberModifiers { IsAsync = true };
        var slot = new Method("Use", Int, [new Parameter("item", thing, new ParameterModifier(false, false, OwnershipKind.Frozen))], asyncMember);
        var answer = new Method("Use", Int, [new Parameter("item", thing, new ParameterModifier(false, false, OwnershipKind.Borrowed))], asyncMember);

        Assert.False(SlotSignatures.Answers(CloneDerivation.Empty, slot, answer, TypeSubstitution.Empty, built.Interner));
    }
}