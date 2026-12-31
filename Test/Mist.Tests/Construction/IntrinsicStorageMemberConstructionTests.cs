using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class IntrinsicStorageMemberConstructionTests
{
    private const int MemberColumn = 5;
    private const int AccessorColumn = 9;

    private const string NotIntrinsicType = "Member-level 'intrinsic' is only permitted inside a type that is itself declared 'intrinsic'. Type 'Holder' is not intrinsic.";
    private const string NotPublic = "The 'intrinsic' modifier requires the member to be declared 'public'.";
    private const string HasBody = "Intrinsic member 'Count' must not have a body; use ';' to mark it as backend-provided.";

    private readonly BindingFragments f = new();

    [Theory]
    [InlineData("field", "private")]
    [InlineData("field", "internal")]
    [InlineData("field", "unwritten")]
    [InlineData("block-property", "protected")]
    [InlineData("block-property", "unwritten")]
    public void ANonPublicIntrinsicMemberOfAnIntrinsicTypeIsRefused(string kind, string accessibility)
    {
        _ = Build(intrinsicHost: true, Member(kind, intrinsic: true, accessibility));

        var diagnostic = AssertRefusedOnce("MIST0329", MemberColumn);
        Assert.Equal(NotPublic, diagnostic.Message);
    }

    [Theory]
    [InlineData("field")]
    [InlineData("block-property")]
    public void APublicIntrinsicMemberOfAnOrdinaryTypeIsRefused(string kind)
    {
        _ = Build(intrinsicHost: false, Member(kind, intrinsic: true, "public"));

        var diagnostic = AssertRefusedOnce("MIST0328", MemberColumn);
        Assert.Equal(NotIntrinsicType, diagnostic.Message);
    }

    [Theory]
    [InlineData("field")]
    [InlineData("block-property")]
    public void ANonPublicIntrinsicMemberOfAnOrdinaryTypeIsRefusedForBoth(string kind)
    {
        _ = Build(intrinsicHost: false, Member(kind, intrinsic: true, "private"));

        AssertRefusals([("MIST0328", NotIntrinsicType), ("MIST0329", NotPublic)]);
    }

    [Fact]
    public void APublicIntrinsicExpressionPropertyOfAnIntrinsicTypeIsRefusedForItsBody()
    {
        var holder = Build(intrinsicHost: true, Member("expression-property", intrinsic: true, "public"));

        var diagnostic = AssertRefusedOnce("MIST0326", MemberColumn);
        Assert.Equal(HasBody, diagnostic.Message);
        Assert.True(Assert.Single(holder.PropertiesList).Modifiers.IsIntrinsic);
    }

    [Theory]
    [InlineData(true, "private", "MIST0329")]
    [InlineData(false, "public", "MIST0328")]
    [InlineData(false, "private", "MIST0328", "MIST0329")]
    public void AnIntrinsicExpressionPropertyIsRefusedForItsPlacementAndItsBody(bool intrinsicHost, string accessibility, params string[] placement)
    {
        _ = Build(intrinsicHost, Member("expression-property", intrinsic: true, accessibility));

        AssertRefusals([.. placement.Select(number => (number, number == "MIST0328" ? NotIntrinsicType : NotPublic)), ("MIST0326", HasBody)]);
    }

    [Theory]
    [InlineData("block-get")]
    [InlineData("expression-get")]
    [InlineData("block-set")]
    public void ABodyOnAnIntrinsicBlockPropertysAccessorIsRefusedAtTheAccessor(string accessor)
    {
        var property = BlockProperty("public intrinsic ", Accessor(accessor));

        _ = Build(intrinsicHost: true, property);

        var diagnostic = AssertRefusedOnce("MIST0326", AccessorColumn);
        Assert.Equal(HasBody, diagnostic.Message);
    }

    [Theory]
    [InlineData("field", true, true, "public")]
    [InlineData("block-property", true, true, "public")]
    [InlineData("field", false, false, "private")]
    [InlineData("block-property", true, false, "private")]
    [InlineData("expression-property", false, false, "private")]
    public void AnIntrinsicMemberDeclaredWhereTheRulesAllowAndAnOrdinaryMemberAreAdmitted(string kind, bool intrinsicHost, bool intrinsic, string accessibility)
    {
        var holder = Build(intrinsicHost, Member(kind, intrinsic, accessibility));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var modifiers = kind == "field" ? Assert.Single(holder.FieldsList).Modifiers : Assert.Single(holder.PropertiesList).Modifiers;
        Assert.Equal(intrinsic, modifiers.IsIntrinsic);
    }

    private Diagnostic AssertRefusedOnce(string number, int column)
    {
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal(number, diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(column, diagnostic.Position().Start.Column);
        return diagnostic;
    }

    private void AssertRefusals((string Number, string Message)[] expected)
    {
        var refusals = f.Diagnostics.ToImmutableArray();
        Assert.Equal(expected, refusals.Select(diagnostic => (diagnostic.Number.Value, diagnostic.Message)));
        Assert.All(refusals, diagnostic =>
        {
            Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
            Assert.Equal(MemberColumn, diagnostic.Position().Start.Column);
        });
    }

    private ClassType Build(bool intrinsicHost, string member)
    {
        var intrinsic = intrinsicHost ? "intrinsic " : "";
        var declaration = Assert.IsType<BodyTypeTypeDeclarationNode>(ParsedSyntax.Parse($$"""
            public {{intrinsic}}class Holder {
                {{member}}
            }
            """, MistParser.WithPositions.ParseTypeDeclaration));

        // A Standard host, so an intrinsic one is admitted and only the member's own rules report.
        var holder = new ClassType("Holder", "Probe", f.Types, null, declaration)
        {
            Assembly = new MistAssembly(MistAssembly.StandardName, MistAssemblyKind.Standard),
        };
        new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver).Build(holder);
        return holder;
    }

    private static string Member(string kind, bool intrinsic, string accessibility)
    {
        var access = accessibility == "unwritten" ? "" : $"{accessibility} ";
        var modifiers = intrinsic ? $"{access}intrinsic " : access;
        return kind switch
        {
            "field" => $"{modifiers}Int32 count;",
            "block-property" => BlockProperty(modifiers, "get;"),
            _ => $"{modifiers}Int32 Count => count;",
        };
    }

    private static string BlockProperty(string modifiers, string accessor)
    {
        return $$"""
            {{modifiers}}Int32 Count {
                    {{accessor}}
                }
            """;
    }

    private static string Accessor(string form)
    {
        return form switch
        {
            "block-get" => "get { }",
            "expression-get" => "get => count;",
            _ => "set { }",
        };
    }
}