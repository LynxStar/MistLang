using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed partial class AnalysisInputBindingTests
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
        var animal = f.BuildClass("Animal", "public class Animal { }");
        var dog = f.BuildClass("Dog", "public class Dog : Animal { }");
        Assert.Same(animal, dog.BaseType);
        var shape = new AbstractType("IShape", "Probe", f.Types, null,
            ParsedSyntax.Parse("public abstract IShape { int Sides(); }", MistParser.WithPositions.ParseTypeDeclaration));
        f.Register(shape);
        new AbstractTypeBuilder(f.Builder, f.Builder.Resolver).Build(shape);
        var square = f.BuildClass("Square", "public class Square : IShape { public int Sides() { return 4; } }");
        Assert.Same(shape, Assert.Single(square.BaseAbstractTypes));
        var alias = f.BuildAlias("AdultAge", "type AdultAge = int >= 18;");
        var adult = Assert.IsType<RefinedType>(alias.AliasedType);
        Assert.Same(integer, adult.BaseType);
        var mixed = f.Built.Interner.GetOrCreateUnionType([integer, @string]);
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
        var local = bindHeldLocal(f, held);

        var bound = BindPatternCondition(f, text);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(bound.Scrutinee).Local);
        Assert.Same(types[held], bound.Scrutinee.Type);
        var pattern = Assert.IsType<TypeTestPattern>(bound.Pattern);
        Assert.Same(types[tested], pattern.NarrowedType);
        Assert.Equal(name, pattern.Binding?.Name);
        Assert.Same(types[tested], pattern.Binding?.Type);
        if(tested == "AdultAge")
        {
            var refinement = Assert.IsType<ComparisonPattern>(pattern.Refinement);
            Assert.Equal(ComparisonKind.GreaterThanOrEqual, refinement.Kind);
            AssertInteger(refinement.Bound, integer, 18);
        }
        else
        {
            Assert.Null(pattern.Refinement);
        }

        Assert.Same(held == "mixed" ? types[tested] : null, pattern.Constituent);

        LocalDeclarationStatement bindHeldLocal(BindingFragments fragments, string type)
        {
            var (statement, created) = type switch
            {
                "Animal" => ("Animal animal = new Dog();", dog),
                "Dog" => ("Dog dog = new Dog();", dog),
                "IShape" => ("IShape shape = new Square();", square),
                "unknown" => ("unknown any = 1;", null),
                "Int32" => ("int n = 5;", null),
                "mixed" => ("int | string mixed = 1;", null),
                _ => throw new ArgumentOutOfRangeException(nameof(type)),
            };
            var result = Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
                ParsedSyntax.Statement(statement), fragments.Binding, fragments.Builder));
            if(created is not null)
            {
                Assert.Same(created, Assert.IsType<NewExpression>(result.Initializer).Type);
            }
            else
            {
                AssertInteger(result.Initializer, integer, type == "Int32" ? 5 : 1);
            }

            return result;
        }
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
        var name = text[..text.IndexOf(' ')];
        var local = BindLocal(f, name switch
        {
            "n" => "int n = 5;",
            "l" => "long l = 5;",
            _ => "int | string mixed = 1;",
        });
        AssertInteger(local.Initializer, integer, name == "mixed" ? 1 : 5);

        var bound = BindPatternCondition(f, text);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(local.Local, Assert.IsType<LocalReferenceExpression>(bound.Scrutinee).Local);
        Assert.Same(input, bound.Scrutinee.Type);
        var pattern = Assert.IsType<ComparisonPattern>(bound.Pattern);
        Assert.Equal(Enum.Parse<ComparisonKind>(kind), pattern.Kind);
        Assert.Same(input, pattern.NarrowedType);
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

        var bound = BindPatternCondition(f, text);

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
    [InlineData("animal switch { Dog d => 1, Cat c => 2, _ => 3 }", "Animal", "Dog", "d", "Cat", "c")]
    [InlineData("animal switch { Dog d => 1, Animal x => 2 }", "Animal", "Dog", "d", "Animal", "x")]
    [InlineData("n switch { 1 => 1, 2 => 2, _ => 3 }", "Int32", "1", null, "2", null)]
    [InlineData("animal switch { Dog d when n > 1 => 1, Dog e => 2, _ => 3 }", "Animal", "Dog", "d", "Dog", "e")]
    [InlineData("mixed switch { int i => 1, string s => 2 }", "mixed", "Int32", "i", "String", "s")]
    [InlineData("animal switch { Animal x => 1, Dog d => 2 }", "Animal", "Animal", "x", "Dog", "d")]
    public void SwitchArmsPreserveTheirOrderAndGuard(string text, string held, string first, string? firstName, string second, string? secondName)
    {
        var f = new BindingFragments();
        var animal = f.BuildClass("Animal", "public class Animal { }");
        var dog = f.BuildClass("Dog", "public class Dog : Animal { }");
        var cat = f.BuildClass("Cat", "public class Cat : Animal { }");
        Assert.Same(animal, dog.BaseType);
        Assert.Same(animal, cat.BaseType);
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
        var animalLocal = BindLocal(f, "Animal animal = new Dog();");
        var mixedLocal = BindLocal(f, "int | string mixed = 1;");
        var n = BindLocal(f, "int n = 5;");
        Assert.Same(dog, Assert.IsType<NewExpression>(animalLocal.Initializer).Type);
        AssertInteger(mixedLocal.Initializer, integer, 1);
        AssertInteger(n.Initializer, integer, 5);

        var selection = Assert.IsType<SwitchExpression>(BindLocal(f, $"var r = {text};").Initializer);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        var scrutinee = Assert.IsType<LocalReferenceExpression>(selection.Scrutinee);
        Assert.Same(held == "Int32" ? n.Local : held == "mixed" ? mixedLocal.Local : animalLocal.Local, scrutinee.Local);
        Assert.Same(types[held], selection.Scrutinee.Type);
        Assert.Equal(text.Contains("_ =>", StringComparison.Ordinal) ? 3 : 2, selection.Arms.Count);
        for(var index = 0; index < selection.Arms.Count; index++)
        {
            AssertInteger(selection.Arms[index].Result, integer, index + 1);
        }

        checkArm(selection.Arms[0].Pattern, first, firstName);
        checkArm(selection.Arms[1].Pattern, second, secondName);
        Assert.Null(selection.Arms[1].Guard);
        if(selection.Arms.Count == 3)
        {
            var fallback = Assert.IsType<CatchAllPattern>(selection.Arms[2].Pattern);
            Assert.Same(types[held], fallback.NarrowedType);
            Assert.Null(fallback.Binding);
            Assert.Null(selection.Arms[2].Guard);
        }

        if(text.Contains("when", StringComparison.Ordinal))
        {
            var guard = Assert.IsType<BinaryExpression>(selection.Arms[0].Guard);
            Assert.Equal(BinaryOperatorKind.GreaterThan, guard.OperatorKind);
            Assert.Same(n.Local, Assert.IsType<LocalReferenceExpression>(guard.Left).Local);
            Assert.Same(f.Built.Type("Boolean"), guard.Type);
            AssertInteger(guard.Right, integer, 1);
        }
        else
        {
            Assert.Null(selection.Arms[0].Guard);
        }

        void checkArm(Pattern pattern, string expected, string? name)
        {
            if(types.TryGetValue(expected, out var type))
            {
                var test = Assert.IsType<TypeTestPattern>(pattern);
                Assert.Same(type, test.NarrowedType);
                Assert.Equal(name, test.Binding?.Name);
                Assert.Same(type, test.Binding?.Type);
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

        var test = Assert.IsType<IsPatternExpression>(Bind(f, text));
        Assert.Same(shape == "optional" ? maybe.Local : held.Local, Assert.IsType<LocalReferenceExpression>(test.Scrutinee).Local);
        var typed = Assert.IsType<TypeTestPattern>(test.Pattern);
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
        var color = f.BuildEnum("Color", "public enum Color : byte { Red, Green }");
        var red = Assert.Single(color.MembersList, member => member.Name == "Red");
        Assert.Same(underlying, color.UnderlyingType);
        Assert.Same(underlying, Assert.IsType<LiteralExpression>(red.Value).Type);
        var declaration = BindLocal(f, "Color color = Color.Red;");
        var initializer = Assert.IsType<MemberAccessExpression>(declaration.Initializer);
        Assert.Same(red, Assert.IsType<EnumMemberResult>(initializer.Member).Member);

        var test = BindPatternCondition(f, "color is Color.Red");
        Assert.Empty(f.Diagnostics.ToImmutableArray());

        Assert.Same(color, test.Scrutinee.Type);
        Assert.Same(declaration.Local, Assert.IsType<LocalReferenceExpression>(test.Scrutinee).Local);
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
    [InlineData("person is { Name: string name }", "Name", "String")]
    [InlineData("person is { Age: > 2 }", "Age", "Int32")]
    [InlineData("any is Person { Name: var name } person", "Name", "String")]
    public void APropertySubpatternCarriesTheResolvedMemberAndItsType(string text, string member, string type)
    {
        var f = new BindingFragments();
        var person = f.BuildClass("Person", """public class Person { public string Name = "p"; public int Age = 3; }""");
        var memberType = f.Built.Type(type);
        var field = Assert.Single(person.FieldsList, candidate => candidate.Name == member);
        Assert.Same(memberType, field.Type);
        var typed = text.StartsWith("any", StringComparison.Ordinal);
        var input = BindLocal(f, typed ? "unknown any = 1;" : "Person person = new Person();");
        if(typed)
        {
            Assert.Same(UnknownType.Instance, input.Local.Type);
            AssertInteger(input.Initializer, f.Built.Type("Int32"), 1);
        }
        else
        {
            Assert.Same(person, Assert.IsType<NewExpression>(input.Initializer).Type);
        }

        var test = BindPatternCondition(f, text);
        Assert.Empty(f.Diagnostics.ToImmutableArray());

        Assert.Same(input.Local, Assert.IsType<LocalReferenceExpression>(test.Scrutinee).Local);
        var property = Assert.IsType<PropertyPattern>(test.Pattern);
        Assert.Same(person, property.NarrowedType);
        var part = Assert.Single(property.Subpatterns);
        Assert.Same(memberType, part.MemberType);
        Assert.Same(field, Assert.IsType<FieldResult>(part.Member).Field);
        if(typed)
        {
            Assert.Same(person, Assert.IsType<TypeTestPattern>(property.TypeTest).NarrowedType);
            Assert.Equal("person", property.Binding?.Name);
            Assert.Same(person, property.Binding?.Type);
            var binding = Assert.IsType<CatchAllPattern>(part.Pattern);
            Assert.Equal("name", binding.Binding?.Name);
            Assert.Same(memberType, binding.Binding?.Type);
        }
        else if(member == "Age")
        {
            Assert.Null(property.TypeTest);
            AssertComparison(part.Pattern, memberType, ComparisonKind.GreaterThan, 2);
        }
        else
        {
            Assert.Null(property.TypeTest);
            var nested = Assert.IsType<TypeTestPattern>(part.Pattern);
            Assert.Same(memberType, nested.NarrowedType);
            Assert.Equal("name", nested.Binding?.Name);
            Assert.Same(memberType, nested.Binding?.Type);
        }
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
        var animal = f.BuildClass("Animal", "public class Animal { }");
        var dog = f.BuildClass("Dog", "public class Dog : Animal { }");
        Assert.Same(animal, dog.BaseType);
        var animalLocal = BindLocal(f, "Animal animal = new Dog();");
        var pairLocal = BindLocal(f, "(int, int) pair = (1, 2);");
        var box = BindLocal(f, "var box = new { X = 1 };");
        Assert.Same(dog, Assert.IsType<NewExpression>(animalLocal.Initializer).Type);
        var tupleInput = Assert.IsType<TupleLiteralExpression>(pairLocal.Initializer);
        Assert.Collection(tupleInput.Elements, first => AssertInteger(first, integer, 1), second => AssertInteger(second, integer, 2));
        var anonymousInput = Assert.IsType<AnonymousObjectExpression>(box.Initializer);
        AssertInteger(Assert.Single(anonymousInput.Values), integer, 1);
        var anonymous = anonymousInput.AnonymousType;
        Assert.Equal("X", Assert.Single(anonymous.Fields).Name);

        var bound = BindPatternCondition(f, text);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        switch(shape)
        {
            case "tuple":
                var tuple = Assert.IsType<TuplePattern>(bound.Pattern);
                Assert.Same(pairLocal.Local, Assert.IsType<LocalReferenceExpression>(bound.Scrutinee).Local);
                Assert.Same(pairLocal.Local.Type, tuple.NarrowedType);
                Assert.Collection(tuple.Elements, left => checkTupleElement(left, "a"), right => checkTupleElement(right, "b"));
                break;
            case "anonymous property":
                var property = Assert.IsType<PropertyPattern>(bound.Pattern);
                var part = Assert.Single(property.Subpatterns);
                Assert.Same(anonymous.Fields[0], Assert.IsType<FieldResult>(part.Member).Field);
                Assert.Same(integer, part.MemberType);
                Assert.Same(anonymous, bound.Scrutinee.Type);
                Assert.Same(box.Local, Assert.IsType<LocalReferenceExpression>(bound.Scrutinee).Local);
                AssertComparison(part.Pattern, integer, ComparisonKind.GreaterThan, 3);
                break;
            case "conjunction":
                var conjunction = Assert.IsType<ConjunctionPattern>(bound.Pattern);
                Assert.Same(f.Scope.Locals["n"], Assert.IsType<LocalReferenceExpression>(bound.Scrutinee).Local);
                Assert.Collection(conjunction.Operands,
                    lower => AssertComparison(lower, integer, ComparisonKind.GreaterThan, 3),
                    upper => AssertComparison(upper, integer, ComparisonKind.LessThan, 10));
                break;
            case "empty typed properties":
                var empty = Assert.IsType<PropertyPattern>(bound.Pattern);
                Assert.Same(animal, bound.Scrutinee.Type);
                Assert.Same(animalLocal.Local, Assert.IsType<LocalReferenceExpression>(bound.Scrutinee).Local);
                Assert.Empty(empty.Subpatterns);
                Assert.Same(dog, empty.TypeTest?.NarrowedType);
                Assert.Equal("d", empty.Binding?.Name);
                Assert.Same(dog, empty.Binding?.Type);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(shape));
        }

        void checkTupleElement(Pattern pattern, string name)
        {
            var test = Assert.IsType<TypeTestPattern>(pattern);
            Assert.Same(integer, test.NarrowedType);
            Assert.Equal(name, test.Binding?.Name);
            Assert.Same(integer, test.Binding?.Type);
        }
    }

    private static void AssertComparison(Pattern pattern, IMistType type, ComparisonKind kind, int value)
    {
        var comparison = Assert.IsType<ComparisonPattern>(pattern);
        Assert.Same(type, comparison.NarrowedType);
        Assert.Equal(kind, comparison.Kind);
        AssertInteger(comparison.Bound, type, value);
    }

    private static void AssertInteger(Expression? expression, IMistType integer, int expected)
    {
        var literal = Assert.IsType<LiteralExpression>(expression);
        Assert.Same(integer, literal.Type);
        Assert.Equal(expected, Assert.IsType<int>(literal.Value));
    }

    private static Expression Bind(BindingFragments f, string text)
    {
        var bound = ExpressionBinder.BindExpression(ParsedSyntax.Expression(text), f.Binding, f.Builder);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return bound;
    }

    private static IsPatternExpression BindPatternCondition(BindingFragments f, string text)
    {
        var integer = f.Built.Type("Int32");
        if(!f.Scope.Locals.ContainsKey("n"))
        {
            _ = BindLocal(f, "int n = 5;");
        }

        var conditional = Assert.IsType<IfStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement($"if({text}) {{ n = 1; }}"), f.Binding, f.Builder));
        var effect = Assert.IsType<ExpressionStatement>(Assert.Single(conditional.ThenBranch.Statements));
        var write = Assert.IsType<AssignmentExpression>(effect.Expression);
        Assert.Same(f.Scope.Locals["n"], Assert.IsType<LocalReferenceExpression>(write.Target).Local);
        AssertInteger(write.Value, integer, 1);
        return Assert.IsType<IsPatternExpression>(conditional.Condition);
    }
}