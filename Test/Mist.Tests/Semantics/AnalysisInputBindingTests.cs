using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class AnalysisInputBindingTests
{
    [Theory]
    [InlineData("animal is Dog d", "Animal", "Dog", "d")]
    [InlineData("dog is Animal a", "Dog", "Animal", "a")]
    [InlineData("dog is Dog same", "Dog", "Dog", "same")]
    [InlineData("shape is Dog d", "IShape", "Dog", "d")]
    [InlineData("dog is IShape sh", "Dog", "IShape", "sh")]
    [InlineData("any is Dog d", "unknown", "Dog", "d")]
    [InlineData("any is int i", "unknown", "Int32", "i")]
    [InlineData("n is AdultAge age", "Int32", "AdultAge", "age")]
    [InlineData("mixed is string s", "mixed", "String", "s")]
    [InlineData("n is string s", "Int32", "String", "s")]
    public void ATypePatternPreservesItsWrittenTypeAndBinding(string text, string held, string tested, string name)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var @string = f.Built.Type("String");
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        var shape = new AbstractType("IShape", "Probe", new Scope(null), null, null);
        var adult = HandBuiltModel.Refined(integer, "AdultAge");
        adult.Predicate = new ComparisonPattern(HandBuiltModel.Node(), integer, ComparisonKind.GreaterThanOrEqual,
            HandBuiltModel.Literal(integer, 18L));
        var aliasSyntax = ParsedSyntax.Parse("type AdultAge = int >= 18;", MistParser.WithPositions.ParseTypeAliasDeclaration);
        var alias = new TypeAlias("AdultAge", "Probe", f.Types, null, aliasSyntax) { AliasedType = adult };
        var mixed = f.Built.Interner.GetOrCreateUnionType([integer, @string]);
        f.Register(animal);
        f.Register(dog);
        f.Register(shape);
        f.Register(alias);
        var types = new Dictionary<string, IMistType>(StringComparer.Ordinal)
        {
            ["Animal"] = animal,
            ["Dog"] = dog,
            ["IShape"] = shape,
            ["AdultAge"] = adult,
            ["Int32"] = integer,
            ["String"] = @string,
            ["unknown"] = UnknownType.Instance,
            ["mixed"] = mixed,
        };
        _ = f.Local(text[..text.IndexOf(' ')], types[held]);

        var bound = Assert.IsType<IsPatternExpression>(Bind(f, text));
        Assert.Same(types[held], bound.Scrutinee.Type);
        var pattern = Assert.IsType<TypeTestPattern>(bound.Pattern);
        Assert.Same(types[tested], pattern.NarrowedType);
        Assert.Equal(name, pattern.Binding?.Name);
        Assert.Same(types[tested], pattern.Binding?.Type);
        if(tested == "AdultAge")
        {
            var refinement = Assert.IsType<ComparisonPattern>(pattern.Refinement);
            Assert.Equal(ComparisonKind.GreaterThanOrEqual, refinement.Kind);
            Assert.Equal(18L, Assert.IsType<long>(Assert.IsType<LiteralExpression>(refinement.Bound).Value));
        }
        else
        {
            Assert.Null(pattern.Refinement);
        }

        Assert.Same(held == "mixed" ? types[tested] : null, pattern.Constituent);
    }

    [Theory]
    [InlineData("l is > 3", "Int64", "GreaterThan")]
    [InlineData("n is 3", "Int32", "Equal")]
    [InlineData("l is 3", "Int64", "Equal")]
    [InlineData("mixed is 3", "mixed", "Equal")]
    public void AComparisonPatternRetainsItsOriginalConstant(string text, string held, string kind)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var input = held == "mixed" ? f.Built.Interner.GetOrCreateUnionType([integer, f.Built.Type("String")]) : f.Built.Type(held);
        _ = f.Local(text[..text.IndexOf(' ')], input);

        var bound = Assert.IsType<IsPatternExpression>(Bind(f, text));
        Assert.Same(input, bound.Scrutinee.Type);
        var pattern = Assert.IsType<ComparisonPattern>(bound.Pattern);
        Assert.Equal(Enum.Parse<ComparisonKind>(kind), pattern.Kind);
        var literal = Assert.IsType<LiteralExpression>(pattern.Bound);
        Assert.Same(integer, literal.Type);
        Assert.Equal(3, Assert.IsType<int>(literal.Value));
    }

    [Theory]
    [InlineData("nothing is string s", false)]
    [InlineData("n is < nothing", true)]
    public void APatternRetainsItsUnresolvedInputAtTheWrittenPosition(string text, bool boundFailed)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        _ = f.Local("n", integer);

        var bound = Assert.IsType<IsPatternExpression>(ExpressionBinder.BindExpression(
            ParsedSyntax.Expression(text), f.Binding, f.Builder));

        Assert.Equal("MIST0296", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
        if(boundFailed)
        {
            Assert.Same(integer, bound.Scrutinee.Type);
            var comparison = Assert.IsType<ComparisonPattern>(bound.Pattern);
            Assert.Equal(ComparisonKind.LessThan, comparison.Kind);
            Assert.Same(ErrorType.Instance, comparison.Bound.Type);
        }
        else
        {
            Assert.Same(ErrorType.Instance, bound.Scrutinee.Type);
        }
    }

    [Theory]
    [InlineData("animal switch { Dog d => 1, Cat c => 2, _ => 3 }", "Animal", "Dog", "Cat")]
    [InlineData("animal switch { Dog d => 1, Animal x => 2 }", "Animal", "Dog", "Animal")]
    [InlineData("n switch { 1 => 1, 2 => 2, _ => 3 }", "Int32", "1", "2")]
    [InlineData("animal switch { Dog d when n > 1 => 1, Dog e => 2, _ => 3 }", "Animal", "Dog", "Dog")]
    [InlineData("mixed switch { int i => 1, string s => 2 }", "mixed", "Int32", "String")]
    [InlineData("animal switch { Animal x => 1, Dog d => 2 }", "Animal", "Animal", "Dog")]
    public void SwitchArmsPreserveTheirOrderAndGuard(string text, string held, string first, string second)
    {
        var f = new BindingFragments();
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        var cat = HandBuiltModel.Class("Cat", animal);
        f.Register(animal);
        f.Register(dog);
        f.Register(cat);
        var integer = f.Built.Type("Int32");
        var @string = f.Built.Type("String");
        var mixed = f.Built.Interner.GetOrCreateUnionType([integer, @string]);
        var types = new Dictionary<string, IMistType>(StringComparer.Ordinal)
        {
            ["Animal"] = animal,
            ["Dog"] = dog,
            ["Cat"] = cat,
            ["Int32"] = integer,
            ["String"] = @string,
            ["mixed"] = mixed,
        };
        _ = f.Local("animal", animal);
        _ = f.Local("mixed", mixed);
        var n = Assert.IsType<LocalReferenceExpression>(f.Local("n", integer));

        var selection = Assert.IsType<SwitchExpression>(Bind(f, text));
        Assert.Same(types[held], selection.Scrutinee.Type);
        Assert.Equal(text.Contains("_ =>", StringComparison.Ordinal) ? 3 : 2, selection.Arms.Count);
        checkArm(selection.Arms[0].Pattern, first);
        checkArm(selection.Arms[1].Pattern, second);
        Assert.Null(selection.Arms[1].Guard);
        if(selection.Arms.Count == 3)
        {
            _ = Assert.IsType<CatchAllPattern>(selection.Arms[2].Pattern);
        }

        if(text.Contains("when", StringComparison.Ordinal))
        {
            var guard = Assert.IsType<BinaryExpression>(selection.Arms[0].Guard);
            Assert.Equal(BinaryOperatorKind.GreaterThan, guard.OperatorKind);
            Assert.Same(n.Local, Assert.IsType<LocalReferenceExpression>(guard.Left).Local);
            Assert.Equal(1, Assert.IsType<int>(Assert.IsType<LiteralExpression>(guard.Right).Value));
        }
        else
        {
            Assert.Null(selection.Arms[0].Guard);
        }

        void checkArm(Pattern pattern, string expected)
        {
            if(types.TryGetValue(expected, out var type))
            {
                Assert.Same(type, Assert.IsType<TypeTestPattern>(pattern).NarrowedType);
            }
            else
            {
                var comparison = Assert.IsType<ComparisonPattern>(pattern);
                Assert.Equal(ComparisonKind.Equal, comparison.Kind);
                var literal = Assert.IsType<LiteralExpression>(comparison.Bound);
                Assert.Same(integer, literal.Type);
                Assert.Equal(expected == "1" ? 1 : 2, Assert.IsType<int>(literal.Value));
            }
        }
    }

    [Theory]
    [InlineData("value is Point", "bare")]
    [InlineData("value is not Point", "negation")]
    [InlineData("value switch { Point p => 1, _ => 0 }", "arm")]
    [InlineData("maybe is Point", "optional")]
    [InlineData("value is Wrapped<int>", "generic")]
    public void ATypeTestRetainsItsInputAndNamedType(string text, string shape)
    {
        var f = new BindingFragments();
        var point = HandBuiltModel.Struct("Point");
        var position = NewtypeFragments.Copy(HandBuiltModel.Struct("Position"), point, point, f.Built.Interner);
        var wrapped = HandBuiltModel.Struct("Wrapped<>");
        wrapped.TypeParametersList.Add(new TypeParameter("T", 0, wrapped.Scope, wrapped));
        f.Register(point);
        f.Register(wrapped);
        var optional = f.Built.Interner.GetOrCreateUnionType([position, f.Built.Type("Void")]);
        var held = Assert.IsType<LocalReferenceExpression>(f.Local("value", position));
        var maybe = Assert.IsType<LocalReferenceExpression>(f.Local("maybe", optional));

        var bound = Bind(f, text);

        Pattern pattern;
        if(shape == "arm")
        {
            var selection = Assert.IsType<SwitchExpression>(bound);
            Assert.Same(held.Local, Assert.IsType<LocalReferenceExpression>(selection.Scrutinee).Local);
            pattern = selection.Arms[0].Pattern;
            Assert.Equal("p", Assert.IsType<TypeTestPattern>(pattern).Binding?.Name);
        }
        else
        {
            var test = Assert.IsType<IsPatternExpression>(bound);
            Assert.Same(shape == "optional" ? maybe.Local : held.Local, Assert.IsType<LocalReferenceExpression>(test.Scrutinee).Local);
            pattern = shape == "negation" ? Assert.IsType<NegatedPattern>(test.Pattern).Operand : test.Pattern;
        }

        var typed = Assert.IsType<TypeTestPattern>(pattern);
        if(shape == "generic")
        {
            var closing = Assert.IsType<ConstructedType>(typed.NarrowedType);
            Assert.Same(wrapped, closing.Definition);
            Assert.Same(f.Built.Type("Int32"), Assert.Single(closing.TypeArguments));
        }
        else
        {
            Assert.Same(point, typed.NarrowedType);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AGuardIsRecordedOnTheArmThatDeclaresIt(bool guarded)
    {
        var f = new BindingFragments();
        var dog = HandBuiltModel.Class("Dog");
        f.Register(dog);
        _ = f.Local("animal", dog);
        _ = f.Local("guard", f.Built.Type("Boolean"));
        var conditional = guarded ? " when guard" : "";

        var selection = Assert.IsType<SwitchExpression>(Bind(f, $"animal switch {{ Dog d{conditional} => 1, Dog e => 2, _ => 3 }}"));

        Assert.Equal(3, selection.Arms.Count);
        Assert.Equal(guarded, selection.Arms[0].Guard is LocalReferenceExpression);
        Assert.Null(selection.Arms[1].Guard);
        Assert.Same(dog, Assert.IsType<TypeTestPattern>(selection.Arms[1].Pattern).NarrowedType);
    }

    [Fact]
    public void AnEnumVariantBindsAsAnEqualityComparisonAgainstTheDeclaredMember()
    {
        var f = new BindingFragments();
        var underlying = f.Built.Type("Byte");
        var color = HandBuiltModel.Enum("Color", underlying);
        var red = new EnumMember("Red", false, HandBuiltModel.Literal(underlying, 0L));
        var green = new EnumMember("Green", false, HandBuiltModel.Literal(underlying, 1L));
        color.MembersList.AddRange([red, green]);
        f.Register(color);
        _ = f.Local("color", color);

        var test = Assert.IsType<IsPatternExpression>(Bind(f, "color is Color.Red"));

        Assert.Same(color, test.Scrutinee.Type);
        var comparison = Assert.IsType<ComparisonPattern>(test.Pattern);
        Assert.Equal(ComparisonKind.Equal, comparison.Kind);
        Assert.Same(color, comparison.NarrowedType);
        var access = Assert.IsType<MemberAccessExpression>(comparison.Bound);
        Assert.Same(color, access.Type);
        Assert.Equal("Red", access.MemberName);
        Assert.Same(color, Assert.IsType<TypeReferenceExpression>(access.Receiver).ReferencedType);
        var result = Assert.IsType<EnumMemberResult>(access.Member);
        Assert.Same(red, result.Member);
        Assert.Same(color, result.DeclaringType);
    }

    [Theory]
    [InlineData("subject is { Name: string name }", "Name", "String")]
    [InlineData("subject is { Age: > 2 }", "Age", "Int32")]
    [InlineData("subject is Person { Name: var name } p", "Name", "String")]
    public void APropertySubpatternCarriesTheResolvedMemberAndItsType(string text, string member, string type)
    {
        var f = new BindingFragments();
        var person = HandBuiltModel.Class("Person");
        f.Register(person);
        var memberType = f.Built.Type(type);
        var field = new Field(member, memberType, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = person };
        person.FieldsList.Add(field);
        _ = f.Local("subject", text.Contains("Person", StringComparison.Ordinal) ? UnknownType.Instance : person);

        var test = Assert.IsType<IsPatternExpression>(Bind(f, text));

        var property = Assert.IsType<PropertyPattern>(test.Pattern);
        var part = Assert.Single(property.Subpatterns);
        Assert.Same(memberType, part.MemberType);
        Assert.Same(field, Assert.IsType<FieldResult>(part.Member).Field);
    }

    [Theory]
    [InlineData("Double", "Single", "float")]
    [InlineData("Decimal", "Double", "double")]
    public void AnUnsupportedRealCastStillRecordsItsWrittenTypes(string from, string to, string keyword)
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Single"));
        f.Register(f.Built.Type("Decimal"));
        var input = Assert.IsType<LocalReferenceExpression>(f.Local("value", f.Built.Type(from)));

        var cast = Assert.IsType<CastExpression>(Bind(f, $"({keyword})value"));

        Assert.Same(input.Local, Assert.IsType<LocalReferenceExpression>(cast.Operand).Local);
        Assert.Same(f.Built.Type(to), cast.TargetType);
        Assert.Null(cast.Operator);
    }

    [Fact]
    public void ARealGuardRetainsItsDoubleLiteralBesideTheSingleOperand()
    {
        var f = new BindingFragments();
        f.Register(f.Built.Type("Single"));
        _ = f.Local("value", f.Built.Type("Single"));

        var guard = Assert.IsType<BinaryExpression>(Bind(f, "value <= 0.1"));

        Assert.Equal(BinaryOperatorKind.LessThanOrEqual, guard.OperatorKind);
        Assert.Same(f.Built.Type("Single"), guard.Left.Type);
        var bound = Assert.IsType<LiteralExpression>(guard.Right);
        Assert.Same(f.Built.Type("Double"), bound.Type);
        Assert.Equal(0.1, bound.Value);
    }

    [Fact]
    public void ANestedLambdaKeepsTheOuterParameterDistinctFromAnOutsideCapture()
    {
        var f = new BindingFragments();
        var outside = Assert.IsType<LocalReferenceExpression>(f.Local("outside", f.Built.Type("Int32")));
        var syntax = ParsedSyntax.Statement("func<int, int> transform = static x => { func<int, int> inner = y => y + x; return inner(outside); };");

        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(syntax, f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var outer = Assert.IsType<LambdaExpression>(declaration.Initializer);
        Assert.True(outer.IsStatic);
        var inner = Assert.IsType<LambdaExpression>(Assert.IsType<LocalDeclarationStatement>(outer.Body!.Statements[0]).Initializer);
        Assert.False(inner.IsStatic);
        var sum = Assert.IsType<BinaryExpression>(inner.Result);
        Assert.Same(Assert.Single(outer.Parameters), Assert.IsType<LocalReferenceExpression>(sum.Right).Local);
        var call = Assert.IsType<InvocationExpression>(Assert.IsType<ReturnStatement>(outer.Body.Statements[1]).Value);
        Assert.Same(outside.Local, Assert.IsType<LocalReferenceExpression>(Assert.Single(call.Arguments)).Local);
    }

    [Theory]
    [InlineData("Point", "Position", "Position")]
    [InlineData("Pair<string,int>", "Swapped<int,string>", "Swapped<int, string>")]
    public void AWrittenCopyCastRecordsItsSelectedOperatorAndClosedParameter(string from, string to, string written)
    {
        var f = new BindingFragments();
        var copies = new NewtypeConversionFragments();
        var source = copies[from];
        var target = copies[to];
        f.Register(source is ConstructedType sourceClosing ? sourceClosing.Definition : source);
        f.Register(target is ConstructedType targetClosing ? targetClosing.Definition : target);
        _ = f.Local("value", source);

        var cast = Assert.IsType<CastExpression>(Bind(f, $"({written})value"));

        Assert.True(cast.Operator is { CopiesClone: true, IsImplicit: false });
        Assert.NotNull(cast.ParameterType);
        Assert.True(ConversionRelation.IsIdentity(source, cast.ParameterType));
        Assert.True(ConversionRelation.IsIdentity(target, cast.Type));
    }

    [Theory]
    [InlineData("Point | Entity answer = value;", true)]
    [InlineData("Point? answer = value;", false)]
    public void ALocalRecordsTheCopyIntoAUnionAndLeavesOptionalContainmentAlone(string text, bool copies)
    {
        var f = new BindingFragments();
        var types = new NewtypeConversionFragments();
        f.Register(types["Point"]);
        f.Register(types["Entity"]);
        var value = Assert.IsType<LocalReferenceExpression>(f.Local("value", types["Position"]));

        var local = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement(text), f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        if(copies)
        {
            var conversion = Assert.IsType<ImplicitConversionExpression>(local.Initializer);
            Assert.True(conversion.Operator?.CopiesClone);
            Assert.Same(types["Point"], conversion.Type);
        }
        else
        {
            Assert.Same(value.Local, Assert.IsType<LocalReferenceExpression>(local.Initializer).Local);
        }
    }

    [Theory]
    [InlineData("pair is (int a, int b)", "tuple")]
    [InlineData("box is { X: > 3 }", "anonymous property")]
    [InlineData("n is > 3 and < 10", "conjunction")]
    [InlineData("animal is Dog { } d", "empty typed properties")]
    public void ANestedPatternKeepsTheInputForEachSubpattern(string text, string shape)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var dog = HandBuiltModel.Class("Dog");
        f.Register(dog);
        _ = f.Local("animal", dog);
        _ = f.Local("n", integer);
        _ = f.Local("pair", f.Built.Interner.GetOrCreateTupleType([integer, integer]));
        var anonymous = new AnonymousType(["X"], [integer]);
        _ = f.Local("box", anonymous);

        var bound = Assert.IsType<IsPatternExpression>(Bind(f, text));

        switch(shape)
        {
            case "tuple":
                var tuple = Assert.IsType<TuplePattern>(bound.Pattern);
                Assert.Equal(2, tuple.Elements.Count);
                Assert.All(tuple.Elements, element => Assert.Same(integer, Assert.IsType<TypeTestPattern>(element).NarrowedType));
                break;
            case "anonymous property":
                var property = Assert.IsType<PropertyPattern>(bound.Pattern);
                var part = Assert.Single(property.Subpatterns);
                Assert.Same(anonymous.Fields[0], Assert.IsType<FieldResult>(part.Member).Field);
                Assert.Same(integer, part.MemberType);
                Assert.Equal(ComparisonKind.GreaterThan, Assert.IsType<ComparisonPattern>(part.Pattern).Kind);
                break;
            case "conjunction":
                var conjunction = Assert.IsType<ConjunctionPattern>(bound.Pattern);
                Assert.Collection(conjunction.Operands,
                    lower => Assert.Equal(ComparisonKind.GreaterThan, Assert.IsType<ComparisonPattern>(lower).Kind),
                    upper => Assert.Equal(ComparisonKind.LessThan, Assert.IsType<ComparisonPattern>(upper).Kind));
                break;
            case "empty typed properties":
                var empty = Assert.IsType<PropertyPattern>(bound.Pattern);
                Assert.Empty(empty.Subpatterns);
                Assert.Same(dog, empty.TypeTest?.NarrowedType);
                Assert.Equal("d", empty.Binding?.Name);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(shape));
        }
    }

    [Fact]
    public void OptionalStorageAndItsCoalescingWriteRetainTheirBoundShape()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var declared = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("int? target = 1;"), f.Binding, f.Builder));

        var application = Assert.Single(f.Built.Model.OptionalApplications.Applications);
        Assert.Same(integer, application.Inner);
        var write = Assert.IsType<AssignmentExpression>(Bind(f, "target ??= 2"));

        Assert.True(write.IsCoalescing);
        Assert.Same(declared.Local, Assert.IsType<LocalReferenceExpression>(write.Target).Local);
        Assert.Same(integer, write.Type);
    }

    [Theory]
    [InlineData("maybe?.Name", "optional")]
    [InlineData("dog?.Name", "plain")]
    [InlineData("nothing?.Name", "unresolved")]
    public void ConditionalMemberBindingPreservesTheReceiverAndSelectedField(string text, string receiver)
    {
        var f = new BindingFragments();
        var dog = HandBuiltModel.Class("Dog");
        dog.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        var @string = f.Built.Type("String");
        var @void = f.Built.Type("Void");
        var field = new Field("Name", @string, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = dog };
        dog.FieldsList.Add(field);
        var optional = f.Built.Interner.GetOrCreateUnionType([dog, @void]);
        var input = Assert.IsType<LocalReferenceExpression>(f.Local(receiver == "optional" ? "maybe" : "dog",
            receiver == "optional" ? optional : dog));

        var bound = Assert.IsType<MemberAccessExpression>(ExpressionBinder.BindExpression(
            ParsedSyntax.Expression(text), f.Binding, f.Builder));

        Assert.True(bound.IsConditional);
        if(receiver == "unresolved")
        {
            Assert.Equal("MIST0296", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
            Assert.Same(ErrorType.Instance, bound.Receiver.Type);
        }
        else
        {
            Assert.Empty(f.Diagnostics.ToImmutableArray());
            Assert.Same(input.Local, Assert.IsType<LocalReferenceExpression>(bound.Receiver).Local);
        }

        if(receiver == "optional")
        {
            Assert.Same(field, Assert.IsType<FieldResult>(bound.Member).Field);
            Assert.Same(f.Built.Interner.GetOrCreateUnionType([@string, @void]), bound.Type);
        }
        else
        {
            if(receiver == "unresolved")
            {
                _ = Assert.IsType<NotFoundResult>(bound.Member);
            }
            else
            {
                Assert.Null(bound.Member);
            }

            Assert.Same(ErrorType.Instance, bound.Type);
        }
    }

    [Theory]
    [InlineData("func<int, int> f = x => x + captured;", false)]
    [InlineData("func<int, int> f = static x => x + captured;", true)]
    public void AParsedLambdaKeepsTheOuterCaptureAndItsOwnParameterDistinct(string text, bool isStatic)
    {
        var f = new BindingFragments();
        var captured = Assert.IsType<LocalReferenceExpression>(f.Local("captured", f.Built.Type("Int32")));
        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement(text), f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var lambda = Assert.IsType<LambdaExpression>(declaration.Initializer);
        Assert.Equal(isStatic, lambda.IsStatic);
        var sum = Assert.IsType<BinaryExpression>(lambda.Result);
        Assert.Same(Assert.Single(lambda.Parameters), Assert.IsType<LocalReferenceExpression>(sum.Left).Local);
        Assert.Same(captured.Local, Assert.IsType<LocalReferenceExpression>(sum.Right).Local);
    }

    [Fact]
    public void AStaticLambdaBlockBindsItsArithmeticToItsOwnParameter()
    {
        var f = new BindingFragments();
        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("func<int, int> f = static x => { int y = x + 1; return y; };"), f.Binding, f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var lambda = Assert.IsType<LambdaExpression>(declaration.Initializer);
        Assert.True(lambda.IsStatic);
        var body = Assert.IsType<Block>(lambda.Body);
        var y = Assert.IsType<LocalDeclarationStatement>(body.Statements[0]);
        var sum = Assert.IsType<BinaryExpression>(y.Initializer);
        Assert.Same(Assert.Single(lambda.Parameters), Assert.IsType<LocalReferenceExpression>(sum.Left).Local);
        Assert.Same(y.Local, Assert.IsType<LocalReferenceExpression>(Assert.IsType<ReturnStatement>(body.Statements[1]).Value).Local);
    }

    [Fact]
    public void AParsedAssignmentKeepsItsLocalDestinationAndUnconvertedLiteral()
    {
        var f = new BindingFragments();
        var declaration = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("int k = 1;"), f.Binding, f.Builder));

        var write = Assert.IsType<AssignmentExpression>(Bind(f, "k = 2"));

        Assert.Same(declaration.Local, Assert.IsType<LocalReferenceExpression>(write.Target).Local);
        var value = Assert.IsType<LiteralExpression>(write.Value);
        Assert.Same(f.Built.Type("Int32"), value.Type);
        Assert.Equal(2, Assert.IsType<int>(value.Value));
    }

    [Fact]
    public void AnOrdinaryOptionalAssignmentBindsVoidAsAbsence()
    {
        var f = new BindingFragments();
        var storage = HandBuiltModel.Class("Key");
        var optional = f.Built.Interner.GetOrCreateUnionType([storage, f.Built.Type("Void")]);
        _ = f.Local("cause", optional);

        var write = Assert.IsType<AssignmentExpression>(Bind(f, "cause = void"));

        Assert.False(write.IsCoalescing);
        Assert.Same(optional, write.Type);
        Assert.Equal(VoidReading.Absence, Assert.IsType<VoidLiteralExpression>(write.Value).Reading);
    }

    [Theory]
    [InlineData("Position", "Point")]
    [InlineData("Point", "Position")]
    public void AnAsTestOfTheCloneAndSourceRetainsItsRefusal(string from, string to)
    {
        var f = new BindingFragments();
        var types = new NewtypeConversionFragments();
        f.Register(types[to]);
        _ = f.Local("value", types[from]);

        var bound = ExpressionBinder.BindExpression(ParsedSyntax.Expression($"value as {to}"), f.Binding, f.Builder);

        _ = Assert.IsType<ErrorExpression>(bound);
        Assert.Equal("MIST0403", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    private static Expression Bind(BindingFragments f, string text)
    {
        var bound = ExpressionBinder.BindExpression(ParsedSyntax.Expression(text), f.Binding, f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return bound;
    }
}