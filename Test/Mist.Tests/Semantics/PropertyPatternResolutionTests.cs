// Property patterns: what a subpattern name resolves to, and how far the binders it introduces
// reach. Asserted on the MODEL, because output cannot tell these apart. A program that prints the
// right answer says only that SOME member answered; whether the subpattern was typed by that member
// -- which is what makes the nested pattern's own narrowing correct -- is visible only here. The
// negatives are compile failures and so exist nowhere else.

using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class PropertyPatternResolutionTests
{
    private readonly BindingFragments f = new();
    private readonly ClassType animal;
    private readonly ClassType dog;
    private readonly ClassType text;
    private readonly IMistType maybe;
    private readonly ConstructedType box;
    private readonly IMistType mixed;

    public PropertyPatternResolutionTests()
    {
        (animal, dog) = PatternBindingTypes.AnimalAndDog(f);
        var integer = f.Built.Type("Int32");
        text = f.Built.Type("String");
        var nothing = f.Built.Type("Void");
        var interner = f.Built.Interner;
        maybe = interner.GetOrCreateUnionType([text, nothing]);
        mixed = interner.GetOrCreateUnionType([animal, integer]);
        box = interner.GetOrCreateConstructedType(PatternBindingTypes.Box(f), [integer]);
        _ = PatternBindingTypes.Property(animal, "Name", text);
        _ = PatternBindingTypes.Property(animal, "Age", integer);
        _ = PatternBindingTypes.Property(dog, "Breed", text);
        _ = PatternBindingTypes.Property(text, "Length", integer);
        _ = BindingFragments.Member(animal, "Tag", text);
        PatternBindingTypes.Alias(f, "Hound", "Dog", dog);
        PatternBindingTypes.Alias(f, "MaybeDog", "Dog?", interner.GetOrCreateUnionType([dog, nothing]));
        PatternBindingTypes.Alias(f, "IntBox", "Box<int>", box);
        _ = f.Local("u", UnknownType.Instance);
        _ = f.Local("a", animal);
        _ = f.Local("dog", dog);
        _ = f.Local("maybe", maybe);
    }

    [Fact]
    public void ASubpatternName_ResolvesAsAMemberOfTheScrutineesType()
    {
        var subpattern = OnlySubpatternOf("{ Name: var who }", animal);

        Assert.Equal("Name", subpattern.MemberName);
        Assert.Equal("Standard.String", subpattern.Pattern.NarrowedType.FullyQualifiedName);
    }

    [Fact]
    public void ASubpatternOnAPrimitiveScrutinee_ResolvesAgainstItsDeclaredMembers()
    {
        var subpattern = OnlySubpatternOf("{ Length: > 3 }", text);

        Assert.Equal("Standard.Int32", subpattern.Pattern.NarrowedType.FullyQualifiedName);
        Assert.Empty(f.Errors());
    }

    [Fact]
    public void ASubpatternOnAConstructedGeneric_SubstitutesTheTypeArgument()
    {
        var subpattern = OnlySubpatternOf("{ item: > 3 }", box);

        Assert.Equal("Standard.Int32", subpattern.Pattern.NarrowedType.FullyQualifiedName);
    }

    [Fact]
    public void ASubpatternMayNameAnInheritedMember()
    {
        var subpattern = OnlySubpatternOf("{ Name: var who }", dog);

        Assert.Equal("Standard.String", subpattern.Pattern.NarrowedType.FullyQualifiedName);
        Assert.Empty(f.Errors());
    }

    [Fact]
    public void ASubpatternOnAnOptionalScrutinee_ResolvesAgainstWhatItHolds()
    {
        var pattern = Assert.IsType<PropertyPattern>(f.BindPattern("{ Length: > 3 }", maybe));

        Assert.Equal("Standard.String", pattern.NarrowedType.FullyQualifiedName);
        Assert.Empty(f.Errors());
    }

    [Fact]
    public void ANestedPropertyPattern_ScrutineesTheMemberTheOuterOneNamed()
    {
        var inner = Assert.IsType<PropertyPattern>(
            OnlySubpatternOf("{ Name: { Length: > 2 } }", animal).Pattern);

        Assert.Equal("Standard.String", inner.NarrowedType.FullyQualifiedName);
        Assert.Equal("Standard.Int32", Assert.Single(inner.Subpatterns).Pattern.NarrowedType.FullyQualifiedName);
    }

    [Fact]
    public void APropertyPattern_NarrowsToTheScrutineesOwnTypeAndKeepsNothing()
    {
        var pattern = Assert.IsType<PropertyPattern>(f.BindPattern("{ Age: > 3 }", animal));

        Assert.Equal("Probe.Animal", pattern.NarrowedType.FullyQualifiedName);
        Assert.Null(pattern.Binding);
    }

    [Fact]
    public void AnEmptyPropertyPattern_BindsAndSubpatternsNothing()
    {
        var pattern = Assert.IsType<PropertyPattern>(f.BindPattern("{ }", animal));

        Assert.Empty(pattern.Subpatterns);
        Assert.Empty(f.Errors());
    }

    [Theory]
    [InlineData("Dog")]
    [InlineData("Probe.Dog")]
    [InlineData("Hound")]
    [InlineData("Probe.Hound")]
    public void ATypedPropertyPattern_ResolvesItsPrefixAndMembersAgainstTheTestedType(string prefix)
    {
        var pattern = Assert.IsType<PropertyPattern>(f.BindPattern($"{prefix} {{ Breed: var breed }}", animal));

        Assert.NotNull(pattern.TypeTest);
        Assert.Equal("Probe.Dog", pattern.TypeTest.NarrowedType.FullyQualifiedName);
        Assert.Same(pattern.TypeTest.NarrowedType, pattern.NarrowedType);
        Assert.Null(pattern.Binding);

        var subpattern = Assert.Single(pattern.Subpatterns);
        var member = Assert.IsType<PropertyResult>(subpattern.Member);

        Assert.Same(pattern.NarrowedType, member.DeclaringType);
        Assert.Equal("Breed", member.Property.Name);
        Assert.Equal("Standard.String", subpattern.Pattern.NarrowedType.FullyQualifiedName);
        Assert.Empty(f.Errors());
    }

    [Fact]
    public void ATypedPropertyPatternOnUnknown_UsesTheTestedMembersInsteadOfUnknown()
    {
        var pattern = Assert.IsType<PropertyPattern>(f.BindPattern("Dog { Breed: var breed, Name: var name } whole", UnknownType.Instance));

        Assert.Equal("Probe.Dog", pattern.NarrowedType.FullyQualifiedName);
        Assert.NotNull(pattern.Binding);
        Assert.Same(pattern.NarrowedType, pattern.Binding.Type);
        Assert.Equal(["breed", "name"], pattern.Subpatterns.Select(subpattern => subpattern.Pattern.Binding?.Name));
        Assert.All(pattern.Subpatterns, subpattern => Assert.Equal("Standard.String", subpattern.MemberType.FullyQualifiedName));
        Assert.Equal("Probe.Animal", Assert.IsType<PropertyResult>(pattern.Subpatterns[1].Member).DeclaringType.FullyQualifiedName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOptionalAliasPrefix_NarrowsBeforeResolvingMembersAndBindingTheWholeValue(bool withMember)
    {
        var clause = withMember ? "{ Breed: var breed }" : "{ }";
        var pattern = Assert.IsType<PropertyPattern>(f.BindPattern($"MaybeDog {clause} whole", UnknownType.Instance));

        Assert.NotNull(pattern.TypeTest);
        Assert.Equal("Probe.Dog", pattern.TypeTest.NarrowedType.FullyQualifiedName);
        Assert.Same(pattern.TypeTest.NarrowedType, pattern.NarrowedType);
        Assert.NotNull(pattern.Binding);
        Assert.Same(pattern.NarrowedType, pattern.Binding.Type);

        if(withMember)
        {
            var subpattern = Assert.Single(pattern.Subpatterns);
            var member = Assert.IsType<PropertyResult>(subpattern.Member);
            Assert.Equal("Breed", member.Property.Name);
            Assert.Equal("Standard.String", subpattern.Pattern.Binding?.Type.FullyQualifiedName);
        }
        else
        {
            Assert.Empty(pattern.Subpatterns);
        }

        BindsCleanly($"if (u is MaybeDog {clause} whole && whole.Breed.Length > 0) {{ var kept = whole; }}");
    }

    [Fact]
    public void AClosedGenericAliasPrefix_SubstitutesTheTypeOfItsMember()
    {
        var pattern = Assert.IsType<PropertyPattern>(f.BindPattern("IntBox { item: var number } whole", UnknownType.Instance));

        Assert.NotNull(pattern.TypeTest);
        var constructed = Assert.IsType<ConstructedType>(pattern.TypeTest.NarrowedType);
        Assert.Equal("Standard.Int32", Assert.Single(constructed.TypeArguments).FullyQualifiedName);
        Assert.Equal("Standard.Int32", Assert.Single(pattern.Subpatterns).Pattern.Binding?.Type.FullyQualifiedName);
        Assert.NotNull(pattern.Binding);
        Assert.Same(constructed, pattern.Binding.Type);
    }

    [Fact]
    public void ATypedPropertyPatternOnAUnion_KeepsTheTypeTestAndItsConstituent()
    {
        var pattern = Assert.IsType<PropertyPattern>(f.BindPattern("Dog { Breed: var breed } whole", mixed));

        Assert.NotNull(pattern.TypeTest);
        Assert.NotNull(pattern.TypeTest.Constituent);
        Assert.Equal("Probe.Animal", pattern.TypeTest.Constituent.FullyQualifiedName);
        Assert.Equal("Probe.Dog", pattern.NarrowedType.FullyQualifiedName);
        Assert.Null(pattern.TypeTest.Binding);
        Assert.NotNull(pattern.Binding);
        Assert.Same(pattern.NarrowedType, pattern.Binding.Type);
    }

    [Fact]
    public void AnUntypedWholeValueBinding_KeepsTheNonVoidScrutineeType()
    {
        var pattern = Assert.IsType<PropertyPattern>(f.BindPattern("{ Length: var length } whole", maybe));

        Assert.Null(pattern.TypeTest);
        Assert.Equal("Standard.String", pattern.NarrowedType.FullyQualifiedName);
        Assert.NotNull(pattern.Binding);
        Assert.Equal("whole", pattern.Binding.Name);
        Assert.Same(pattern.NarrowedType, pattern.Binding.Type);
        Assert.Equal("Standard.Int32", Assert.Single(pattern.Subpatterns).Pattern.Binding?.Type.FullyQualifiedName);
        BindsCleanly("if (maybe is { Length: var length } whole && whole.Length == length) { var kept = whole; }");
    }

    [Fact]
    public void AnUntypedWholeValueBindingOnUnknown_StillKeepsUnknown()
    {
        var pattern = Assert.IsType<PropertyPattern>(f.BindPattern("{ } whole", UnknownType.Instance));

        Assert.Null(pattern.TypeTest);
        Assert.NotNull(pattern.Binding);
        _ = Assert.IsType<UnknownType>(pattern.Binding.Type);
    }

    [Fact]
    public void AnEmptyTypedPropertyPattern_KeepsItsTypeTestAndWholeValueBinding()
    {
        var pattern = Assert.IsType<PropertyPattern>(f.BindPattern("Dog { } whole", animal));

        Assert.Empty(pattern.Subpatterns);
        Assert.NotNull(pattern.TypeTest);
        Assert.NotNull(pattern.Binding);
        Assert.Equal("Probe.Dog", pattern.Binding.Type.FullyQualifiedName);
    }

    [Theory]
    [InlineData("a is Dog { Breed: var part } whole", "Breed", "Probe.Dog")]
    [InlineData("a is { Name: var part } whole", "Name", "Probe.Animal")]
    public void WholeAndSubpatternBindings_KeepTheirIdentityInTheConjunctAndBranch(string test, string memberName, string expectedWholeType)
    {
        var branch = Assert.IsType<IfStatement>(
            f.BindStatement($"if ({test} && whole.{memberName} == part) {{ var kept = whole; var piece = part; }}"));
        var condition = Assert.IsType<BinaryExpression>(branch.Condition);
        var pattern = Assert.IsType<PropertyPattern>(Assert.IsType<IsPatternExpression>(condition.Left).Pattern);
        var conjunct = Assert.IsType<BinaryExpression>(condition.Right);
        var memberAccess = Assert.IsType<MemberAccessExpression>(conjunct.Left);
        var wholeInCondition = Assert.IsType<LocalReferenceExpression>(memberAccess.Receiver);
        var partInCondition = Assert.IsType<LocalReferenceExpression>(conjunct.Right);
        var declarations = branch.ThenBranch.Statements.OfType<LocalDeclarationStatement>().ToArray();

        Assert.True(branch.ConditionBinds);
        Assert.NotNull(pattern.Binding);
        Assert.Equal(expectedWholeType, pattern.Binding.Type.FullyQualifiedName);
        Assert.Same(pattern.Binding, wholeInCondition.Local);
        Assert.Same(pattern.Binding, Assert.IsType<LocalReferenceExpression>(declarations[0].Initializer).Local);

        var part = Assert.Single(pattern.Subpatterns).Pattern.Binding;
        Assert.NotNull(part);
        Assert.Equal("Standard.String", part.Type.FullyQualifiedName);
        Assert.Same(part, partInCondition.Local);
        Assert.Same(part, Assert.IsType<LocalReferenceExpression>(declarations[1].Initializer).Local);
        Assert.Empty(f.Errors());
    }

    [Theory]
    [InlineData("if (a is Dog { Breed: var part } whole) { } else { var kept = whole; var piece = part; }")]
    [InlineData("if (a is Dog { Breed: var part } whole) { } var kept = whole; var piece = part;")]
    [InlineData("if (a is { Name: var part } whole) { } else { var kept = whole; var piece = part; }")]
    [InlineData("if (a is { Name: var part } whole) { } var kept = whole; var piece = part;")]
    public void WholeAndSubpatternBindings_DoNotEscapeTheGuardedBranch(string statement)
    {
        _ = f.BindStatements(statement);
        Assert.Equal(2, f.Errors("MIST0296").Count());
    }

    [Fact]
    public void SiblingConditions_CanReuseWholeAndSubpatternBindingNames()
    {
        _ = f.BindStatements("if (a is Dog { Breed: var part } whole) { } if (a is { Name: var part } whole) { }");
        Assert.Empty(f.Errors());
    }

    [Theory]
    [InlineData("Dog { Breed: var part } whole", "Breed", "Probe.Dog", "dog")]
    [InlineData("{ Name: var part } whole", "Name", "Probe.Animal", "a")]
    public void WholeAndSubpatternBindings_ReachTheirSwitchGuardAndResult(string test, string memberName, string expectedWholeType, string fallbackName)
    {
        var selection = Assert.IsType<SwitchExpression>(
            f.BindPostfix($"a switch {{ {test} when whole.{memberName} == part => whole, _ => {fallbackName} }}"));
        var arm = selection.Arms[0];
        var pattern = Assert.IsType<PropertyPattern>(arm.Pattern);
        var guard = Assert.IsType<BinaryExpression>(arm.Guard);
        var memberAccess = Assert.IsType<MemberAccessExpression>(guard.Left);

        Assert.NotNull(pattern.Binding);
        Assert.Equal(expectedWholeType, pattern.Binding.Type.FullyQualifiedName);
        Assert.Same(pattern.Binding, Assert.IsType<LocalReferenceExpression>(memberAccess.Receiver).Local);
        Assert.Same(pattern.Binding, Assert.IsType<LocalReferenceExpression>(arm.Result).Local);
        Assert.Same(Assert.Single(pattern.Subpatterns).Pattern.Binding, Assert.IsType<LocalReferenceExpression>(guard.Right).Local);
        Assert.Empty(f.Errors());
    }

    [Fact]
    public void AWholeValueSwitchBinding_DoesNotReachTheNextArmOrFollowingStatements()
    {
        _ = f.BindStatements(
            "var ok = a switch { Dog { Breed: var part } whole => whole, _ => whole }; var kept = whole; var piece = part;");

        Assert.Equal(3, f.Errors("MIST0296").Count());
    }

    [Theory]
    [InlineData("a is Dog { Breed: var part } whole or Animal")]
    [InlineData("a is not Dog { Breed: var part } whole")]
    [InlineData("a is { Name: var part } whole or { }")]
    [InlineData("a is not { Name: var part } whole")]
    public void WholeAndSubpatternBindingsUnderOrOrNot_AreBothRefused(string test)
    {
        _ = f.BindStatement($"if ({test}) {{ var kept = whole; var piece = part; }}");

        Assert.Equal(2, f.Errors("MIST0348").Count());
        Assert.Equal(2, f.Errors("MIST0296").Count());
    }

    [Theory]
    [InlineData("Dog { Breed: var _ } _")]
    [InlineData("{ Name: var _ } _")]
    public void ADiscardTrailingName_KeepsNeitherWholeNorSubpatternBinding(string test)
    {
        var pattern = Assert.IsType<PropertyPattern>(f.BindPattern(test, animal));

        Assert.Null(pattern.Binding);
        Assert.Null(Assert.Single(pattern.Subpatterns).Pattern.Binding);
        Assert.Empty(f.Errors());
        _ = f.BindPattern($"not {test}", animal);
        Assert.Empty(f.Errors());
        _ = f.BindPattern($"{test} or {{ }}", animal);
        Assert.Empty(f.Errors());
    }

    [Fact]
    public void AnUnresolvablePropertyPatternPrefix_ReportsTheTypeInsteadOfLookingUpMembers()
    {
        _ = Assert.IsType<ErrorExpression>(f.BindRelational("a is Nonexistent { Breed: var breed } whole"));

        _ = Assert.Single(f.Errors("MIST0298"));
        Assert.Empty(f.Errors("MIST0301"));
    }

    [Fact]
    public void SeveralSubpatterns_EachKeepTheirOwnBinder()
    {
        var pattern = Assert.IsType<PropertyPattern>(
            f.BindPattern("{ Age: int years, Name: var who }", animal));

        Assert.Equal(["years", "who"], pattern.Subpatterns.Select(s => s.Pattern.Binding?.Name));
        Assert.Null(pattern.Binding);
    }

    [Theory]
    [InlineData("if (a is { Age: int years, Name: var who }) { var probe = $\"{who}{years}\"; }")]
    [InlineData("if (a is { Name: var who } && who.Length > 0) { }")]
    public void APropertySubpatternBindingIsReadableWhereItsConditionHolds(string statement)
    {
        BindsCleanly(statement);
    }

    [Fact]
    public void ASubpatternBinder_IsNotReadableInTheElseBranch()
    {
        _ = f.BindStatement("if (a is { Name: var who }) { } else { var probe = who; }");

        _ = Assert.Single(f.Errors("MIST0296"));
    }

    [Fact]
    public void ASubpatternBinder_IsNotReadableAfterTheIf()
    {
        _ = f.BindStatements("if (a is { Name: var who }) { } var probe = who;");

        _ = Assert.Single(f.Errors("MIST0296"));
    }

    [Fact]
    public void ASwitchArmsSubpatternBinder_ReachesItsGuardAndItsResult()
    {
        _ = f.BindPostfix("""a switch { { Name: var who } when who.Length > 2 => who, _ => "none" }""");
        Assert.Empty(f.Errors());
    }

    [Fact]
    public void ASwitchArmsSubpatternBinder_DoesNotReachASiblingArm()
    {
        _ = f.BindPostfix("a switch { { Name: var who } => who, _ => who }");

        _ = Assert.Single(f.Errors("MIST0296"));
    }

    [Theory]
    [InlineData("{ Name: var who } or { Age: > 3 }")]
    [InlineData("not { Name: var who }")]
    public void APropertySubpatternBinderIsRefusedWhereBindingsAreForbidden(string pattern)
    {
        _ = f.BindPattern(pattern, animal);

        _ = Assert.Single(f.Errors("MIST0348"));
    }

    [Fact]
    public void ASubpatternBinderInAConjunction_IsPermitted()
    {
        _ = f.BindPattern("{ Age: > 3 } and { Name: var who }", animal);
        Assert.Empty(f.Errors());
    }

    [Fact]
    public void ASubpatternNamingNoMember_ErrorsOnceAndDoesNotPark()
    {
        _ = Assert.IsType<ErrorExpression>(f.BindRelational("a is { Nope: > 3 }"));

        _ = Assert.Single(f.Errors("MIST0301"));
    }

    [Fact]
    public void ASubpatternNamingAMethod_IsRefusedAsNotStorage()
    {
        _ = f.BindPattern("{ Tag: > 3 }", animal);

        _ = Assert.Single(f.Errors("MIST0349"));
        Assert.Empty(f.Errors("MIST0301"));
    }

    /// <summary>
    /// AN UNKNOWN SCRUTINEE ANSWERS EVERY MEMBER NAME, with unknown. Nothing is known about its shape, so
    /// the member can be called neither present nor missing, and the pattern that asks for it is the only
    /// thing that could have said -- which is what matching an anonymous type held as unknown IS. The
    /// subpattern therefore binds and takes unknown as its own scrutinee.
    /// </summary>
    [Fact]
    public void AScrutineeWithNoMembersToSpeakOf_AnswersWithUnknown()
    {
        _ = Assert.IsType<IsPatternExpression>(f.BindRelational("u is { Length: > 3 }"));
        Assert.Empty(f.Errors());

        _ = Assert.IsType<UnknownType>(OnlySubpatternOf("{ Length: var n }", UnknownType.Instance).Pattern.NarrowedType);
        _ = Assert.IsType<PropertyPattern>(f.BindPattern("{ }", UnknownType.Instance));
    }

    [Fact]
    public void AnEmptyPropertyPatternOnAnUnknownScrutinee_NarrowsNothing()
    {
        _ = Assert.IsType<UnknownType>(Assert.IsType<PropertyPattern>(f.BindPattern("{ }", UnknownType.Instance)).NarrowedType);
    }

    [Fact]
    public void ARefusedMember_LeavesLaterMembersAndTheWholeValueUsable()
    {
        var pattern = Assert.IsType<PropertyPattern>(f.BindPattern("{ Tag: var first, Name: var second, Name: var third } whole", animal));

        Assert.True(pattern.IsFailed);
        _ = Assert.IsType<ErrorType>(pattern.NarrowedType);
        Assert.Equal([true, false, false], pattern.Subpatterns.Select(subpattern => subpattern.IsMemberFailed));
        Assert.Equal([true, false, false], pattern.Subpatterns.Select(subpattern => subpattern.Pattern.Binding?.IsFailed));
        Assert.Same(pattern.Subpatterns[1].Member is PropertyResult second ? second.Property : null,
            Assert.IsType<PropertyResult>(pattern.Subpatterns[2].Member).Property);
        Assert.NotNull(pattern.Binding);
        Assert.Same(animal, pattern.Binding.Type);
        Assert.False(pattern.Binding.IsFailed);
        _ = Assert.Single(f.Errors());
    }

    [Theory]
    [InlineData("pack", "MIST0406")]
    [InlineData("alias", null)]
    public void AFailedLeadingType_FailsTheWholeValueWithoutJudgingMembers(string prefix, string? diagnostic)
    {
        if(prefix == "pack")
        {
            f.Types.DeclareTopLevelType("Lead", new TypeParameter("Lead", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed });
        }
        else
        {
            f.Register(new TypeAlias("Lead", "Probe", f.Types, null, new TypeAliasDeclarationNode()) { AliasedType = ErrorType.Instance, IsFailed = true });
        }

        var pattern = Assert.IsType<PropertyPattern>(f.BindPattern("Lead { Nope: var part } whole", animal));

        Assert.True(pattern.IsFailed);
        Assert.True(pattern.TypeTest?.IsFailed);
        Assert.True(pattern.Binding?.IsFailed);
        Assert.False(Assert.Single(pattern.Subpatterns).IsMemberFailed);
        Assert.Equal(diagnostic is null ? [] : [diagnostic], f.Errors().Select(error => error.Number.Value));
    }

    [Fact]
    public void ALeadingTypeInACloneConversion_TestsForTheOperand()
    {
        var conversion = new CastOperator(dog, new Parameter("value", animal), isImplicit: false, DeclarationFragments.Public)
        {
            ClonesThrough = BindingFragments.Member(animal, "Clone", animal),
        };
        var scope = new BodyScope(new ConversionScope(f.Scope) { Conversion = conversion });
        var syntax = ParsedSyntax.Parse("Dog { Name: var name } whole", MistParser.WithPositions.ParsePattern);

        var pattern = Assert.IsType<PropertyPattern>(PatternBinder.Bind(syntax, animal, new BindingContext(scope, null), f.Builder));

        Assert.Same(animal, pattern.NarrowedType);
        Assert.Same(animal, pattern.Binding?.Type);
        Assert.Same(animal, Assert.IsType<PropertyResult>(Assert.Single(pattern.Subpatterns).Member).DeclaringType);
        Assert.Empty(f.Errors());
    }

    private PropertySubpattern OnlySubpatternOf(string pattern, IMistType type)
    {
        return Assert.Single(Assert.IsType<PropertyPattern>(f.BindPattern(pattern, type)).Subpatterns);
    }

    private void BindsCleanly(string statement)
    {
        _ = f.BindStatement(statement);
        Assert.Empty(f.Errors());
    }
}