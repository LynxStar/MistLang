using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

// What an element access or a range reads is decided by the receiver's type: ranges-and-indices Requirements 8.3
// and 8.4, with the span slice's length from the stack-only-types Slice declaration. Asserted on the bound
// model, since the emitted receiver[arg] is lowered by Roslyn and a running program cannot say what Mist typed.
[Trait("Tier", "2")]
public sealed class IndexabilityBindingTests
{
    [Theory]
    [InlineData("Span<,>", false)]
    [InlineData("ReadOnlySpan<,>", false)]
    [InlineData("Span<,>", true)]
    [InlineData("ReadOnlySpan<,>", true)]
    public void ARangeIntoASizedSpanKeepsItsKindAndElement_ButNotItsLength(string kind, bool refined)
    {
        var f = new Fixture();
        var span = f.Built.Type(kind);
        f.Fragments.Register(span);
        var interner = f.Built.Interner;
        var sized = interner.GetOrCreateConstructedType(span, [f.String, new LiftedType(f.Int32, 5)]);
        var receiver = refined ? (IMistType)HandBuiltModel.Refined(sized, "NonEmpty") : sized;

        var sliced = Assert.IsType<IndexExpression>(f.Access(receiver, "window"));

        Assert.Empty(f.Errors());
        Assert.Same(interner.GetOrCreateConstructedType(span, [f.String, interner.GetOrCreateUnknownValue(f.Int32)]), sliced.Type);
    }

    [Theory]
    [InlineData("position", "Char")]
    [InlineData("window", "String")]
    public void ARefinedStringUsesTheBaseOperation(string argument, string result)
    {
        var f = new Fixture();
        var character = f.Built.Type("Char");
        f.String.IndexersList.Add(new Indexer(character, [new Parameter("index", f.Int32)], DeclarationFragments.Public with { IsIntrinsic = true })
        {
            DeclaringType = f.String,
            Getter = new PropertyAccessor { IsAuto = true },
        });
        var receiver = HandBuiltModel.Refined(f.String, "LongText");

        var read = Assert.IsType<IndexExpression>(f.Access(receiver, argument));

        Assert.Empty(f.Errors());
        Assert.Same(f.Built.Type(result), read.Type);
        Assert.Same(receiver, read.Receiver.Type);
        Assert.Null(read.Indexer);
    }

