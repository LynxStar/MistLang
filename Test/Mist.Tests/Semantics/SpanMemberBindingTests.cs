using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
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
        var (parameter, body) = BindRead(f,
            $"public static int Read({kind}<int, 3> span) {{ var n = span.Length; return span[2]; }}");
        var closing = Assert.IsType<ConstructedType>(parameter.Type);
        Assert.Same(span, closing.Definition);
        Assert.Same(integer, closing.TypeArguments[0]);
        var three = Assert.IsType<LiftedType>(closing.TypeArguments[1]);
        Assert.Equal(3L, three.Value);

        var lengthLocal = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
        var lengthRead = Assert.IsType<MemberAccessExpression>(lengthLocal.Initializer);
        Assert.Same(length, Assert.IsType<TypeResult>(lengthRead.Member).Type);
        Assert.Same(parameter, Assert.IsType<LocalReferenceExpression>(lengthRead.Receiver).Local.Parameter);
        Assert.Same(length.Domain, lengthRead.Type);
        var returned = Assert.IsType<ReturnStatement>(body.Statements[1]);
        var read = Assert.IsType<IndexExpression>(returned.Value);
        Assert.Same(parameter, Assert.IsType<LocalReferenceExpression>(read.Receiver).Local.Parameter);

        Assert.Same(integer, read.Type);
        Assert.Null(read.Indexer);
        AssertInteger(read.Index, integer, 2);
        var closedBound = Assert.IsType<RefinedType>(read.ParameterType);
        Assert.Same(bounds, closedBound.Declaration);
        Assert.Same(three, closedBound.Closing[length]);
    }

    [Theory]
    [InlineData("Span")]
    [InlineData("ReadOnlySpan")]
    public void ASpanSliceRecordsItsMethodAndClosedParametersAndErasesItsLength(string kind)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var (span, element, length, bounds) = SpanDeclaration(f, kind);
        var aliasNode = ParsedSyntax.Parse($"public type {kind}<T> = {kind}<T, unknown>;", MistParser.WithPositions.ParseTypeAliasDeclaration);
        var alias = new TypeAlias(kind + "<>", "Standard", f.Types, null, aliasNode);
        TypeParameterPopulator.Populate(alias, alias.Scope, alias, aliasNode.TypeParams, f.Diagnostics, f.Builder.Domains);
        f.Register(alias);
        new TypeAliasBuilder(f.Builder, f.Builder.Resolver).Build(alias);
        var aliasType = Assert.IsType<ConstructedType>(alias.AliasedType);
        Assert.Same(span, aliasType.Definition);
        Assert.Same(Assert.Single(alias.TypeParametersList), aliasType.TypeArguments[0]);
        var erased = f.Built.Interner.GetOrCreateUnknownValue(length.Domain!);
        var result = f.Built.Interner.GetOrCreateConstructedType(span, [element, erased]);
        var slice = new Method("Slice", result, [new Parameter("start", bounds), new Parameter("length", integer)],
            DeclarationFragments.Public with { IsIntrinsic = true })
        {
            DeclaringType = span,
            Scope = span.Scope,
        };
        span.MethodsList.Add(slice);
        span.IndexersList.Add(new Indexer(element, [new Parameter("index", bounds)], slice.Modifiers)
        {
            DeclaringType = span,
            Getter = new PropertyAccessor { IsAuto = true },
        });

        var (parameter, body) = BindRead(f,
            $"public static int Read({kind}<int> span) {{ if(span.Length >= 2) {{ var slice = span.Slice(0, 2); return slice[1]; }} return 0; }}");
        var conditional = Assert.IsType<IfStatement>(body.Statements[0]);
        var guard = Assert.IsType<BinaryExpression>(conditional.Condition);
        Assert.Equal(BinaryOperatorKind.GreaterThanOrEqual, guard.OperatorKind);
        var lengthRead = Assert.IsType<MemberAccessExpression>(guard.Left);
        Assert.Same(length, Assert.IsType<TypeResult>(lengthRead.Member).Type);
        Assert.Same(parameter, Assert.IsType<LocalReferenceExpression>(lengthRead.Receiver).Local.Parameter);
        AssertInteger(guard.Right, integer, 2);
        var declaration = Assert.IsType<LocalDeclarationStatement>(conditional.ThenBranch.Statements[0]);
        var call = Assert.IsType<InvocationExpression>(declaration.Initializer);

        Assert.Same(slice, call.Method);
        var receiver = Assert.IsType<MemberAccessExpression>(call.Receiver);
        Assert.Same(parameter, Assert.IsType<LocalReferenceExpression>(receiver.Receiver).Local.Parameter);
        Assert.Collection(call.Arguments, start => AssertInteger(start, integer, 0), count => AssertInteger(count, integer, 2));
        Assert.NotNull(call.ParameterTypes);
        Assert.Collection(call.ParameterTypes, start =>
        {
            var closedBound = Assert.IsType<RefinedType>(start);
            Assert.Same(bounds, closedBound.Declaration);
            Assert.Same(erased, closedBound.Closing[length]);
        }, count => Assert.Same(integer, count));
        var closedResult = Assert.IsType<ConstructedType>(call.Type);
        Assert.Same(span, closedResult.Definition);
        Assert.Collection(closedResult.TypeArguments, type => Assert.Same(integer, type), size => Assert.Same(erased, size));
        var returned = Assert.IsType<ReturnStatement>(conditional.ThenBranch.Statements[1]);
        var indexed = Assert.IsType<IndexExpression>(returned.Value);
        Assert.Same(declaration.Local, Assert.IsType<LocalReferenceExpression>(indexed.Receiver).Local);
        Assert.Null(indexed.Indexer);
        var indexBound = Assert.IsType<RefinedType>(indexed.ParameterType);
        Assert.Same(bounds, indexBound.Declaration);
        Assert.Same(erased, indexBound.Closing[length]);
        AssertInteger(indexed.Index, integer, 1);
        AssertInteger(Assert.IsType<ReturnStatement>(body.Statements[1]).Value, integer, 0);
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

    private static (Parameter Parameter, Block Body) BindRead(BindingFragments f, string declaration)
    {
        var reader = f.BuildClass("Reader", $"public class Reader {{ {declaration} }}");
        var method = Assert.Single(reader.MethodsList);
        BodyBinder.BindDelegate(method, f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return (Assert.Single(method.ParametersList), Assert.IsType<Block>(method.Body));
    }

    private static void AssertInteger(Expression? expression, IMistType integer, int expected)
    {
        var literal = Assert.IsType<LiteralExpression>(expression);
        Assert.Same(integer, literal.Type);
        Assert.Equal(expected, Assert.IsType<int>(literal.Value));
    }
}