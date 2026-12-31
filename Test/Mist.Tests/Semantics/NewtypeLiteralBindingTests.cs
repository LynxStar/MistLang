using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class NewtypeLiteralBindingTests
{
    private readonly BindingFragments fragments = new();

    [Fact]
    public void PersonDeclarationsAdmitLiteralsInTheirWrittenSlots()
    {
        var age = Declare("Age", "Int32");
        var label = Declare("Label", "String");
        var meters = Declare("Meters", "Double");
        var person = fragments.BuildClass("Person", """
            public class Person
            {
                public Age Years = 18;
                public Label Name { get; set; } = "anon";
                public Meters Height => 1;
                public static Age Default() { return 21; }
                default { Years = 19 }
            }
            """);

        MemberBinder.BindAll([person], fragments.Builder);

        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        var integer = fragments.Built.Type("Int32");
        var field = Assert.Single(person.FieldsList);
        Assert.Equal("Years", field.Name);
        Assert.Same(age, field.Type);
        AssertInteger(AssertCopy(field.Initializer, age, integer), 18);

        var name = Assert.Single(person.PropertiesList, property => property.Name == "Name");
        Assert.Same(label, name.Type);
        Assert.True(name.Getter?.IsAuto);
        Assert.True(name.Setter?.IsAuto);
        var literal = Assert.IsType<LiteralExpression>(AssertCopy(name.Initializer, label, fragments.Built.Type("String")));
        Assert.Equal("anon", Assert.IsType<string>(literal.Value));

        var height = Assert.Single(person.PropertiesList, property => property.Name == "Height");
        Assert.Same(meters, height.Type);
        AssertInteger(AssertCopy(height.Getter?.ExpressionBody, meters, fragments.Built.Type("Double")), 1);

        var method = Assert.Single(person.MethodsList);
        Assert.Equal("Default", method.Name);
        Assert.True(method.Modifiers.IsStatic);
        Assert.Same(age, method.ReturnType);
        var returned = Assert.IsType<ReturnStatement>(Assert.Single(method.Body!.Statements));
        Assert.Same(age, returned.TargetType);
        AssertInteger(AssertCopy(returned.Value, age, integer), 21);

        var (entry, slot, target) = Assert.Single(MemberBinder.DefaultValues(person, fragments.Built.Interner));
        Assert.Same(field, slot);
        Assert.Same(age, target);
        AssertInteger(AssertCopy(entry.Value, age, integer), 19);
    }

    [Theory]
    [InlineData("Age declared = 30;", "Age", "Int32", 30)]
    [InlineData("Age negative = -5;", "Age", "Int32", -5)]
    [InlineData("Age[] elements = [40, 41];", "Age", "Int32", 40, 41)]
    [InlineData("Meters widened = 2;", "Meters", "Double", 2)]
    [InlineData("Label text = \"x\";", "Label", "String", "x")]
    [InlineData("Id<string> generic = 5;", "Id<String>", "Int32", 5)]
    [InlineData("Id<string>[] genericElements = [6, 7];", "Id<String>", "Int32", 6, 7)]
    public void ALiteralInASlotWhoseNewtypeIsInSight_IsAdmitted(string statement, string targetName, string source, object first, int? second = null)
    {
        _ = Declare("Age", "Int32");
        _ = Declare("Meters", "Double");
        _ = Declare("Label", "String");
        _ = Declare("Id<>", "Int32");
        fragments.Register(fragments.Built.Type("Array<,>"));
        var local = BindLocal(statement);

        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        var target = local.Initializer is ArrayLiteralExpression array ? array.ElementType : local.Local.Type;
        Assert.Equal($"Probe.{targetName}", target!.FullyQualifiedName);
        var sourceType = fragments.Built.Type(source);
        if(local.Initializer is ArrayLiteralExpression elements)
        {
            Assert.Collection(elements.Elements,
                element => AssertInteger(AssertCopy(element, target, sourceType), Assert.IsType<int>(first)),
                element => AssertInteger(AssertCopy(element, target, sourceType), second!.Value));
        }
        else
        {
            var operand = AssertCopy(local.Initializer, target, sourceType);
            if(first is string value)
            {
                var literal = Assert.IsType<LiteralExpression>(operand);
                Assert.Same(sourceType, literal.Type);
                Assert.Equal(value, Assert.IsType<string>(literal.Value));
            }
            else if(Assert.IsType<int>(first) < 0)
            {
                var negative = Assert.IsType<UnaryExpression>(operand);
                Assert.Equal(UnaryOperatorKind.Negate, negative.OperatorKind);
                Assert.Same(sourceType, negative.Type);
                AssertInteger(negative.Operand, -(int)first);
            }
            else
            {
                AssertInteger(operand, (int)first);
            }
        }
    }

    [Fact]
    public void AnAssignmentToAKnownSlotAdmitsTheLiteral()
    {
        var age = Declare("Age", "Int32");
        var declared = BindLocal("Age assigned = (Age)1;");

        var assignment = Assert.IsType<AssignmentExpression>(BindExpression("assigned = 31"));

        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        Assert.Same(declared.Local, Assert.IsType<LocalReferenceExpression>(assignment.Target).Local);
        Assert.Same(age, assignment.Target.Type);
        AssertInteger(AssertCopy(assignment.Value, age, fragments.Built.Type("Int32")), 31);
    }

    [Fact]
    public void AnObjectInitializerAdmitsTheLiteralToTheResolvedProperty()
    {
        var label = Declare("Label", "String");
        var person = fragments.BuildClass("Person", """public class Person { public Label Name { get; set; } = "anon"; }""");
        var name = Assert.Single(person.PropertiesList);
        Assert.Same(label, name.Type);

        var local = BindLocal("var initialized = new Person { Name = \"Arthur\" };");
        var creation = Assert.IsType<NewExpression>(local.Initializer);
        Assert.Same(person, local.Local.Type);

        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        var entry = Assert.Single(creation.Initializer);
        Assert.Same(label, entry.TargetType);
        Assert.Same(name, Assert.IsType<PropertyResult>(entry.Member).Property);
        var text = fragments.Built.Type("String");
        var literal = Assert.IsType<LiteralExpression>(AssertCopy(entry.Value, label, text));
        Assert.Same(text, literal.Type);
        Assert.Equal("Arthur", Assert.IsType<string>(literal.Value));
    }

    [Fact]
    public void ACallArgumentKeepsTheLiteralAndTheSelectedParameterType()
    {
        var age = Declare("Age", "Int32");
        var sink = fragments.BuildClass("Sink", "public class Sink { public static void Take(Age age) { } }");
        var take = Assert.Single(sink.MethodsList);
        Assert.True(take.Modifiers.IsStatic);
        Assert.Same(age, Assert.Single(take.ParametersList).Type);

        var statement = Assert.IsType<ExpressionStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement("Sink.Take(30);"), fragments.Binding, fragments.Builder));
        var call = Assert.IsType<InvocationExpression>(statement.Expression);

        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        Assert.Same(take, call.Method);
        Assert.Same(age, Assert.Single(call.ParameterTypes!));
        AssertInteger(Assert.Single(call.Arguments), 30);
    }

    [Fact]
    public void ALiteralInsideAnOperandIsNotAdmittedAtTheOuterSlot()
    {
        var age = Declare("Age", "Int32");

        var local = BindLocal("Age operand = 30 + 1;");

        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        Assert.Same(age, local.Local.Type);
        var binary = Assert.IsType<BinaryExpression>(local.Initializer);
        Assert.Same(fragments.Built.Type("Int32"), binary.Type);
        Assert.Equal(BinaryOperatorKind.Add, binary.OperatorKind);
        AssertInteger(binary.Left, 30);
        AssertInteger(binary.Right, 1);
    }

    [Theory]
    [InlineData("func<Age> result = () => 30;", false)]
    [InlineData("func<Age> returned = () => { return 30; };", true)]
    public void ALambdaResultKeepsTheLiteralAndItsDestination(string statement, bool block)
    {
        var age = Declare("Age", "Int32");

        var local = BindLocal(statement);

        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        Assert.Same(age, Assert.IsAssignableFrom<IFunctionType>(local.Local.Type).ReturnType);
        var lambda = Assert.IsType<LambdaExpression>(local.Initializer);
        Assert.Same(age, Assert.IsAssignableFrom<IFunctionType>(lambda.Type).ReturnType);
        if(block)
        {
            var exit = Assert.IsType<ReturnStatement>(Assert.Single(lambda.Body!.Statements));
            Assert.Same(age, exit.TargetType);
            AssertInteger(exit.Value, 30);
        }
        else
        {
            AssertInteger(lambda.Result, 30);
        }
    }

    [Fact]
    public void AValueTooLargeForTheSourceStaysUnconverted()
    {
        var small = Declare("Small", "Byte");

        var local = BindLocal("Small tooLarge = 300;");

        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        Assert.Same(small, local.Local.Type);
        AssertInteger(local.Initializer, 300);
    }

    private void AssertInteger(Expression? expression, int value)
    {
        var literal = Assert.IsType<LiteralExpression>(expression);
        Assert.Same(fragments.Built.Type("Int32"), literal.Type);
        Assert.Equal(value, Assert.IsType<int>(literal.Value));
    }

    private StructType Declare(string name, string sourceName)
    {
        var clone = HandBuiltModel.Struct(name);
        if(name == "Id<>")
        {
            clone.TypeParametersList.Add(new TypeParameter("T", 0, clone.Scope, clone));
        }

        var source = fragments.Built.Type(sourceName);
        _ = NewtypeFragments.Copy(clone, source, source, fragments.Built.Interner);
        fragments.Register(clone);
        return clone;
    }

    private Expression BindExpression(string text)
    {
        return ExpressionBinder.BindExpression(ParsedSyntax.Expression(text), fragments.Binding, fragments.Builder);
    }

    private LocalDeclarationStatement BindLocal(string text)
    {
        return Assert.IsType<LocalDeclarationStatement>(StatementBinder.BindStatement(
            ParsedSyntax.Statement(text), fragments.Binding, fragments.Builder));
    }

    private static Expression AssertCopy(Expression? value, IMistType target, IMistType source)
    {
        var cast = Assert.IsType<CastExpression>(value);
        Assert.True(cast.Operator is { CopiesClone: true, IsImplicit: false });
        Assert.Same(target, cast.Type);
        Assert.Same(source, cast.ParameterType);
        return cast.Operand;
    }
}