using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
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