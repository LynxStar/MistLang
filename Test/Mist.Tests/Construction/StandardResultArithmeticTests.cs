// Selection is run over the Result operators the real Standard numeric types declare: the error type an
// arithmetic expression has is decided by which declarations the library carries, which no hand-built
// operator can stand in for.

using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Tests.Construction;

[Trait("Tier", "4")]
public sealed class StandardResultArithmeticTests(StandardResultArithmeticFixture fixture) : IClassFixture<StandardResultArithmeticFixture>
{
    private static readonly string[] Numerics =
        ["Byte", "SByte", "Int16", "UInt16", "Int32", "UInt32", "Int64", "UInt64", "Single", "Double", "Decimal"];

    [Theory]
    [InlineData("Int32", "Plus", "Exception", "-", "Exception")]
    [InlineData("Int32", "Plus", "-", "MessageError", "MessageError")]
    [InlineData("Int32", "Plus", "MessageError", "DivisionError", "DivisionError|MessageError")]
    [InlineData("Int32", "Minus", "Error", "DivisionError", "DivisionError|Error")]
    [InlineData("Int32", "Slash", "MessageError", "-", "DivisionError|MessageError")]
    [InlineData("Int32", "Slash", "Error", "-", "Error")]
    [InlineData("Int32", "Modulo", "Error", "Error", "Error")]
    [InlineData("Byte", "Modulo", "-", "MessageError", "DivisionError|MessageError")]
    [InlineData("Double", "Slash", "MessageError", "-", "MessageError")]
    [InlineData("Decimal", "Plus", "Exception", "-", "Exception")]
    [InlineData("Decimal", "Plus", "MessageError", "-", "Exception|MessageError")]
    [InlineData("Decimal", "Plus", "Error", "-", "Error")]
    public void AnArithmeticResultHasTheErrorsItsOperandsAndItsOperationCanProduce(
        string numeric, string operation, string left, string right, string expected)
    {
        var selected = fixture.Select(numeric, Enum.Parse<OperatorKind>(operation), left, right);

        Assert.NotNull(selected);
        Assert.Equal(expected, StandardResultArithmeticFixture.Errors(selected.ReturnType));
        Assert.Same(fixture.Numeric(numeric), ResultTypes.Of(selected.ReturnType)!.Success);
    }

    [Fact]
    public void AnOperationAddingNoFailureKeepsItsOperandErrorInEveryNumericFamily()
    {
        foreach(var (numeric, operation) in Numerics.SelectMany(
            numeric => new[] { OperatorKind.Plus, OperatorKind.Minus, OperatorKind.Star }.Select(operation => (numeric, operation))))
        {
            var native = StandardResultArithmeticFixture.Errors(
                fixture.Numeric(numeric).OperatorsList.Single(op => op.Kind == operation && op.Modifiers.IsIntrinsic && !op.IsUnary).ReturnType);

            foreach(var (left, right) in new[] { ("Exception", "-"), ("-", "MessageError"), ("MessageError", "MessageError") })
            {
                var operand = left == "-" ? right : left;
                var expected = native.Length == 0 || native == operand ? operand : string.Join("|", new[] { native, operand }.Order(StringComparer.Ordinal));

                Assert.Equal(expected, StandardResultArithmeticFixture.Errors(fixture.Select(numeric, operation, left, right)!.ReturnType));
            }
        }
    }

    [Theory]
    [InlineData("True", true)]
    [InlineData("False", false)]
    public void StandardNamesEachBooleanLiteralRefinement(string name, bool literal)
    {
        var refined = Assert.IsType<RefinedType>(fixture.Aliased(name));

        Assert.Same(fixture.Numeric("Boolean"), refined.BaseType);
        Assert.Equal(literal, Assert.IsType<LiteralExpression>(Assert.IsType<ComparisonPattern>(refined.Predicate).Bound).Value);
    }

    [Fact]
    public void AConcreteCompositionNeverChangesAnOperandError()
    {
        var concrete = Numerics.SelectMany(numeric => fixture.Numeric(numeric).OperatorsList)
            .Where(op => !op.Modifiers.IsIntrinsic && op.TypeParametersList.Count == 0)
            .ToList();

        Assert.NotEmpty(concrete);
        Assert.All(concrete, op =>
        {
            var errors = op.ParametersList.Select(parameter => ResultTypes.Of(parameter.Type)?.Error).OfType<IMistType>()
                .Append(ResultTypes.Of(op.ReturnType)!.Error)
                .Select(error => error.FullyQualifiedName)
                .Distinct()
                .ToList();

            Assert.Equal(["Standard.Error"], errors);
        });
    }
}

public sealed class StandardResultArithmeticFixture
{
    private readonly ProgramModelClass model = StandardModelProbe.Build("", out _, """
        public readonly struct MessageError : IError
        {
            public string Message { get; }

            public MessageError(string message) { Message = message; }
        }
        """);

    internal ConcreteType Numeric(string name)
    {
        return Assert.IsAssignableFrom<ConcreteType>(model.TypesByFQN["Standard." + name]);
    }

    internal IMistType? Aliased(string name)
    {
        return Assert.IsType<TypeAlias>(model.TypesByFQN["Standard." + name]).AliasedType;
    }

    internal ClosedOperator? Select(string numeric, OperatorKind operation, string left, string right)
    {
        return OperatorSelection.Select(operation, [Operand(numeric, left), Operand(numeric, right)], null, model.TypeInterner).Selected;
    }

    internal static string Errors(IMistType type)
    {
        return ResultTypes.Of(type)?.Error switch
        {
            null => "",
            UnionType union => string.Join("|", union.Constituents.Select(Short).Order(StringComparer.Ordinal)),
            var error => Short(error),
        };
    }

    private IMistType Operand(string numeric, string error)
    {
        var payload = Numeric(numeric);

        if(error == "-")
        {
            return payload;
        }

        var result = ResultTypes.Of(Numeric("Decimal").OperatorsList.First(op => op.Kind == OperatorKind.Plus).ReturnType)!;
        var failure = error == "Exception" ? result.Error : model.TypesByFQN[(error == "MessageError" ? "Probe." : "Standard.") + error];

        return model.TypeInterner.GetOrCreateConstructedType(result.Type.Definition, [payload, failure]);
    }

    private static string Short(IMistType type)
    {
        return type.FullyQualifiedName[(type.FullyQualifiedName.LastIndexOf('.') + 1)..];
    }
}