    [Theory]
    [InlineData("position", "MIST0354")]
    [InlineData("window", "MIST0353")]
    public void ARefinementOfANonIndexableTypeIsStillRefused(string argument, string diagnostic)
    {
        var f = new Fixture();

        var read = f.Access(HandBuiltModel.Refined(f.Type("Shape"), "RefinedShape"), argument);

        _ = Assert.IsType<ErrorExpression>(read);
        var error = Assert.Single(f.Errors());
        Assert.Equal(diagnostic, error.Number.Value);
        Assert.Contains("'RefinedShape'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ATwoArgumentGenericThatIsNotASpanSlicesThroughItsOwnSlice()
    {
        var f = new Fixture();
        f.Fragments.Register(f.Built.Type("Span<,>"));
        f.Fragments.Register(f.Built.Type("ReadOnlySpan<,>"));
        var pair = f.Type("Pair");
        pair.TypeParametersList.Add(new TypeParameter("A", 0, pair.Scope, pair));
        pair.TypeParametersList.Add(new TypeParameter("B", 1, pair.Scope, pair));
        var count = DeclareCount(pair, f.Int32);
        var indexer = BindingFragments.ProjectedSlice(pair, count, f.Built.Type("Range"), f.String, f.Int32);
        var constructed = f.Built.Interner.GetOrCreateConstructedType(pair, [f.String, f.Int32]);

        var sliced = Assert.IsType<IndexExpression>(f.Access(constructed, "window"));

        Assert.Empty(f.Errors());
        Assert.Same(f.String, sliced.Type);
        Assert.Same(indexer.ProjectedSlice, sliced.Slice);
    }

    [Fact]
    public void ACountOfARefinedIntStillCountsTheReceiver()
    {
        var f = new Fixture();
        var cuts = f.Type("Cuts");
        var count = DeclareCount(cuts, HandBuiltModel.Refined(f.Int32, "Natural"));
        var indexer = BindingFragments.ProjectedSlice(cuts, count, f.Built.Type("Range"), f.String, f.Int32);

        var sliced = Assert.IsType<IndexExpression>(f.Access(cuts, "window"));

        Assert.Empty(f.Errors());
        Assert.Same(f.String, sliced.Type);
        Assert.Same(indexer.ProjectedSlice, sliced.Slice);
    }

    [Fact]
    public void ARefinedReceiverSlicesThroughItsBasesCountAndSlice()
    {
        var f = new Fixture();
        var cuts = f.Type("Cuts");
        var count = DeclareCount(cuts, f.Int32);
        var indexer = BindingFragments.ProjectedSlice(cuts, count, f.Built.Type("Range"), f.String, f.Int32);

        var sliced = Assert.IsType<IndexExpression>(f.Access(HandBuiltModel.Refined(cuts, "NonEmpty"), "window"));

        Assert.Empty(f.Errors());
        Assert.Same(f.String, sliced.Type);
        Assert.Same(indexer.ProjectedSlice, sliced.Slice);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnElementReadThroughAConstructedTypeClosesTheIndexer(bool refined)
    {
        var f = new Fixture();
        var labelled = f.Type("Labelled");
        var element = new TypeParameter("E", 0, labelled.Scope, labelled);
        labelled.TypeParametersList.Add(element);
        var indexer = new Indexer(element, [new Parameter("at", f.Int32)], DeclarationFragments.Public)
        {
            DeclaringType = labelled,
            Getter = new PropertyAccessor { IsAuto = true },
        };
        labelled.IndexersList.Add(indexer);
        var parameter = new TypeParameter("T", 0, f.Fragments.Scope, null);
        var constructed = f.Built.Interner.GetOrCreateConstructedType(labelled, [f.String]);
        parameter.ConstraintsList.Add(new TypeConstraint(constructed));
        var receiver = refined ? (IMistType)HandBuiltModel.Refined(constructed, "NamedLabel") : parameter;

        var read = Assert.IsType<IndexExpression>(f.Access(receiver, "position"));

        Assert.Empty(f.Errors());
        Assert.Same(indexer, read.Indexer);
        Assert.Same(f.String, read.Type);
    }

    [Theory]
    [InlineData("position", "Int32")]
    [InlineData("narrow", "Byte")]
    public void AnIndexSelectsAmongEveryClosingOfOneParentAbstract(string argument, string expected)
    {
        var f = new Fixture();
        var parent = new DeclarationFragments().Abstract("IQ");
        var key = new TypeParameter("K", 0, parent.Scope, parent);
        parent.TypeParametersList.Add(key);
        var indexer = new Indexer(key, [new Parameter("at", key)], DeclarationFragments.Public)
        {
            DeclaringType = parent,
            Getter = new PropertyAccessor { IsAuto = true },
        };
        parent.IndexersList.Add(indexer);
        var both = new DeclarationFragments().Abstract("IR");
        var closings = new[] { f.Int32, f.Built.Type("Byte") }.Select(each => f.Built.Interner.GetOrCreateConstructedType(parent, [each])).ToList();
        both.BaseAbstractTypes.AddRange(closings);
        _ = f.Fragments.Local("narrow", f.Built.Type("Byte"));

        var read = Assert.IsType<IndexExpression>(f.Access(both, argument));

        Assert.Empty(f.Errors());
        Assert.Same(indexer, read.Indexer);
        Assert.Same(f.Built.Type(expected), read.Type);
        Assert.Same(closings.Single(closing => ReferenceEquals(closing.TypeArguments[0], read.Type)), Assert.Single(read.ReceiverPath));
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(1, true)]
    public void AParamsIndexerKeepsItsArraySlotAndEachConversionDestination(int count, bool whole)
    {
        var f = new Fixture();
        var bag = f.Type("Bag");
        var array = f.Built.Interner.GetOrCreateConstructedType(f.Built.Type("Array<,>"), [f.Int32, f.Built.Interner.GetOrCreateUnknownValue(f.Int32)]);
        var items = new Parameter("items", array) { IsFlattened = true };
        bag.IndexersList.Add(new Indexer(f.Int32, [items], DeclarationFragments.Public) { DeclaringType = bag, Getter = new() });
        _ = f.Fragments.Local("values", array);

        var read = Assert.IsType<IndexExpression>(f.Access(bag, whole ? "values" : "position", count));

        Assert.Empty(f.Errors());
        var form = read.Form!.Value;
        Assert.Equal(!whole, form.Expanded);
        Assert.Same(array, Assert.Single(read.ParameterTypes!));
        Assert.Same(count == 1 ? form.Arguments[0].ConversionTarget : null, read.ParameterType);
        Assert.Equal(count, read.Arguments.Count);
        Assert.Equal(count, form.Arguments.Count);
        Assert.All(form.Arguments, match =>
        {
            Assert.Same(items, match.Declared);
            Assert.Same(whole ? array : f.Int32, match.ConversionTarget);
        });
    }

    [Fact]
    public void AValuePackIndexKeepsBothArgumentsAndTheSingleTupleSlot()
    {
        var f = new Fixture();
        var bag = f.Type("Bag");
        var tuple = f.Built.Interner.GetOrCreateTupleType([f.Int32, f.Int32]);
        var items = new Parameter("items", tuple) { IsFlattened = true };
        bag.IndexersList.Add(new Indexer(f.Int32, [items], DeclarationFragments.Public) { DeclaringType = bag, Getter = new() });

        var read = Assert.IsType<IndexExpression>(f.Access(bag, "position", 2));

        Assert.Empty(f.Errors());
        Assert.True(read.Form!.Value.HasValuePack);
        Assert.Same(tuple, Assert.Single(read.ParameterTypes!));
        Assert.Equal(2, read.Arguments.Count);
    }

    [Fact]
    public void AParamsIndexerReachedAtTwoClosingsRetainsTheDeclarationAndTheWinningElement()
    {
        var f = new Fixture();
        var parent = new DeclarationFragments().Abstract("Table");
        var key = new TypeParameter("T", 0, parent.Scope, parent);
        parent.TypeParametersList.Add(key);
        var array = f.Built.Interner.GetOrCreateConstructedType(f.Built.Type("Array<,>"), [key, f.Built.Interner.GetOrCreateUnknownValue(f.Int32)]);
        var items = new Parameter("items", array) { IsFlattened = true };
        parent.IndexersList.Add(new Indexer(f.Int32, [items], DeclarationFragments.Public) { DeclaringType = parent, Getter = new() });
        var both = new DeclarationFragments().Abstract("Both");
        both.BaseAbstractTypes.Add(f.Built.Interner.GetOrCreateConstructedType(parent, [f.String]));
        var chosen = f.Built.Interner.GetOrCreateConstructedType(parent, [f.Int32]);
        both.BaseAbstractTypes.Add(chosen);

        var read = Assert.IsType<IndexExpression>(f.Access(both, "position"));

        Assert.Empty(f.Errors());
        var match = Assert.Single(read.Form!.Value.Arguments);
        Assert.Same(items, match.Declared);
        Assert.Same(f.Int32, match.ConversionTarget);
        Assert.Same(chosen, Assert.Single(read.ReceiverPath));
    }

    private static Property DeclareCount(MemberType owner, IMistType type)
    {
        var property = new Property("Count", type, DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Getter = new PropertyAccessor { IsAuto = true },
        };
        owner.PropertiesList.Add(property);
        return property;
    }

    private sealed class Fixture
    {
        public BindingFragments Fragments { get; } = new();

        public HandBuiltModel Built => Fragments.Built;

        public ClassType Int32 => Built.Type("Int32");

        public ClassType String => Built.Type("String");

        public Fixture()
        {
            var range = Built.Type("Range");
            Fragments.Register(range);
            _ = Fragments.Local("window", range);
            _ = Fragments.Local("position", Int32);
        }

        public ClassType Type(string name)
        {
            var type = HandBuiltModel.Class(name);
            Fragments.Register(type);
            return type;
        }

        public Expression Access(IMistType receiver, string argument, int count = 1)
        {
            _ = Fragments.Local("receiver", receiver);
            var index = BindingFragments.At<IndexSuffixPostfixSuffixNode>();
            index.Index = BindingFragments.Expression(BindingFragments.Identifier(argument));
            index.More = [.. Enumerable.Range(1, count - 1).Select(_ => new IndexArgumentNode
            {
                Expression = BindingFragments.Expression(BindingFragments.Identifier(argument)),
            })];
            return Fragments.Bind(BindingFragments.Identifier("receiver"), index);
        }

        public IEnumerable<Mist.Common.Diagnostics.Diagnostic> Errors()
        {
            return Fragments.Diagnostics.ToImmutableArray().Where(diagnostic => diagnostic.Severity == Mist.Common.Diagnostics.DiagnosticSeverity.Error);
        }
    }
}