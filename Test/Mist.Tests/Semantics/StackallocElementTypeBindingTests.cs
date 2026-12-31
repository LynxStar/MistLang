using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class StackallocElementTypeBindingTests
{
    private readonly BindingFragments f = new();

    public StackallocElementTypeBindingTests()
    {
        foreach(var name in new[] { "UInt64", "UInt16", "SByte", "Single", "Decimal", "Char" })
        {
            f.Register(f.Built.Type(name));
        }

        var span = f.Built.Type("Span<,>");
        span.TypeParametersList.Add(new TypeParameter("T", 0, span.Scope, span));
        span.TypeParametersList.Add(new TypeParameter("Length", 1, span.Scope, span) { IsDependent = true, Domain = f.Built.Type("Int32") });
        f.Register(span);
    }

    [Theory]
    [InlineData("int", "Int32")]
    [InlineData("uint", "UInt32")]
    [InlineData("long", "Int64")]
    [InlineData("ulong", "UInt64")]
    [InlineData("short", "Int16")]
    [InlineData("ushort", "UInt16")]
    [InlineData("byte", "Byte")]
    [InlineData("sbyte", "SByte")]
    [InlineData("float", "Single")]
    [InlineData("double", "Double")]
    [InlineData("decimal", "Decimal")]
    [InlineData("bool", "Boolean")]
    [InlineData("char", "Char")]
    [InlineData("string", "String")]
    public void APrimitiveKeywordElementIsTheStandardTypeItAliases(string keyword, string aliased)
    {
        var allocation = Allocate(keyword);

        Assert.Same(f.Built.Type(aliased), allocation.ElementType);
        Assert.Same(f.Built.Type(aliased), Assert.IsType<ConstructedType>(allocation.Type).TypeArguments[0]);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFunctionElementIsPureExactlyWhenWrittenPure(bool pure)
    {
        var spelling = pure ? "pure func<Int32, String>" : "func<Int32, String>";

        var function = Assert.IsAssignableFrom<IFunctionType>(Allocate(spelling).ElementType);

        Assert.Equal(pure, function.IsPure);
        Assert.Same(f.Built.Type("Int32"), Assert.Single(function.ParameterTypes));
        Assert.Same(f.Built.Type("String"), function.ReturnType);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void PureBeforeANamedElementThatIsNoFunctionTypeIsRefused()
    {
        var widget = HandBuiltModel.Class("Widget");
        f.Register(widget);
        Assert.Same(widget, Allocate("pure Widget").ElementType);

        Assert.Equal("MIST0322", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Fact]
    public void ATupleElementIsTheTupleOfItsParts()
    {
        var element = Allocate("(Int32, Boolean)").ElementType;

        Assert.Equal([f.Built.Type("Int32"), f.Built.Type("Boolean")], Assert.IsType<TupleType>(element).ElementTypes);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void AParenthesizedUnionElementIsTheUnionOfItsParts()
    {
        var element = Allocate("(Int32 | String)").ElementType;

        Assert.Equivalent(new[] { f.Built.Type("Int32"), f.Built.Type("String") }, Assert.IsType<UnionType>(element).Constituents);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private StackallocExpression Allocate(string element)
    {
        var node = ParsedSyntax.Postfix($"stackalloc {element}[2]").Target;

        return Assert.IsType<StackallocExpression>(ExpressionBinder.BindPrimary(node, f.Binding, f.Builder));
    }
}