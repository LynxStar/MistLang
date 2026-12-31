using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class IntrinsicIndexBindingTests
{
    [Theory]
    [InlineData("Int32", "int i = 1;")]
    [InlineData("SByte", "sbyte i = 1;")]
    [InlineData("Byte", "byte i = 1;")]
    [InlineData("Int16", "short i = 1;")]
    [InlineData("UInt16", "ushort i = 1;")]
    [InlineData("Char", "char i = 'a';")]
    [InlineData("Color", "Color i = Color.Green;")]
    [InlineData("Counter", "var i = new Counter();")]
    [InlineData("Int32", null, "1")]
    [InlineData("Char", null, "'a'")]
    public void IntrinsicReadsAndWritesRecordTheParameterForTheWrittenIndex(string source, string? declaration, string index = "i")
    {
        var f = new Fixture(declareReceivers: false);
        f.RegisterSpanAlias("Span");
        f.RegisterSpanAlias("ReadOnlySpan");
        var declarations = f.BindBody("""
            int[3] array = [10, 20, 30];
            int[] unsized = [10, 20, 30];
            Span<int> span = stackalloc int[3];
            ReadOnlySpan<int> readOnlySpan = stackalloc int[3];
            string word = "abc";
            """);
        var receivers = declarations.Statements.Cast<LocalDeclarationStatement>().ToDictionary(local => local.Local.Name, StringComparer.Ordinal);
        foreach(var name in new[] { "array", "unsized" })
        {
            var array = Assert.IsType<ArrayLiteralExpression>(receivers[name].Initializer);
            Assert.True(array.IsTargetTyped);
            Assert.Same(f.Integer, array.ElementType);
            Assert.Equal(3, array.Elements.Count);
            for(var i = 0; i < array.Elements.Count; i++)
            {
                AssertLiteral(array.Elements[i], f.Integer, 10 * (i + 1));
            }

            Assert.Equal(3L, Assert.IsType<LiftedType>(Assert.IsType<ConstructedType>(array.Type).TypeArguments[1]).Value);
        }

        foreach(var name in new[] { "span", "readOnlySpan" })
        {
            var allocation = Assert.IsType<StackallocExpression>(receivers[name].Initializer);
            var storage = Assert.IsType<ConstructedType>(receivers[name].Local.Type);
            var known = Assert.IsType<ConstructedType>(allocation.Type);
            Assert.Same(storage.Definition, known.Definition);
            Assert.Equal(3L, Assert.IsType<LiftedType>(known.TypeArguments[1]).Value);
        }

        AssertLiteral(receivers["word"].Initializer, f.String, "abc");
        var enumDeclaration = ParsedSyntax.Parse("public enum Color : byte { Red, Green }", MistParser.WithPositions.ParseEnumDeclaration);
        var enumType = new EnumType("Color", "Probe", f.Fragments.Types, null, enumDeclaration);
        f.Fragments.Register(enumType);
        new EnumTypeBuilder(f.Fragments.Builder, f.Fragments.Builder.Resolver).Build(enumType);
        EnumMemberBinder.BindAll(enumType, f.Fragments.Builder);
        Assert.Same(f.Fragments.Built.Type("Byte"), enumType.UnderlyingType);
        var green = Assert.Single(enumType.MembersList, member => member.Name == "Green");
        AssertLiteral(green.Value, f.Fragments.Built.Type("Byte"), (byte)1);
        var (counter, conversion) = Counter(f);
        var input = source switch
        {
            "Color" => (IMistType)enumType,
            "Counter" => counter,
            _ => f.Fragments.Built.Type(source),
        };
        f.Fragments.Register(input);
        var local = declaration is null ? null : Assert.IsType<LocalDeclarationStatement>(Assert.Single(f.BindBody(declaration).Statements));
        if(local is not null)
        {
            Assert.Same(input, local.Local.Type);
            switch(source)
            {
                case "Color":
                    var member = Assert.IsType<MemberAccessExpression>(local.Initializer);
                    Assert.Same(green, Assert.IsType<EnumMemberResult>(member.Member).Member);
                    break;
                case "Counter":
                    var creation = Assert.IsType<NewExpression>(local.Initializer);
                    Assert.Same(counter, creation.Type);
                    Assert.Same(Assert.Single(counter.ConstructorsList), creation.Constructor);
                    break;
                case "Char":
                    AssertLiteral(local.Initializer, f.Character, 'a');
                    break;
                default:
                    AssertLiteral(local.Initializer, f.Integer, 1);
                    break;
            }
        }

        foreach(var (receiver, name, expected) in f.Receivers)
        {
            var read = Assert.IsType<LocalDeclarationStatement>(Assert.Single(f.BindBody($"var {name} = {receiver}[{index}];").Statements));
            var access = Assert.IsType<IndexExpression>(read.Initializer);
            assertAccess(access, receiver, expected);

            if(index == "i" && receiver is "array" or "span")
            {
                var write = Assert.IsType<AssignmentExpression>(f.Bind($"{receiver}[{index}] = {name}"));
                assertAccess(Assert.IsType<IndexExpression>(write.Target), receiver, expected);
                Assert.Same(read.Local, Assert.IsType<LocalReferenceExpression>(write.Value).Local);
            }
        }

        void assertAccess(IndexExpression access, string receiver, string parameter)
        {
            Assert.Null(access.Indexer);
            Assert.Equal(parameter, access.ParameterType?.FullyQualifiedName);
            Assert.Same(receiver == "word" ? f.Character : f.Integer, access.Type);
            var storage = Assert.IsType<LocalReferenceExpression>(access.Receiver);
            Assert.Same(receivers[receiver].Local, storage.Local);
            if(receiver == "word")
            {
                Assert.Same(f.String, storage.Type);
                Assert.Same(f.Integer, access.ParameterType);
            }
            else
            {
                var sequence = Assert.IsType<ConstructedType>(storage.Type);
                Assert.Same(f.Integer, sequence.TypeArguments[0]);
                IntrinsicIndexBounds.AssertClosedParameter(access, parameter, f.Integer);
                if(receiver == "array")
                {
                    var length = Assert.IsType<LiftedType>(sequence.TypeArguments[1]);
                    Assert.Same(f.Integer, length.Type);
                    Assert.Equal(3L, Assert.IsType<long>(length.Value));
                }
                else if(receiver == "unsized")
                {
                    Assert.Same(f.Integer, Assert.IsType<UnknownValueType>(sequence.TypeArguments[1]).Domain);
                }
                else
                {
                    Assert.Same(UnknownType.Instance, sequence.TypeArguments[1]);
                }
            }

            var written = access.Index;
            if(source == "Counter" && receiver == "word")
            {
                var converted = Assert.IsType<ImplicitConversionExpression>(written);
                Assert.Same(conversion, converted.Operator);
                Assert.Same(f.Integer, converted.Type);
                written = converted.Operand;
            }

            Assert.Same(input, written.Type);
            if(local is not null)
            {
                Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(written).Local);
            }
            else
            {
                AssertLiteral(written, input, index == "1" ? (object)1 : 'a');
            }
        }
    }

    [Fact]
    public void AConstructedIndexUsesTheDeclaredCounterConversion()
    {
        var f = new Fixture();
        var (counter, conversion) = Counter(f);
        var bound = Assert.IsType<LocalDeclarationStatement>(
            Assert.Single(f.BindBody("var e = word[new Counter()];").Statements));
        var index = Assert.IsType<IndexExpression>(bound.Initializer);
        var converted = Assert.IsType<ImplicitConversionExpression>(index.Index);

        Assert.Same(conversion, converted.Operator);
        Assert.Same(f.Integer, converted.Type);
        Assert.Same(f.Integer, index.ParameterType);
        var operand = Assert.IsType<NewExpression>(converted.Operand);
        Assert.Same(counter, operand.Type);
        Assert.Same(Assert.Single(counter.ConstructorsList), operand.Constructor);
        Assert.Null(index.Indexer);
    }

    [Fact]
    public void AnErasedArrayLengthStillCarriesTheArrayParameter()
    {
        var f = new Fixture();
        var bound = Assert.IsType<LocalDeclarationStatement>(Assert.Single(f.BindBody("var e = unsized[1];").Statements));
        var access = Assert.IsType<IndexExpression>(bound.Initializer);

        IntrinsicIndexBounds.AssertClosedParameter(access, "ArrayBounds", f.Integer);
        AssertLiteral(access.Index, f.Integer, 1);
        Assert.Null(access.Indexer);
    }

    [Theory]
    [InlineData("var e = array[0..2];", true, false)]
    [InlineData("var e = word[0..2];", true, true)]
    [InlineData("var e = word[^1];", false, true)]
    public void ComputedPositionsUseNoAssignmentParameter(string statement, bool range, bool text)
    {
        var f = new Fixture(declareReceivers: false);
        var source = f.BindBody(text ? """string word = "abc";""" : "int[3] array = [10, 20, 30];");
        var storage = Assert.IsType<LocalDeclarationStatement>(Assert.Single(source.Statements));
        var declaration = Assert.IsType<LocalDeclarationStatement>(Assert.Single(f.BindBody(statement).Statements));
        var bound = Assert.IsType<IndexExpression>(declaration.Initializer);

        Assert.Null(bound.ParameterType);
        Assert.Null(bound.Indexer);
        var receiver = Assert.IsType<LocalReferenceExpression>(bound.Receiver);
        Assert.Same(storage.Local, receiver.Local);
        if(range)
        {
            var slice = Assert.IsType<RangeExpression>(bound.Index);
            Assert.Same(f.Fragments.Built.Type("Range"), slice.Type);
            AssertLiteral(slice.Start, f.Integer, 0);
            AssertLiteral(slice.End, f.Integer, 2);
            if(text)
            {
                Assert.Same(f.String, receiver.Type);
                Assert.Same(f.String, bound.Type);
            }
            else
            {
                var sized = Assert.IsType<ConstructedType>(receiver.Type);
                var erased = Assert.IsType<ConstructedType>(bound.Type);
                Assert.Same(f.Fragments.Built.Type("Array<,>"), sized.Definition);
                Assert.Same(sized.Definition, erased.Definition);
                Assert.Collection(sized.TypeArguments, element => Assert.Same(f.Integer, element), length =>
                {
                    var value = Assert.IsType<LiftedType>(length);
                    Assert.Same(f.Integer, value.Type);
                    Assert.Equal(3L, value.Value);
                });
                Assert.Collection(erased.TypeArguments, element => Assert.Same(f.Integer, element),
                    length => Assert.Same(f.Integer, Assert.IsType<UnknownValueType>(length).Domain));
            }
        }
        else
        {
            var offset = Assert.IsType<UnaryExpression>(bound.Index);
            Assert.Same(f.String, receiver.Type);
            Assert.Same(f.Fragments.Built.Type("Index"), offset.Type);
            Assert.Equal(UnaryOperatorKind.FromEnd, offset.OperatorKind);
            AssertLiteral(offset.Operand, f.Integer, 1);
            Assert.Same(f.Character, bound.Type);
        }
    }

    private static (ClassType Counter, CastOperator Conversion) Counter(Fixture fixture)
    {
        var f = fixture.Fragments;
        var declaration = ParsedSyntax.Parse("""
            public class Counter
            {
                public Counter() { }

                public static implicit operator int(Counter c) { return 1; }
            }
            """, MistParser.WithPositions.ParseTypeDeclaration);
        var counter = new ClassType("Counter", "Probe", f.Types, null, declaration);
        f.Register(counter);
        new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver).Build(counter);
        var conversion = Assert.Single(counter.CastOperatorsList);
        Assert.True(conversion.IsImplicit);
        Assert.Same(counter, conversion.SourceParameter.Type);
        Assert.Same(fixture.Integer, conversion.TargetType);
        return (counter, conversion);
    }

    private static void AssertLiteral(Expression? expression, IMistType type, object value)
    {
        var literal = Assert.IsType<LiteralExpression>(expression);
        Assert.Same(type, literal.Type);
        Assert.Equal(value, literal.Value);
    }

    [Theory]
    [InlineData(""" "a\nb"[0..3].ToCharArray()[2] """, true)]
    [InlineData(""" word[window].ToCharArray()[2] """, true)]
    [InlineData(""" "a\'b".ToCharArray()[3] """, false)]
    public void StringSliceAndCharacterConversionRecordTheSourceOfLength(string syntax, bool slice)
    {
        var f = new Fixture();
        _ = f.Fragments.Local("window", f.Fragments.Built.Type("Range"));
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

        public (string Receiver, string Destination, string Parameter)[] Receivers { get; } =
        [
            ("array", "a", "ArrayBounds"),
            ("unsized", "u", "ArrayBounds"),
            ("span", "s", "SpanBounds"),
            ("readOnlySpan", "r", "SpanBounds"),
            ("word", "w", "Standard.Int32"),
        ];

        public Fixture(bool declaresArrayIndexer = true, bool declareReceivers = true)
        {
            Fragments.Register(Character);
            Fragments.Register(Fragments.Built.Type("Range"));
            String.Modifiers = String.Modifiers with { IsIntrinsic = true };
            _ = AddIndexer(String, Integer, Character);
            var lower = ParsedSyntax.Parse(IntrinsicIndexBounds.DomainDeclaration, MistParser.WithPositions.ParseTypeAliasDeclaration);
            var domain = new TypeAlias("ZeroOrPositiveInt", "Standard", Fragments.Types, null, lower);
            Fragments.Register(domain);
            new TypeAliasBuilder(Fragments.Builder, Fragments.Builder.Resolver).Build(domain);
            var array = Family("Array", "ArrayBounds", domain, declaresArrayIndexer);
            var span = Family("Span", "SpanBounds", domain);
            var readOnly = Family("ReadOnlySpan", "SpanBounds", domain);
            PredicateBinder.BindAll(Fragments.Built.Model, Fragments.Builder);
            var unknown = Fragments.Built.Interner.GetOrCreateUnknownValue(Integer);
            var arrayOfChars = Fragments.Built.Interner.GetOrCreateConstructedType(array, [Character, unknown]);
            ToCharArray = new Method("ToCharArray", arrayOfChars, [], DeclarationFragments.Public with { IsIntrinsic = true })
            {
                DeclaringType = String,
                Scope = String.Scope,
            };
            String.MethodsList.Add(ToCharArray);
            if(declareReceivers)
            {
                _ = Fragments.Local("word", String);
                _ = Fragments.Local("array", Construct(array));
                _ = Fragments.Local("unsized", Fragments.Built.Interner.GetOrCreateConstructedType(array, [Integer, unknown]));
                _ = Fragments.Local("span", Fragments.Built.Interner.GetOrCreateConstructedType(span, [Integer, unknown]));
                _ = Fragments.Local("readOnlySpan", Fragments.Built.Interner.GetOrCreateConstructedType(readOnly, [Integer, unknown]));
            }
        }

        public void RegisterSpanAlias(string name)
        {
            var text = $"public type {name}<T> = {name}<T, unknown>;";
            var declaration = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeAliasDeclaration);
            var scope = new FileScope(Fragments.Types, Fragments.Built.Model, Fragments.Diagnostics);
            var alias = new TypeAlias(name + "<>", "Probe", scope, null, declaration);
            var slot = DeclarationFragments.Parameter(alias, scope, "T");
            scope.DeclareTopLevelType(slot.Name, slot);
            Fragments.Register(alias);
            new TypeAliasBuilder(Fragments.Builder, Fragments.Builder.Resolver).Build(alias);
        }

        public Expression Bind(string source)
        {
            var bound = ExpressionBinder.BindExpression(ParsedSyntax.Expression(source), Fragments.Binding, Fragments.Builder);
            Assert.Empty(Fragments.Diagnostics.ToImmutableArray());
            return bound;
        }

        public Block BindBody(string statements)
        {
            var syntax = ParsedSyntax.Block("{ " + statements + " }");
            var bound = BodyBinder.BindStatementList(syntax, syntax.Statements, Fragments.Scope, Fragments.Binding, Fragments.Builder);
            Assert.Empty(Fragments.Diagnostics.ToImmutableArray());
            return bound;
        }

        private ConcreteType Family(string name, string alias, TypeAlias domain, bool declaresIndexer = true)
        {
            var owner = name == "Array" ? (ConcreteType)Fragments.Built.Type("Array<,>")
                : new StructType(name + "<,>", "Standard", null, null, null) { Modifiers = new MemberModifiers { IsIntrinsic = true, IsRef = true } };
            var element = new TypeParameter("Element", 0, owner.Scope, owner);
            var length = new TypeParameter("Length", 1, owner.Scope, owner) { IsDependent = true, Domain = domain };
            owner.TypeParametersList.AddRange([element, length]);
            if(declaresIndexer)
            {
                var syntax = ParsedSyntax.Parse($"public type {alias} = ZeroOrPositiveInt and < Length;",
                    MistParser.WithPositions.ParseTypeAliasDeclaration);
                var declaration = new TypeAlias(alias, "Standard", new TypeScope(Fragments.Types, owner), owner, syntax);
                owner.NestedTypes.Add(declaration);
                new TypeAliasBuilder(Fragments.Builder, Fragments.Builder.Resolver).Build(declaration);
                _ = AddIndexer(owner, Assert.IsType<RefinedType>(declaration.AliasedType), element);
            }

            Fragments.Register(owner);
            return owner;
        }

        private ConstructedType Construct(ConcreteType owner)
        {
            return Fragments.Built.Interner.GetOrCreateConstructedType(owner, [Integer, new LiftedType(Integer, 3)]);
        }

        private static Indexer AddIndexer(ConcreteType owner, IMistType parameter, IMistType element)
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