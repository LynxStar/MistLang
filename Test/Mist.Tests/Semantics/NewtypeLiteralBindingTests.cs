using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class NewtypeLiteralBindingTests
{
    private readonly BindingFragments fragments = new();

    [Theory]
    [InlineData("Age declared = 30;", "Age")]
    [InlineData("Age negative = -5;", "Age")]
    [InlineData("Age[] elements = [40, 41];", "Age")]
    [InlineData("Meters widened = 2;", "Meters")]
    [InlineData("Label text = \"x\";", "Label")]
    [InlineData("Id<string> generic = 5;", "Id<String>")]
    [InlineData("Id<string>[] genericElements = [6, 7];", "Id<String>")]
    public void ALiteralInASlotWhoseNewtypeIsInSight_IsAdmitted(string statement, string targetName)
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
        if(local.Initializer is ArrayLiteralExpression elements)
        {
            Assert.Equal(2, elements.Elements.Count);
            Assert.All(elements.Elements, element => AssertCopy(element, target));
        }
        else
        {
            AssertCopy(local.Initializer, target);
        }
    }

    [Fact]
    public void AnAssignmentToAKnownSlotAdmitsTheLiteral()
    {
        var age = Declare("Age", "Int32");
        _ = fragments.Local("assigned", age);

        var assignment = Assert.IsType<AssignmentExpression>(BindExpression("assigned = 31"));

        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        Assert.Same(age, assignment.Target.Type);
        AssertCopy(assignment.Value, age);
    }

    [Fact]
    public void AnObjectInitializerAdmitsTheLiteralToTheResolvedProperty()
    {
        var label = Declare("Label", "String");
        var person = CloneFragments.Class("Person");
        var name = new Property("Name", label, DeclarationFragments.Public)
        {
            DeclaringType = person,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { IsAuto = true },
        };
        person.PropertiesList.Add(name);
        fragments.Register(person);

        var creation = Assert.IsType<NewExpression>(BindExpression("new Person { Name = \"Arthur\" }"));

        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        var entry = Assert.Single(creation.Initializer);
        Assert.Same(label, entry.TargetType);
        AssertCopy(entry.Value, label);
    }

    [Fact]
    public void ACallArgumentKeepsTheLiteralAndTheSelectedParameterType()
    {
        var age = Declare("Age", "Int32");
        var sink = HandBuiltModel.Class("Sink");
        var take = new Method("Take", fragments.Built.Type("Void"), [new Parameter("age", age)],
            DeclarationFragments.Public with { IsStatic = true })
        { DeclaringType = sink };
        sink.MethodsList.Add(take);
        fragments.Register(sink);

        var call = Assert.IsType<InvocationExpression>(BindExpression("Sink.Take(30)"));

        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        Assert.Same(take, call.Method);
        Assert.Same(age, Assert.Single(call.ParameterTypes!));
        _ = Assert.IsType<LiteralExpression>(Assert.Single(call.Arguments));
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
        _ = Assert.IsType<LiteralExpression>(binary.Left);
        _ = Assert.IsType<LiteralExpression>(binary.Right);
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
        if(block)
        {
            var exit = Assert.IsType<ReturnStatement>(Assert.Single(lambda.Body!.Statements));
            Assert.Same(age, exit.TargetType);
            _ = Assert.IsType<LiteralExpression>(exit.Value);
        }
        else
        {
            _ = Assert.IsType<LiteralExpression>(lambda.Result);
        }
    }

    [Fact]
    public void AValueTooLargeForTheSourceStaysUnconverted()
    {
        var small = Declare("Small", "Byte");

        var local = BindLocal("Small tooLarge = 300;");

        Assert.Empty(fragments.Diagnostics.ToImmutableArray());
        Assert.Same(small, local.Local.Type);
        _ = Assert.IsType<LiteralExpression>(local.Initializer);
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

    private static void AssertCopy(Expression? value, IMistType target)
    {
        var cast = Assert.IsType<CastExpression>(value);
        Assert.True(cast.Operator is { CopiesClone: true, IsImplicit: false });
        Assert.Same(target, cast.Type);
    }
}