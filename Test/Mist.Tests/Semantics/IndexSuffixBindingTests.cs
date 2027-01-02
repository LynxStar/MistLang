using System.Reflection;
using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class IndexSuffixBindingTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("absent", true)]
    [InlineData("empty", true)]
    [InlineData("tail", true)]
    [InlineData("longer", false)]
    [InlineData("prefix", false)]
    [InlineData("distinct closing", false)]
    [InlineData("distinct member", false)]
    public void ReceiverSlotsRequireTheSameDeclarationAndPathSuffix(string reading, bool accepted)
    {
        var type = HandBuiltModel.Class("Box");
        var head = new ConstructedType(type, [type]);
        var tail = new ConstructedType(type, [head]);
        var member = new Indexer(type, [], DeclarationFragments.Public);
        var other = reading == "distinct member" ? new Indexer(type, [], DeclarationFragments.Public) : member;
        IReadOnlyList<IConstructedType>? suffix = reading switch
        {
            "absent" => null,
            "empty" => [],
            "longer" => [head, head, tail],
            "prefix" => [head],
            "distinct closing" => [new ConstructedType(type, [head])],
            _ => [tail],
        };

        Assert.Equal(accepted, IndexSuffixBinding.Matches(member, [head, tail], other, suffix));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Int32")]
    [InlineData("Range")]
    public void FailedArrayElementSurvivesBothIndexAndSliceBinding(string argument)
    {
        var fragments = new BindingFragments();
        var integer = fragments.Built.Type("Int32");
        var array = new ConstructedType(fragments.Built.Type("Array<,>"), [ErrorType.Instance, new LiftedType(integer, 3)]);
        var receiver = fragments.Local("items", array, failed: true);
        var index = Assert.IsType<LocalReferenceExpression>(fragments.Local("key", fragments.Built.Type(argument)));
        var suffix = Assert.IsType<IndexSuffixPostfixSuffixNode>(Assert.Single(ParsedSyntax.Postfix("items[key]").Suffix));

        var error = Assert.IsType<ErrorExpression>(IndexBinder.Bind(suffix, receiver, fragments.Binding, fragments.Builder));

        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        Assert.Same(ErrorType.Instance, error.FailedStorageType);
        Assert.Collection(error.Children, child => Assert.Same(receiver, child),
            child => Assert.Same(index.Local, Assert.IsType<LocalReferenceExpression>(child).Local));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void UnsupportedCommasRetainOnlyTheReceiverAndPointAtTheFirstComma()
    {
        var fragments = new BindingFragments();
        var local = Assert.IsType<LocalReferenceExpression>(fragments.Local("item", fragments.Built.Type("Int32"))).Local;
        var syntax = ParsedSyntax.Postfix("item[missing, second, third]");
        var suffix = Assert.IsType<IndexSuffixPostfixSuffixNode>(Assert.Single(syntax.Suffix));

        var error = Assert.IsType<ErrorExpression>(fragments.Bind(syntax.Target, suffix));

        Assert.Same(suffix, error.Node);
        Assert.Same(local, Assert.IsType<LocalReferenceExpression>(Assert.Single(error.Children)).Local);
        var diagnostic = Assert.Single(fragments.Diagnostics.ToImmutableArray());
        Assert.Same(ParserDiagnostics.ParseIncomplete, diagnostic.Descriptor);
        var range = Assert.IsType<SourceRange>(diagnostic.Location);
        Assert.Equal(suffix.More[0].Comma.Span.Start, range.Offset);
        Assert.Equal(0, range.Length);
        var target = typeof(IndexSuffixBindingTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;
        Assert.Equal(target, typeof(IndexSuffixBinding).Assembly.GetName().Name);
    }
}