using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

// A position C# counts back from the receiver's count, for ^ or a list pattern's elements, is read only through
// an indexer that takes an int or an Index. Selection alone cannot say so: it hands back a lone candidate
// without asking whether the argument fits, and Roslyn then refuses the emitted access.
[Trait("Tier", "2")]
public sealed class CountedPositionBindingTests
{
    [Theory]
    [InlineData("String")]
    [InlineData("Range")]
    public void AFromEndIndexIntoAnIndexerThatTakesNoPositionIsLeftToTheParameterCheck(string parameter)
    {
        var f = new BindingFragments();
        var shelf = Shelf(f, f.Built.Type(parameter));

        var read = Assert.IsType<IndexExpression>(FromEnd(f, shelf));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Null(read.FromEnd);
        Assert.Same(f.Built.Type(parameter), read.ParameterType);
    }

    [Fact]
    public void AFromEndIndexIntoARefinedIntIndexerIsStillCounted()
    {
        var f = new BindingFragments();
        var shelf = Shelf(f, HandBuiltModel.Refined(f.Built.Type("Int32")));

        var read = Assert.IsType<IndexExpression>(FromEnd(f, shelf));

        Assert.NotNull(read.FromEnd);
        Assert.Null(read.ParameterType);
    }

    [Fact]
    public void MissingCountOnAnAbstractCallResultDefersTheReceiverDiagnostic()
    {
        var f = new BindingFragments();
        var shelf = Shelf(f, f.Built.Type("Int32"), countable: false);
        var owner = new AbstractType("IReader", "Probe", new Scope(null), null, null);
        var read = new Method("Read", shelf, [], default) { DeclaringType = owner };
        var node = HandBuiltModel.Node(10);
        var group = new MethodGroupExpression(node, HandBuiltModel.Literal(owner), read.Name, [read], null);
        var call = new InvocationExpression(node, group, [], shelf, read, []);
        _ = f.Local("last", f.Built.Type("Index"));
        var index = Assert.IsType<IndexSuffixPostfixSuffixNode>(ParsedSyntax.Parse("[last]", MistParser.WithPositions.ParsePostfixSuffix));

        var error = Assert.IsType<ErrorExpression>(IndexBinder.Bind(index, call, f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0355", error.DeferredDiagnostic?.Number.Value);
        Assert.Collection(error.Children, receiver => Assert.Same(call, receiver),
            position => Assert.Equal("last", Assert.IsType<LocalReferenceExpression>(position).Local.Name));
        Assert.Same(call, Assert.Single(error.FallbackInputs));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFromEndIndexRecordsTheCountGetterAccessibleThroughItsReceiverType(bool derivedReceiver)
    {
        var f = new BindingFragments();
        var shelf = Shelf(f, f.Built.Type("Int32"));
        var owner = HandBuiltModel.Class("DerivedShelf", shelf);
        var length = new Property("Length", f.Built.Type("Int32"), DeclarationFragments.Public with { Accessibility = Accessibility.Protected })
        {
            DeclaringType = shelf,
            Getter = new PropertyAccessor { IsAuto = true },
        };
        shelf.PropertiesList.Add(length);
        var receiver = f.Local("shelf", derivedReceiver ? owner : shelf);
        _ = f.Local("last", f.Built.Type("Index"));
        var node = Assert.IsType<IndexSuffixPostfixSuffixNode>(ParsedSyntax.Parse("[last]", MistParser.WithPositions.ParsePostfixSuffix));
        var binding = new BindingContext(new BodyScope(new TypeScope(f.Scope, owner)), null);

        var bound = Assert.IsType<IndexExpression>(IndexBinder.Bind(node, receiver, binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(derivedReceiver ? length : shelf.PropertiesList[0], bound.FromEnd?.Count);
    }

    [Theory]
    [InlineData("String", false)]
    [InlineData("Range", false)]
    [InlineData("Index", true)]
    [InlineData("Refined", true)]
    public void AListPatternReadsItsElementsOnlyThroughAnIndexerThatTakesAPosition(string parameter, bool admitted)
    {
        var f = new BindingFragments();
        IMistType slot = parameter == "Refined" ? HandBuiltModel.Refined(f.Built.Type("Int32")) : f.Built.Type(parameter);
        var shelf = Shelf(f, slot);
        var syntax = ParsedSyntax.Parse("[var first, ..]", MistParser.WithPositions.ParsePattern);

        var bound = Assert.IsType<ListPattern>(PatternBinder.Bind(syntax, shelf, f.Binding, f.Builder));

        Assert.Equal(admitted, !bound.IsFailed);
        Assert.Equal(admitted ? [] : ["MIST0356"], f.Diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Number.Value));
    }

    private static ClassType Shelf(BindingFragments f, IMistType parameter, bool countable = true)
    {
        var shelf = HandBuiltModel.Class("Shelf");
        f.Register(shelf);
        f.Register(f.Built.Type("Range"));
        if(countable)
        {
            shelf.PropertiesList.Add(new Property("Count", f.Built.Type("Int32"), DeclarationFragments.Public)
            {
                DeclaringType = shelf,
                Getter = new PropertyAccessor { IsAuto = true },
            });
        }

        shelf.IndexersList.Add(new Indexer(f.Built.Type("String"), [new Parameter("at", parameter)], DeclarationFragments.Public)
        {
            DeclaringType = shelf,
            Getter = new PropertyAccessor { IsAuto = true },
        });
        return shelf;
    }

    private static Expression FromEnd(BindingFragments f, ClassType shelf)
    {
        _ = f.Local("shelf", shelf);
        _ = f.Local("last", f.Built.Type("Index"));
        return f.BindPostfix("shelf[last]", f.Binding);
    }
}