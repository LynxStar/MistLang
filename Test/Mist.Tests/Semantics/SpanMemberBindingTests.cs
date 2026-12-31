using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class SpanMemberBindingTests
{
    [Theory]
    [InlineData("Span")]
    [InlineData("ReadOnlySpan")]
    public void ASizedSpanElementReadRecordsTheClosedIndexParameter(string kind)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var (span, element, length, bounds) = SpanDeclaration(f, kind);
        span.IndexersList.Add(new Indexer(element, [new Parameter("index", bounds)], DeclarationFragments.Public with { IsIntrinsic = true })
        {
            DeclaringType = span,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = kind == "Span" ? new PropertyAccessor { IsAuto = true } : null,
        });
        var three = f.Built.Interner.LiftLiteral(integer, 3L);
        _ = f.Local("span", f.Built.Interner.GetOrCreateConstructedType(span, [integer, three]));

        var read = Assert.IsType<IndexExpression>(Bind(f, "span[2]"));

        Assert.Same(integer, read.Type);
        Assert.Null(read.Indexer);
        Assert.Equal(2, Assert.IsType<int>(Assert.IsType<LiteralExpression>(read.Index).Value));
        var parameter = Assert.IsType<RefinedType>(read.ParameterType);
        Assert.Same(bounds, parameter.Declaration);
        Assert.Same(three, parameter.Closing[length]);
    }

    [Theory]
    [InlineData("Span")]
    [InlineData("ReadOnlySpan")]
    public void ASpanSliceRecordsItsMethodAndClosedParametersAndErasesItsLength(string kind)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var (span, element, length, bounds) = SpanDeclaration(f, kind);
        var erased = f.Built.Interner.GetOrCreateUnknownValue(length.Domain!);
        var result = f.Built.Interner.GetOrCreateConstructedType(span, [element, erased]);
        var slice = new Method("Slice", result, [new Parameter("start", bounds), new Parameter("length", integer)],
            DeclarationFragments.Public with { IsIntrinsic = true })
        {
            DeclaringType = span,
            Scope = span.Scope,
        };
        span.MethodsList.Add(slice);
        _ = f.Local("span", f.Built.Interner.GetOrCreateConstructedType(span, [integer, erased]));

        var call = Assert.IsType<InvocationExpression>(Bind(f, "span.Slice(0, 2)"));

        Assert.Same(slice, call.Method);
        Assert.Collection(call.Arguments, start => assertInteger(start, 0), count => assertInteger(count, 2));
        Assert.NotNull(call.ParameterTypes);
        Assert.Collection(call.ParameterTypes, start =>
        {
            var parameter = Assert.IsType<RefinedType>(start);
            Assert.Same(bounds, parameter.Declaration);
            Assert.Same(erased, parameter.Closing[length]);
        }, count => Assert.Same(integer, count));
        var closedResult = Assert.IsType<ConstructedType>(call.Type);
        Assert.Same(span, closedResult.Definition);
        Assert.Collection(closedResult.TypeArguments, type => Assert.Same(integer, type), size => Assert.Same(erased, size));

        void assertInteger(Expression argument, int expected)
        {
            var literal = Assert.IsType<LiteralExpression>(argument);
            Assert.Same(integer, literal.Type);
            Assert.Equal(expected, Assert.IsType<int>(literal.Value));
        }
    }

    private static (StructType Span, TypeParameter Element, TypeParameter Length, RefinedType Bounds) SpanDeclaration(BindingFragments f, string kind)
    {
        var integer = f.Built.Type("Int32");
        var span = new StructType(kind + "<,>", "Standard", f.Types, null, null)
        {
            Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsRef = true },
        };
        var domain = HandBuiltRefinements.RefinePattern(integer, new ComparisonPattern(HandBuiltModel.Node(), integer,
            ComparisonKind.GreaterThanOrEqual, HandBuiltModel.Literal(integer, 0L)), "ZeroOrPositiveInt");
        var element = new TypeParameter("T", 0, span.Scope, span);
        var length = new TypeParameter("Length", 1, span.Scope, span) { IsDependent = true, Domain = domain };
        span.TypeParametersList.AddRange([element, length]);
        f.Register(span);
        var bounds = HandBuiltRefinements.RefinePattern(domain, new ComparisonPattern(HandBuiltModel.Node(), domain,
            ComparisonKind.LessThan, new TypeReferenceExpression(HandBuiltModel.Node(), length)), "SpanBounds");
        return (span, element, length, bounds);
    }

    private static Expression Bind(BindingFragments f, string text)
    {
        var bound = ExpressionBinder.BindExpression(ParsedSyntax.Expression(text), f.Binding, f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return bound;
    }
}