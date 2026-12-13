// which Standard declarations the backend supplies rather than emits.

using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

public sealed class StandardDeclarationEmissionTests : ProgramModelProbe
{
    public StandardDeclarationEmissionTests()
        : base("MistStandardEmission_")
    {
    }

    protected override string Fixtures { get; } = "";

    protected override string Preamble { get; } = "";

    [Fact]
    public void AnIntrinsicTypeEmitsNothing()
    {
        var model = BuildModel(statement: "", extraTypes: "", extraPreamble: "", out _);
        var int32 = Assert.IsAssignableFrom<ConcreteType>(model.TypesByFQN["Standard.Int32"]);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        var anyEmitted = false;

        Assert.True(int32.IsIntrinsic);
        Assert.False(TypeEmitter.ProducesDeclaration(int32));

        TypeEmitter.Emit(int32, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, writer, diagnostics, ref anyEmitted);

        Assert.False(anyEmitted);
        Assert.Equal("", writer.ToString());
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ACarriedBodyNamesTheReceiverWhereItWroteThisOrNothing()
    {
        var built = new HandBuiltModel();
        var integer = built.Type("Int32");
        var boolean = built.Type("Boolean");
        var node = HandBuiltModel.Node();
        var widget = HandBuiltModel.Struct("Widget");
        widget.Assembly = new MistAssembly("Probe", MistAssemblyKind.Self);
        var value = new Field("Value", integer, OwnershipKind.Unrestricted, default) { DeclaringType = widget };
        var number = new FieldReferenceExpression(node, value);
        var remainder = new BinaryExpression(node, number, BinaryOperatorKind.Modulo, HandBuiltModel.Literal(integer, 2), integer);
        var isEven = add("IsEven", new BinaryExpression(node, remainder, BinaryOperatorKind.Equal, HandBuiltModel.Literal(integer, 0), boolean));
        _ = add("IsOdd", new UnaryExpression(node, UnaryOperatorKind.LogicalNot, call(isEven), boolean));
        _ = add("Same", new ThisExpression(node, widget));
        var zero = add("Zero", HandBuiltModel.Literal(integer, 0), isStatic: true);
        _ = add("One", new BinaryExpression(node, call(zero), BinaryOperatorKind.Add, HandBuiltModel.Literal(integer, 1), integer), isStatic: true);
        var negative = property("Negative", new BinaryExpression(node, number, BinaryOperatorKind.LessThan, HandBuiltModel.Literal(integer, 0), boolean));
        _ = property("Positive", new UnaryExpression(node, UnaryOperatorKind.LogicalNot, new PropertyReferenceExpression(node, negative), boolean));

        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        IntrinsicMemberEmitter.Emit([widget], writer, diagnostics);
        var carrier = writer.ToString();

        Assert.Empty(diagnostics.ToImmutableArray());
        AssertCarries(carrier, "extension(global::Probe.Widget @this)");
        AssertCarries(carrier, "return @this.Value % 2 == 0;");
        AssertCarries(carrier, "return !@this.IsEven();");
        AssertCarries(carrier, "return @this;");
        AssertCarries(carrier, "return !@this.Negative;");
        AssertCarries(carrier, "extension(global::Probe.Widget)");
        AssertCarries(carrier, "public static int One()");
        AssertCarries(carrier, "return global::Probe.Widget.Zero() + 1;");

        Method add(string name, Expression result, bool isStatic = false)
        {
            var method = new Method(name, result.Type, [], new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = isStatic })
            {
                DeclaringType = widget,
                Body = HandBuiltModel.Block(new ReturnStatement(result, result.Type)),
            };
            widget.MethodsList.Add(method);
            return method;
        }

        InvocationExpression call(Method method)
        {
            return new InvocationExpression(node, new MethodReferenceExpression(node, method), [], method.ReturnType, method, []);
        }

        Property property(string name, Expression result)
        {
            var member = new Property(name, boolean, new MemberModifiers { Accessibility = Accessibility.Public })
            {
                DeclaringType = widget,
                Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(result, boolean)) },
            };
            widget.PropertiesList.Add(member);
            return member;
        }
    }

    internal static void AssertCarries(string carrier, string expected)
    {
        Assert.True(carrier.Contains(expected, StringComparison.Ordinal), $"expected '{expected}' in:\n{carrier}");
    }

    [Fact]
    public void VoidIsSuppliedByTheBackend()
    {
        var model = BuildModel(statement: "", extraTypes: "", extraPreamble: "", out _);

        Assert.False(TypeEmitter.ProducesDeclaration(Assert.IsAssignableFrom<DeclaredType>(model.TypesByFQN["Standard.Void"])));
    }

    [Fact]
    [Trait("Tier", "4")]
    public void TheVoidStandInCarriesEveryMemberVoidMistDeclares()
    {
        var source = File.ReadAllText(Path.Combine(StdlibTestHelper.FindRepoRoot(), "Source", "Standard", "Void.mist"));
        var model = Build($"using Standard;\nnamespace Probe;\n{source}", out _);
        var declared = Assert.IsType<StructType>(model.TypesByFQN["Probe.Void"]);
        var writer = new CSharpWriter();

        VoidStandIn.Emit(writer);
        var standIn = writer.ToString();

        Assert.All(declared.PropertiesList, property => Assert.Contains($" {property.Name} ", standIn));
        Assert.All(declared.MethodsList, method => Assert.Contains($" {method.Name}(", standIn));
        Assert.All(declared.OperatorsList, op => Assert.Contains($"operator {op.Symbol}(Void ", standIn));
        Assert.All(
            declared.CastOperatorsList,
            cast => Assert.Contains($"{(cast.IsImplicit ? "implicit" : "explicit")} operator global::System.{cast.TargetType.Name}(Void ", standIn));
        Assert.All(declared.ConstructorsList, constructor => Assert.Empty(constructor.ParametersList));
        Assert.NotEmpty(declared.OperatorsList);
    }
}