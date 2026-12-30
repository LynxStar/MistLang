using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class IntrinsicIndexBindingTests
{
    [Theory]
    [InlineData("Int32", "i")]
    [InlineData("SByte", "i")]
    [InlineData("Byte", "i")]
    [InlineData("Int16", "i")]
    [InlineData("UInt16", "i")]
    [InlineData("Char", "i")]
    [InlineData("Color", "i")]
    [InlineData("Counter", "i")]
    [InlineData("Int32", "1")]
    [InlineData("Char", "'a'")]
    public void IntrinsicReadsAndWritesRecordTheParameterForTheWrittenIndex(string source, string index)
    {
        var f = new Fixture();
        var counter = HandBuiltModel.Class("Counter");
        var conversion = HandBuiltModel.Conversion(counter, counter, f.Integer);
        var input = source switch
        {
            "Color" => (IMistType)HandBuiltModel.Enum("Color", f.Fragments.Built.Type("Byte")),
            "Counter" => counter,
            _ => f.Fragments.Built.Type(source),
        };
        _ = f.Fragments.Local("i", input);
        foreach(var (receiver, expected) in f.Receivers)
        {
            var bound = Assert.IsType<IndexExpression>(f.Bind($"{receiver}[{index}]"));

            Assert.Null(bound.Indexer);
            Assert.Equal(expected, bound.ParameterType?.FullyQualifiedName);
            if(source == "Counter" && receiver == "word")
            {
                var converted = Assert.IsType<ImplicitConversionExpression>(bound.Index);
                Assert.Same(conversion, converted.Operator);
                Assert.Same(f.Integer, converted.Type);
            }
            else
            {
                Assert.Same(input, bound.Index.Type);
            }

            if(index == "i" && receiver is "array" or "span")
            {
                var write = Assert.IsType<AssignmentExpression>(f.Bind($"{receiver}[{index}] = 1"));
                var target = Assert.IsType<IndexExpression>(write.Target);
                Assert.Equal(expected, target.ParameterType?.FullyQualifiedName);
                Assert.Null(target.Indexer);
            }
        }
    }

    [Theory]
    [InlineData("unsized", "ArrayBounds")]
    [InlineData("readOnly", "SpanBounds")]
    public void IntrinsicReceiversWithoutAWritableLengthStillCarryTheirParameter(string receiver, string expected)
    {
        var f = new Fixture();
        var bound = Assert.IsType<IndexExpression>(f.Bind($"{receiver}[1]"));

        Assert.Equal(expected, bound.ParameterType?.FullyQualifiedName);
        Assert.Null(bound.Indexer);
    }

    [Theory]
    [InlineData("array[0..2]")]
    [InlineData("word[0..2]")]
    [InlineData("word[^1]")]
    public void ComputedPositionsUseNoAssignmentParameter(string syntax)
    {
        var f = new Fixture();
        var bound = Assert.IsType<IndexExpression>(f.Bind(syntax));

        Assert.Null(bound.ParameterType);
        Assert.Null(bound.Indexer);
        if(syntax.Contains("..", StringComparison.Ordinal))
        {
            _ = Assert.IsType<RangeExpression>(bound.Index);
        }
        else
        {
            Assert.Equal(UnaryOperatorKind.FromEnd, Assert.IsType<UnaryExpression>(bound.Index).OperatorKind);
        }
    }

    [Theory]
    [InlineData(""" "a\nb"[0..3].ToCharArray()[2] """, true)]
    [InlineData(""" word[window].ToCharArray()[2] """, true)]
    [InlineData(""" "a\'b".ToCharArray()[3] """, false)]
    public void StringSliceAndCharacterConversionRecordTheSourceOfLength(string syntax, bool slice)
    {
        var f = new Fixture();
        var bound = Assert.IsType<IndexExpression>(f.Bind(syntax));
        var call = Assert.IsType<InvocationExpression>(bound.Receiver);
        var accessed = Assert.IsType<MemberAccessExpression>(call.Receiver);
        var length = Assert.IsType<SequenceOperation.Length>(call.Sequence);

        Assert.Same(accessed.Receiver, length.Source);
        Assert.Same(call.Method, f.ToCharArray);
        Assert.Same(f.Character, bound.Type);
        Assert.Null(bound.Indexer);
        Assert.Equal("ArrayBounds", bound.ParameterType?.FullyQualifiedName);
        if(slice)
        {
            var window = Assert.IsType<IndexExpression>(length.Source);
            Assert.Null(window.Indexer);
            Assert.Null(window.ParameterType);
            Assert.Same(f.String, window.Type);
        }
    }

    [Theory]
    [InlineData(""" "a\nb" """, @"a\nb")]
    [InlineData(""" "a\'b" """, @"a\'b")]
    [InlineData(""" "a'b" """, "a'b")]
    public void TheLiteralKeepsItsWrittenEscapeBody(string syntax, string written)
    {
        var f = new Fixture();
        var bound = Assert.IsType<LiteralExpression>(f.Bind(syntax));

        Assert.Same(f.String, bound.Type);
        Assert.Equal(written, bound.Value);
    }

    internal sealed class Fixture
    {
        public BindingFragments Fragments { get; } = new();

        public ClassType Integer => Fragments.Built.Type("Int32");

        public ClassType Character => Fragments.Built.Type("Char");

        public ClassType String => Fragments.Built.Type("String");

        public Method ToCharArray { get; }

        public (string Name, string Parameter)[] Receivers { get; } =
        [
            ("array", "ArrayBounds"),
            ("unsized", "ArrayBounds"),
            ("span", "SpanBounds"),
            ("readOnly", "SpanBounds"),
            ("word", "Standard.Int32"),
        ];

        public Fixture()
        {
            Fragments.Register(Character);
            Fragments.Register(Fragments.Built.Type("Range"));
            String.Modifiers = String.Modifiers with { IsIntrinsic = true };
            _ = AddIndexer(String, Integer, Character);
            var array = Family("Array", "ArrayBounds");
            var span = Family("Span", "SpanBounds");
            var readOnly = Family("ReadOnlySpan", "SpanBounds");
            var unknown = Fragments.Built.Interner.GetOrCreateUnknownValue(Integer);
            var arrayOfChars = Fragments.Built.Interner.GetOrCreateConstructedType(array, [Character, unknown]);
            ToCharArray = new Method("ToCharArray", arrayOfChars, [], DeclarationFragments.Public with { IsIntrinsic = true })
            {
                DeclaringType = String,
                Scope = String.Scope,
            };
            String.MethodsList.Add(ToCharArray);
            _ = Fragments.Local("word", String);
            _ = Fragments.Local("window", Fragments.Built.Type("Range"));
            _ = Fragments.Local("array", Construct(array));
            _ = Fragments.Local("unsized", Fragments.Built.Interner.GetOrCreateConstructedType(array, [Integer, unknown]));
            _ = Fragments.Local("span", Construct(span));
            _ = Fragments.Local("readOnly", Construct(readOnly));
        }

        public Expression Bind(string source)
        {
            var bound = ExpressionBinder.BindExpression(ParsedSyntax.Expression(source), Fragments.Binding, Fragments.Builder);
            Assert.Empty(Fragments.Diagnostics.ToImmutableArray());
            return bound;
        }

        private ClassType Family(string name, string alias)
        {
            var owner = Fragments.Built.Type(name + "<,>");
            var element = new TypeParameter("Element", 0, owner.Scope, owner);
            var length = new TypeParameter("Length", 1, owner.Scope, owner) { IsDependent = true, Domain = Integer };
            owner.TypeParametersList.AddRange([element, length]);
            var f = new HandBuiltRefinements();
            var bounds = f.Refine(Integer, ComparisonKind.LessThan, new TypeReferenceExpression(HandBuiltModel.Node(), length), alias);
            _ = AddIndexer(owner, bounds, element);
            Fragments.Register(owner);
            return owner;
        }

        private ConstructedType Construct(ClassType owner)
        {
            return Fragments.Built.Interner.GetOrCreateConstructedType(owner, [Integer, new LiftedType(Integer, 3)]);
        }

        private static Indexer AddIndexer(ClassType owner, IMistType parameter, IMistType element)
        {
            var indexer = new Indexer(element, [new Parameter("at", parameter)], DeclarationFragments.Public with { IsIntrinsic = true })
            {
                DeclaringType = owner,
                Getter = new PropertyAccessor { IsAuto = true },
            };
            owner.IndexersList.Add(indexer);
            return indexer;
        }
    }
}