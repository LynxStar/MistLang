using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.RuntimeDependentValues;

/// <summary>
/// The fourth kind of <see cref="DependentDomains"/>, a readonly stampable type (runtime-dependent-values Requirement 6).
/// </summary>
[Trait("Tier", "1")]
public sealed class ReadonlyStampableDomainDecisionTests
{
    private readonly StructType int32 = Primitive("Int32");
    private readonly StructType point;

    public ReadonlyStampableDomainDecisionTests()
    {
        point = Struct("Point", isReadonly: true, ("X", int32), ("Y", int32));
    }

    [Fact]
    public void AReadonlyStructOfIntegralFieldsIsTheFourthKind()
    {
        Assert.Equal(DependentKind.ReadonlyStampable, DependentDomains.KindOf(point));
        Assert.Same(point, DependentDomains.Primitive(point));
    }

    [Fact]
    public void AReadonlyStructNestingAnotherOfIntegralFieldsIsAdmitted()
    {
        var segment = Struct("Segment", isReadonly: true, ("From", point), ("To", point), ("Closed", Primitive("Boolean")), ("Tag", Primitive("Char")));

        Assert.Equal(DependentKind.ReadonlyStampable, DependentDomains.KindOf(segment));
    }

    [Fact]
    public void ARefinementOrAnAliasOfOneIsAdmittedThroughTheTypeItNames()
    {
        var right = HandBuiltModel.Refined(point, "Right");
        var spot = Alias("Spot", point);
        var rightSpot = Alias("RightSpot", right);

        Assert.Same(point, DependentDomains.Primitive(right));
        Assert.Same(point, DependentDomains.Primitive(spot));
        Assert.Same(point, DependentDomains.Primitive(rightSpot));
    }

    [Theory]
    [InlineData("a class")]
    [InlineData("a mutable stampable struct")]
    [InlineData("a readonly struct holding a reference")]
    [InlineData("Single")]
    [InlineData("Double")]
    [InlineData("Decimal")]
    [InlineData("an enum")]
    [InlineData("a newtype")]
    [InlineData("a newtype's clone of a readonly stampable struct")]
    [InlineData("a readonly struct holding a double")]
    [InlineData("a readonly struct nesting a float")]
    [InlineData("a readonly struct nesting a decimal through a mutable struct")]
    [InlineData("an alias of a readonly struct holding a double")]
    [InlineData("a refinement of a readonly struct holding a double")]
    public void ATypeWhoseValueIsNotItsIdentityIsNoDomain(string shape)
    {
        Assert.Null(DependentDomains.Primitive(Refused(shape)));
    }

    [Theory]
    [InlineData("a range with 0", true)]
    [InlineData("a range without 0", false)]
    [InlineData("a range of an enum with its default", true)]
    [InlineData("a range of an enum without its default", false)]
    public void AReadonlyStructHoldingARangeIsAdmittedWhenTheRangeHoldsItsDefault(string range, bool admitted)
    {
        var setting = Struct("Setting", isReadonly: true, ("Level", Range(range)));

        Assert.Equal(admitted ? DependentKind.ReadonlyStampable : null, DependentDomains.KindOf(setting));
    }

    [Fact]
    public void AParameterForwardsOnlyIntoTheSameReadonlyStampableType()
    {
        var twin = Struct("Twin", isReadonly: true, ("X", int32), ("Y", int32));

        Assert.True(DependentDomains.Forwards(point, point));
        Assert.True(DependentDomains.Forwards(HandBuiltModel.Refined(point, "Right"), point));
        Assert.True(DependentDomains.Forwards(Alias("Spot", point), point));
        Assert.False(DependentDomains.Forwards(twin, point));
        Assert.False(DependentDomains.Forwards(int32, point));
        Assert.False(DependentDomains.Forwards(point, int32));
    }

    [Fact]
    public void NoLiteralFillsASlotOfTheFourthKind()
    {
        var slot = new TypeParameter("P", 0, new Scope(null), null) { IsDependent = true, Domain = point };

        Assert.False(DependentDomains.Holds(point, 5L));
        Assert.Equal("MIST0280", RefinementAnalyzer.DomainFinding(slot, new LiftedType(int32, 5L))?.Number.Value);
    }

    [Fact]
    public void ARefinementNameFillsASlotOfAnAliasedStampableDomain()
    {
        var domain = Alias("Spot", point);
        var slot = new TypeParameter("P", 0, new Scope(null), null) { IsDependent = true, Domain = domain };
        var name = Alias("RightSpot", HandBuiltModel.Refined(point, "Right"));
        var interner = new HandBuiltModel().Interner;

        var argument = RefinementClosings.Argument(name, slot, interner);

        Assert.NotNull(argument);
        Assert.Same(name, argument.Refinement);
        Assert.Null(RefinementClosings.Argument(domain, slot, interner));
    }

