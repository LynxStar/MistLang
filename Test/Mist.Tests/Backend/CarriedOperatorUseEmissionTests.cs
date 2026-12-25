using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class CarriedOperatorUseEmissionTests
{
    private readonly HandBuiltModel model = new();
    private readonly ClassType number;
    private readonly Operator plus;
    private readonly Operator minus;
    private readonly Operator negate;

    public CarriedOperatorUseEmissionTests()
    {
        number = HandBuiltModel.Class("Number");
        number.Modifiers = new MemberModifiers { IsIntrinsic = true };
        plus = Declare(OperatorKind.Plus, Return(Local("a")), number, number);
        minus = Declare(OperatorKind.Minus, Return(Local("a")), number, number);
        negate = Declare(OperatorKind.Minus, Return(Local("a")), number);
    }

    [Fact]
    public void NoHelperIsWrittenWhenNoEmittedCallNamesOne()
    {
        Assert.DoesNotContain("_op_", Carrier(), StringComparison.Ordinal);
    }

    [Fact]
    public void RepeatedCallsToOneOperatorDefineItOnce()
    {
        var carrier = Carrier(Binary(plus, Local("x"), Local("y")), Binary(plus, Local("y"), Local("x")));

        Assert.Equal(1, Definitions(carrier, "Number_op_Addition("));
        Assert.Equal(0, Definitions(carrier, "Number_op_Subtraction("));
    }

    [Fact]
    public void UnaryAndCompoundCallsRetainTheirOperators()
    {
        var total = new LocalVariable("total", number);
        var compound = new CompoundAssignmentExpression(
            HandBuiltModel.Node(), new LocalReferenceExpression(HandBuiltModel.Node(), total), BinaryOperatorKind.Add, Local("x"), number, plus, IncrementForm.None);
        var negated = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, Local("x"), number) { Operator = negate };

        var carrier = Carrier(compound, negated);

        Assert.Equal(1, Definitions(carrier, "Number_op_Addition(Number a, Number b)"));
        Assert.Equal(1, Definitions(carrier, "Number_op_Subtraction(Number a)"));
        Assert.Equal(0, Definitions(carrier, "Number_op_Subtraction(Number a, Number b)"));
    }

    [Fact]
    public void AHelperBodyRetainsTheOperatorsItCalls()
    {
        var times = Declare(OperatorKind.Star, Return(Binary(plus, Local("a"), Local("b"))), number, number);

        var carrier = Carrier(Binary(times, Local("x"), Local("y")));

        Assert.Equal(1, Definitions(carrier, "Number_op_Multiply("));
        Assert.Equal(1, Definitions(carrier, "Number_op_Addition("));
        Assert.Equal(0, Definitions(carrier, "Number_op_Subtraction("));
        Assert.Contains("return MistIntrinsics.Number_op_Addition(a, b);", carrier, StringComparison.Ordinal);
    }

    [Fact]
    public void AGenericOperatorIsDefinedOncePerSpecializationItsCallsName()
    {
        var generic = Declare(OperatorKind.Slash, Return(Local("a")), number, number);
        generic.TypeParametersList.Add(new TypeParameter("E", 0, number.Scope, null) { DeclaringMethod = generic });
        var text = model.Type("String");
        var integer = model.Type("Int32");

        var carrier = Carrier(
            Binary(generic, Local("x"), Local("y"), text), Binary(generic, Local("y"), Local("x"), text), Binary(generic, Local("x"), Local("x"), integer));

        Assert.Equal(1, Definitions(carrier, "Number_op_Division__Standard_String("));
        Assert.Equal(1, Definitions(carrier, "Number_op_Division__Standard_Int32("));
        Assert.Equal(2, Definitions(carrier, "Number_op_Division"));
    }

    [Fact]
    public void HelpersAreWrittenInDeclarationOrderWhateverOrderTheirCallsCame()
    {
        var carrier = Carrier(Binary(minus, Local("x"), Local("y")), Binary(plus, Local("x"), Local("y")));

        Assert.True(
            carrier.IndexOf("Number_op_Addition(", StringComparison.Ordinal) < carrier.IndexOf("Number_op_Subtraction(", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("owned class", "ref (new Engine[] { operand })[0]")]
    [InlineData("readonly owned struct", "ref (new Point[] { operand })[0]")]
    [InlineData("primitive", "ref (new int[] { operand })[0]")]
    [InlineData("owned struct", "ref operand")]
    [InlineData("linear struct", "ref operand")]
    public void AnOpenBorrowUsesTheSameArgumentInAnOperatorAndACall(string shape, string expected)
    {
        var operandType = shape == "primitive" ? model.Type("Int32") : LendingConventionTests.Type(shape);
        var parameter = LendingConventionTests.Declared(LendingConventionTests.Type("owned type parameter"), "borrowed");
        var operand = CloneFragments.Ref(new LocalVariable("operand", operandType));
        var op = new Operator(OperatorKind.Minus, number, [parameter], new MemberModifiers { IsStatic = true }) { DeclaringType = HandBuiltModel.Class("Operations") };
        var unary = new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.Negate, operand, number)
        {
            Operator = op,
            ParameterTypes = [operandType],
        };
        var cast = new CastOperator(number, parameter, false, op.Modifiers) { DeclaringType = op.DeclaringType };
        var integer = model.Type("Int32");
        var update = new Operator(OperatorKind.Plus, operandType, [parameter, new Parameter("step", integer)], op.Modifiers) { DeclaringType = op.DeclaringType };
        var compound = new CompoundAssignmentExpression(HandBuiltModel.Node(), operand, BinaryOperatorKind.Add,
            HandBuiltModel.Literal(integer, 1L), operandType, update, IncrementForm.None)
        {
            ParameterTypes = [operandType, integer],
        };
        var diagnostics = new DiagnosticBag();
        var arguments = new CSharpWriter();

        BodyEmitter.EmitArguments([operand], [parameter], [operandType], arguments, diagnostics);
        var emittedOperator = CarriedOperator.Call(unary, diagnostics);
        var emittedCast = CastLowering.LocationCall(cast, operand, operandType, number, TypeSubstitution.Empty, diagnostics);
        var emittedCompound = CarriedOperator.Call(compound, "prepared", diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Equal(expected, arguments.ToString());
        Assert.EndsWith($"({expected})", emittedOperator, StringComparison.Ordinal);
        Assert.EndsWith($"({expected})", emittedCast, StringComparison.Ordinal);
        Assert.EndsWith($"({expected.Replace("operand", "prepared", StringComparison.Ordinal)}, 1)", emittedCompound, StringComparison.Ordinal);
    }

    private string Carrier(params Expression[] calls)
    {
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();

        using var uses = CarriedOperatorUses.Enter();
        BodyEmitter.ResetTemporaries();

        foreach(var call in calls)
        {
            _ = BodyEmitter.Render(call, diagnostics);
        }

        IntrinsicMemberEmitter.Emit([number], writer, diagnostics);

        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }

    private static int Definitions(string carrier, string signature)
    {
        return carrier.Split("public static Number " + signature).Length - 1;
    }

    private Operator Declare(OperatorKind kind, Statement body, params IMistType[] parameters)
    {
        var names = new[] { "a", "b" };
        var declared = new Operator(
            kind, number, [.. parameters.Select((type, index) => new Parameter(names[index], type))], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = number,
            Body = HandBuiltModel.Block(body),
        };
        number.OperatorsList.Add(declared);
        return declared;
    }

    private ReturnStatement Return(Expression value)
    {
        return new ReturnStatement(value, number);
    }

    private LocalReferenceExpression Local(string name)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, number));
    }

    private BinaryExpression Binary(Operator op, Expression left, Expression right, params IMistType[] typeArguments)
    {
        return new BinaryExpression(HandBuiltModel.Node(), left, BinaryOperatorKind.Add, right, number)
        {
            Operator = op,
            OperatorClosing = TypeSubstitution.ForMethod(op, typeArguments),
        };
    }
}