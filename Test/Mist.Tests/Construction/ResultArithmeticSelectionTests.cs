using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class ResultArithmeticSelectionTests
{
    [Fact]
    public void CompatibleDistinctErrorsCloseTheDeclaredOperator()
    {
        var f = new Fixture();
        var selected = OperatorSelection.Select(OperatorKind.Plus,
            [f.Shapes.Result(f.Integer, f.Error), f.Shapes.Result(f.Integer, f.Division)], null, f.Shapes.Built.Interner).Selected;

        Assert.NotNull(selected);
        Assert.Same(f.Generic, selected.Declaration);
        Assert.Same(f.Error, ResultTypes.Of(selected.ReturnType)!.Error);
        Assert.Same(f.Division, selected.Closing.Apply(f.Generic.TypeParametersList[1], f.Shapes.Built.Interner));
    }

    [Fact]
    public void ACustomErrorComposesWithoutResultVariance()
    {
        var f = new Fixture();
        var custom = HandBuiltModel.Class("CustomError", f.Error);
        var selected = OperatorSelection.Select(OperatorKind.Plus,
            [f.Shapes.Result(f.Integer, custom), f.Shapes.Result(f.Integer, f.Division)], null, f.Shapes.Built.Interner).Selected;

        Assert.NotNull(selected);
        Assert.Same(f.Generic, selected.Declaration);
        Assert.False(ResultTypes.Fits(f.Shapes.Result(f.Integer, custom), f.Shapes.Result(f.Integer, f.Error), f.Shapes.Built.Interner));
    }

    [Fact]
    public void AnErrorUnionClosesAnOrdinaryGenericSignature()
    {
        var f = new Fixture();
        var custom = HandBuiltModel.Class("CustomError", f.Error);
        var errors = f.Shapes.Built.Interner.GetOrCreateUnionType([custom, f.Division]);
        Assert.NotNull(OperatorSelection.Select(OperatorKind.Plus,
            [f.Shapes.Result(f.Integer, errors), f.Shapes.Result(f.Integer, f.Division)], null, f.Shapes.Built.Interner).Selected);
    }

    [Fact]
    public void DistinctErrorDomainsCanBeRetainedByADeclaredGenericContract()
    {
        var f = new Fixture();
        var unrelated = HandBuiltModel.Class("Unrelated");
        var selected = OperatorSelection.Select(OperatorKind.Plus,
            [f.Shapes.Result(f.Integer, unrelated), f.Shapes.Result(f.Integer, f.Division)], null, f.Shapes.Built.Interner).Selected;

        Assert.NotNull(selected);
    }

    [Fact]
    public void BareValuesDoNotSelectCompositionThroughPayloadConstruction()
    {
        var f = new Fixture();
        Assert.Null(OperatorSelection.Select(OperatorKind.Plus, [f.Integer, f.Integer], null, f.Shapes.Built.Interner).Selected);
    }

    [Fact]
    public void AnExactNativeErrorOverloadWinsOverGenericComposition()
    {
        var f = new Fixture();
        var type = f.Shapes.Result(f.Integer, f.Division);
        var precise = new Operator(OperatorKind.Plus, type, [new Parameter("a", type), new Parameter("b", type)],
            new MemberModifiers { IsStatic = true })
        { DeclaringType = f.Integer };
        f.Integer.OperatorsList.Add(precise);
        Assert.Same(precise, OperatorSelection.Select(OperatorKind.Plus, [type, type], null, f.Shapes.Built.Interner).Selected!.Declaration);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UserOperatorsOnEitherOperandKeepTheirResultParameters(bool resultOnRight)
    {
        var f = new Fixture();
        var weight = HandBuiltModel.Class("Weight");
        var result = f.Shapes.Result(f.Integer, f.Division);
        var operands = resultOnRight ? new IMistType[] { weight, result } : new IMistType[] { result, weight };
        var declared = new Operator(OperatorKind.Plus, f.Integer,
            [new Parameter("a", operands[0]), new Parameter("b", operands[1])], new MemberModifiers { IsStatic = true })
        { DeclaringType = weight };
        weight.OperatorsList.Add(declared);

        Assert.Same(declared, OperatorSelection.Select(OperatorKind.Plus, operands, null, f.Shapes.Built.Interner).Selected?.Declaration);
    }

    [Theory]
    [InlineData("Int32", "Plus", "Exception", "-", "Exception")]
    [InlineData("Int32", "Plus", "-", "MessageError", "MessageError")]
    [InlineData("Int32", "Plus", "MessageError", "DivisionError", "DivisionError|MessageError")]
    [InlineData("Int32", "Minus", "Error", "DivisionError", "DivisionError|Error")]
    [InlineData("Int32", "Slash", "Error", "-", "Error")]
    [InlineData("Int32", "Modulo", "Error", "Error", "Error")]
    [InlineData("Byte", "Modulo", "-", "MessageError", "DivisionError|MessageError")]
    [InlineData("Double", "Slash", "MessageError", "-", "MessageError")]
    [InlineData("Decimal", "Plus", "Exception", "-", "Exception")]
    [InlineData("Decimal", "Plus", "Error", "-", "Error")]
    public void AnArithmeticResultHasTheErrorsItsOperandsAndItsOperationCanProduce(
        string numeric, string operation, string left, string right, string expected)
    {
        var shapes = new ResultModel();
        var payload = shapes.Built.Type(numeric);
        var kind = Enum.Parse<OperatorKind>(operation);
        var contract = new AbstractType("IError", "Standard", payload.Scope, null, null);
        var error = new StructType("Error", "Standard", payload.Scope, null, null);
        var division = new StructType("DivisionError", "Standard", payload.Scope, null, null);
        var message = HandBuiltModel.Struct("MessageError");
        var exception = new ClassType("Exception", "System", payload.Scope, null, null);
        error.BaseAbstractTypes.Add(contract);
        division.BaseAbstractTypes.Add(contract);
        message.BaseAbstractTypes.Add(contract);
        _ = HandBuiltModel.Conversion(error, exception, error);
        _ = HandBuiltModel.Conversion(error, division, error);
        IMistType? nativeFailure = numeric == "Decimal" ? exception
            : numeric != "Double" && kind is OperatorKind.Slash or OperatorKind.Modulo ? division
            : null;
        IMistType argument(string name)
        {
            return name switch
            {
                "-" => payload,
                "Exception" => shapes.Result(payload, exception),
                "MessageError" => shapes.Result(payload, message),
                "DivisionError" => shapes.Result(payload, division),
                "Error" => shapes.Result(payload, error),
                _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
            };
        }

        AddArithmeticOperator(shapes, payload, kind, leftResult: false, rightResult: false, nativeFailure, error, concrete: false);
        foreach(var (leftResult, rightResult) in new[] { (true, false), (false, true), (true, true) })
        {
            AddArithmeticOperator(shapes, payload, kind, leftResult, rightResult, nativeFailure, error, concrete: false);
            if(nativeFailure is not null)
            {
                AddArithmeticOperator(shapes, payload, kind, leftResult, rightResult, nativeFailure, error, concrete: true);
            }
        }

        var selected = OperatorSelection.Select(kind, [argument(left), argument(right)], null, shapes.Built.Interner).Selected;

        Assert.NotNull(selected);
        Assert.Equal(expected, StandardResultArithmeticFixture.Errors(selected.ReturnType));
        Assert.Same(payload, ResultTypes.Of(selected.ReturnType)!.Success);
    }

    private static void AddArithmeticOperator(
        ResultModel shapes, ClassType payload, OperatorKind kind, bool leftResult, bool rightResult,
        IMistType? nativeFailure, IMistType concreteFailure, bool concrete)
    {
        var parameters = new List<TypeParameter>();
        IMistType parameterError(string name)
        {
            if(concrete)
            {
                return concreteFailure;
            }

            var parameter = new TypeParameter(name, parameters.Count, payload.Scope, null);
            parameters.Add(parameter);
            return parameter;
        }

        var failures = new List<IMistType>();
        if(nativeFailure is not null)
        {
            failures.Add(nativeFailure);
        }

        IMistType operand(bool result, string slot)
        {
            if(!result)
            {
                return payload;
            }

            var failure = parameterError(slot);
            failures.Add(failure);
            return shapes.Result(payload, failure);
        }

        var left = operand(leftResult, "E");
        var right = operand(rightResult, "F");
        IMistType returns = failures.Count == 0 ? payload
            : shapes.Result(payload, concrete ? concreteFailure : shapes.Built.Interner.GetOrCreateUnionType(failures));
        var symbol = kind switch
        {
            OperatorKind.Plus => "+",
            OperatorKind.Minus => "-",
            OperatorKind.Slash => "/",
            OperatorKind.Modulo => "%",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
        var syntax = ParsedSyntax.Parse($"public static int operator {symbol}(int a, int b) {{ return a; }}",
            MistParser.WithPositions.ParseOperatorDeclaration);
        var op = new Operator(kind, returns, [new Parameter("a", left), new Parameter("b", right)],
            DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = payload,
            DeclarationNode = syntax,
        };
        foreach(var parameter in parameters)
        {
            parameter.DeclaringMethod = op;
            op.TypeParametersList.Add(parameter);
        }

        payload.OperatorsList.Add(op);
    }

    private sealed class Fixture
    {
        public ResultModel Shapes { get; } = new();
        public ClassType Integer => (ClassType)Shapes.Integer;
        public ClassType Error { get; }
        public ClassType Division { get; }
        public Operator Generic { get; }

        public Fixture()
        {
            Error = HandBuiltModel.Class("Error");
            Division = HandBuiltModel.Class("DivisionError", Error);
            Generic = new Operator(OperatorKind.Plus, Shapes.Result(Integer, Error), [], new MemberModifiers { IsStatic = true })
            {
                DeclaringType = Integer,
                DeclarationNode = HandBuiltModel.Node(),
            };
            var left = new TypeParameter("E", 0, Integer.Scope, null) { DeclaringMethod = Generic };
            var right = new TypeParameter("F", 1, Integer.Scope, null) { DeclaringMethod = Generic };
            Generic.TypeParametersList.AddRange([left, right]);
            Generic.ParametersList.AddRange([
                new Parameter("a", Shapes.Result(Integer, left)), new Parameter("b", Shapes.Result(Integer, right)),
            ]);
            Integer.OperatorsList.Add(Generic);
        }
    }
}