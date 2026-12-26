using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class NestedEnumPatternBindingTests
{
    private readonly BindingFragments f = new();
    private readonly EnumType color;

    public NestedEnumPatternBindingTests()
    {
        var box = new ClassType("Box<>", "Probe", new Scope(null), null, null);
        _ = DeclarationFragments.Parameter(box, box.Scope, "T");
        color = new EnumType("Color", "Probe", box.Scope, box, null)
        {
            UnderlyingType = f.Built.Type("Int32"),
            Modifiers = DeclarationFragments.Public,
            Assembly = new MistAssembly("Probe", MistAssemblyKind.Self),
        };
        color.MembersList.Add(new("Red", false, null));
        box.NestedTypes.Add(color);
        f.Register(box);
    }

    [Fact]
    public void AMemberThroughAClosedGenericIsAConstantOfThatClosing()
    {
        var pattern = Assert.IsType<ComparisonPattern>(Bind("Red"));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var bound = Assert.IsType<MemberAccessExpression>(pattern.Bound);
        Assert.Equal("Red", bound.MemberName);
        var closing = Assert.IsType<ConstructedType>(bound.Type);
        Assert.Same(color, closing.Definition);
        Assert.Same(f.Built.Type("String"), Assert.Single(closing.Enclosing!.TypeArguments));
    }

    [Fact]
    public void ANameTheEnumDoesNotHaveIsReportedOnce()
    {
        Assert.True(Bind("Blue").IsFailed);

        var finding = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0298", finding.Number.Value);
        Assert.Contains("Color.Blue", finding.Message, StringComparison.Ordinal);
    }

    private Pattern Bind(string member)
    {
        var named = BindingFragments.At<NestedGenericSingleTypeRefSingleTypeRefNode>();
        named.Outer = BindingFragments.Name("Box");
        named.OuterArgs = BindingFragments.TypeArguments("String");
        named.Nested = new QualifiedIdentifierNode { IDENTIFIER = BindingFragments.Token("Color"), IDENTIFIERs = [BindingFragments.Token(member)] };
        var primary = BindingFragments.At<BareTypePatternPrimaryPatternNode>();
        primary.Type = new TypeReferenceNode { First = named };
        var syntax = new PatternNode
        {
            OrPattern = new OrPatternNode { Left = new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = primary } } },
        };

        return PatternBinder.Bind(syntax, UnknownType.Instance, f.Binding, f.Builder)!;
    }
}