    [Fact]
    public void ARefinementOfThePendingStructBindsBeforeItsStorageIsResolved()
    {
        var pending = HandBuiltModel.Struct("Pending");
        var slot = new TypeParameter("P", 0, new Scope(null), null) { IsDependent = true, Domain = Alias("Domain", pending) };
        var right = Alias("Right", HandBuiltModel.Refined(pending, "Positive"));
        var other = HandBuiltModel.Refined(HandBuiltModel.Struct("Other"), "OtherPositive");
        var interner = new HandBuiltModel().Interner;

        Assert.Null(RefinementClosings.Argument(right, slot, interner));
        var argument = RefinementClosings.Argument(right, slot, interner, domainsPending: true);

        Assert.NotNull(argument);
        Assert.Same(right, argument.Refinement);
        Assert.Null(RefinementClosings.Argument(pending, slot, interner, domainsPending: true));
        Assert.Null(RefinementClosings.Argument(other, slot, interner, domainsPending: true));

        pending.Modifiers = new MemberModifiers { IsReadonly = true };
        pending.FieldsList.Add(new Field("X", int32, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = pending });

        Assert.Same(argument, RefinementClosings.Argument(right, slot, interner));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStampableRefinementMustLieInsideTheDeclaredDomain(bool narrowedDomain)
    {
        var right = HandBuiltModel.Refined(point, "Right");
        IMistType domain = narrowedDomain ? right : point;
        var slot = new TypeParameter("P", 0, new Scope(null), null) { IsDependent = true, Domain = Alias("Domain", domain) };
        var left = HandBuiltModel.Refined(point, "Left");

        Assert.Null(RefinementAnalyzer.DomainFinding(slot, new RefinementArgument(point, right, domain)));
        Assert.Equal(narrowedDomain ? "MIST0280" : null,
            RefinementAnalyzer.DomainFinding(slot, new RefinementArgument(point, left, domain))?.Number.Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ForwardingMustProveTheRefinedStampableDomain(bool proven)
    {
        var right = HandBuiltModel.Refined(point, "Right");
        var target = new TypeParameter("P", 0, new Scope(null), null) { IsDependent = true, Domain = right };
        var source = new TypeParameter("Q", 0, new Scope(null), null) { IsDependent = true, Domain = proven ? right : point };

        Assert.Equal(proven ? null : "MIST0279", RefinementAnalyzer.DependentFinding(target, source)?.Number.Value);
    }

    private IMistType Refused(string shape)
    {
        var doubled = Struct("Real", isReadonly: true, ("V", Primitive("Double")));

        return shape switch
        {
            "a class" => HandBuiltModel.Class("Box"),
            "a mutable stampable struct" => Struct("Mut", isReadonly: false, ("X", int32)),
            "a readonly struct holding a reference" => Struct("Wrap", isReadonly: true, ("B", HandBuiltModel.Class("Box"))),
            "Single" or "Double" or "Decimal" => Primitive(shape),
            "an enum" => HandBuiltModel.Enum("Color", int32),
            "a newtype" => HandBuiltModel.Newtype("Meters", int32),
            "a newtype's clone of a readonly stampable struct" => Clone("Place", point),
            "a readonly struct holding a double" => doubled,
            "a readonly struct nesting a float" => Struct("Outer", isReadonly: true, ("A", int32), ("I", Struct("Inner", isReadonly: true, ("F", Primitive("Single"))))),
            "a readonly struct nesting a decimal through a mutable struct" => Struct("Purse", isReadonly: true, ("M", Struct("Coins", isReadonly: false, ("D", Primitive("Decimal"))))),
            "an alias of a readonly struct holding a double" => Alias("Measure", doubled),
            "a refinement of a readonly struct holding a double" => HandBuiltModel.Refined(doubled, "Positive"),
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, null),
        };
    }

    private RefinedType Range(string range)
    {
        var refine = new HandBuiltRefinements();
        var mode = HandBuiltModel.Enum("Mode", int32);
        mode.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        mode.MembersList.Add(new EnumMember("Active", false, HandBuiltModel.Literal(int32, 0)));
        mode.MembersList.Add(new EnumMember("Idle", true, HandBuiltModel.Literal(int32, 1)));

        return range switch
        {
            "a range with 0" => refine.Between(int32, 0L, 7L),
            "a range without 0" => refine.Refine(int32, ComparisonKind.GreaterThanOrEqual, 1L),
            "a range of an enum with its default" => Only(mode, "Idle"),
            "a range of an enum without its default" => Only(mode, "Active"),
            _ => throw new ArgumentOutOfRangeException(nameof(range), range, null),
        };
    }

    private static RefinedType Only(EnumType type, string name)
    {
        var member = type.MembersList.First(member => member.Name == name);
        var named = new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), type), name, type, member: new EnumMemberResult(member, type));
        return HandBuiltRefinements.RefinePattern(type, new ComparisonPattern(HandBuiltModel.Node(), type, ComparisonKind.Equal, named));
    }

    private static StructType Primitive(string name)
    {
        return new StructType(name, "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true, IsReadonly = true } };
    }

    private static StructType Struct(string name, bool isReadonly, params (string Name, IMistType Type)[] fields)
    {
        var type = new StructType(name, "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { IsReadonly = isReadonly } };

        foreach(var (fieldName, fieldType) in fields)
        {
            type.FieldsList.Add(new Field(fieldName, fieldType, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = isReadonly }) { DeclaringType = type });
        }

        return type;
    }

    private StructType Clone(string name, StructType source)
    {
        var clone = Struct(name, isReadonly: true, ("X", int32), ("Y", int32));
        clone.CloneSource = source;
        return clone;
    }

    private static TypeAlias Alias(string name, IMistType target)
    {
        return new TypeAlias(name, "Probe", new Scope(null), null, new TypeAliasDeclarationNode()) { AliasedType = target };
    }
}