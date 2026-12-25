using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class DefaultedStampabilityTests
{
    private readonly HandBuiltRefinements refine = new();

    private readonly StructType number = new("Int32", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true } };

    [Theory]
    [InlineData("marked enum", null)]
    [InlineData("range with 0", null)]
    [InlineData("range of an enum with its default", null)]
    [InlineData("newtype of a number", null)]
    [InlineData("unmarked enum", "it is an enum with no 'default' member")]
    [InlineData(".NET enum", "it is a .NET enum, and .NET marks no default member")]
    [InlineData("range without 0", "it is a refinement, and the default of 'int' is not one of its values")]
    [InlineData("range of an enum without its default", "it is a refinement, and the default of 'Mode' is not one of its values")]
    [InlineData("range of an unmarked enum", "it is an enum with no 'default' member")]
    [InlineData("newtype of a class", "it is a reference type")]
    [InlineData("newtype of a range without 0", "it is a refinement, and the default of 'int' is not one of its values")]
    public void ATypeWithADefaultAmongItsValuesIsStampable(string shape, string? refusal)
    {
        Assert.Equal(refusal, Stampability.WhyNotStampable(Shaped(shape)));
    }

    [Theory]
    [InlineData("marked enum", false)]
    [InlineData("range with 0", true)]
    [InlineData("newtype of a number", true)]
    [InlineData("unmarked enum", false)]
    [InlineData(".NET enum", false)]
    public void TheDeclaredDefaultOnlySkipsInitializationWhenItsBitsAreZero(string shape, bool holds)
    {
        Assert.Equal(holds, DeclaredZero.Holds(Shaped(shape)));
    }

    private IMistType Shaped(string shape)
    {
        return shape switch
        {
            "marked enum" => Mode(marked: true),
            "unmarked enum" => Mode(marked: false),
            ".NET enum" => Mode(marked: false, MistAssemblyKind.Ambient),
            "range with 0" => refine.Refine(number, ComparisonKind.GreaterThanOrEqual, 0L),
            "range without 0" => refine.Refine(number, ComparisonKind.GreaterThan, 0L),
            "range of an enum with its default" => Range(Mode(marked: true), "Active"),
            "range of an enum without its default" => Range(Mode(marked: true), "Idle"),
            "range of an unmarked enum" => Range(Mode(marked: false), "Active"),
            "newtype of a number" => HandBuiltModel.Newtype("Port", number),
            "newtype of a class" => HandBuiltModel.Newtype("Tag", HandBuiltModel.Class("Cat")),
            _ => HandBuiltModel.Newtype("Port", refine.Refine(number, ComparisonKind.GreaterThan, 0L)),
        };
    }

    private static RefinedType Range(EnumType type, string excluded)
    {
        var member = type.MembersList.First(member => member.Name == excluded);
        var named = new MemberAccessExpression(
            HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), type), excluded, type, member: new EnumMemberResult(member, type));
        return HandBuiltRefinements.RefinePattern(type,
            new NegatedPattern(HandBuiltModel.Node(), type, new ComparisonPattern(HandBuiltModel.Node(), type, ComparisonKind.Equal, named)));
    }

    private EnumType Mode(bool marked, MistAssemblyKind kind = MistAssemblyKind.Self)
    {
        var type = HandBuiltModel.Enum("Mode", number);
        type.Assembly = new MistAssembly("Probe", kind);
        type.MembersList.Add(new EnumMember("Active", false, HandBuiltModel.Literal(number, 0)));
        type.MembersList.Add(new EnumMember("Idle", marked, HandBuiltModel.Literal(number, 1)));
        return type;
    }
}