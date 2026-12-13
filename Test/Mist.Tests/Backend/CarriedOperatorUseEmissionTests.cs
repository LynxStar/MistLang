using Mist.Backends.CSharpTranspiler.Emitter;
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
        Assert.Contains("return global::MistIntrinsics.Number_op_Addition(a, b);", carrier, StringComparison.Ordinal);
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