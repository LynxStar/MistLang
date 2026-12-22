using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class CallableGetterDecisionTests
{
    private readonly CloneFragments f = new();

    [Theory]
    [InlineData(CarrierShape.Function, true)]
    [InlineData(CarrierShape.OptionalFunction, true)]
    [InlineData(CarrierShape.FunctionOrNumber, true)]
    [InlineData(CarrierShape.FunctionOrNumberOrVoid, true)]
    [InlineData(CarrierShape.TupleOfFunctionOrNumber, true)]
    [InlineData(CarrierShape.Number, false)]
    [InlineData(CarrierShape.OptionalNumber, false)]
    [InlineData(CarrierShape.NumberOrTupleOfNumbers, false)]
    public void AReadCarriesACallableWhenAnyConstituentCan(CarrierShape shape, bool carries)
    {
        var function = new FunctionType([], f.Int);
        var nothing = new StructType("Void", "Standard", null, null, null);
        IMistType type = shape switch
        {
            CarrierShape.Function => function,
            CarrierShape.OptionalFunction => Union(function, nothing),
            CarrierShape.FunctionOrNumber => Union(function, f.Int),
            CarrierShape.FunctionOrNumberOrVoid => Union(function, f.Int, nothing),
            CarrierShape.TupleOfFunctionOrNumber => new TupleType([f.Int, Union(function, f.Int)]),
            CarrierShape.OptionalNumber => Union(f.Int, nothing),
            CarrierShape.NumberOrTupleOfNumbers => Union(f.Int, new TupleType([f.Int, f.Int])),
            _ => f.Int,
        };

        Assert.Equal(carries, CallableGetter.CanCarry(type));
    }

    private IMistType Union(params IMistType[] constituents)
    {
        return f.Model.Interner.GetOrCreateUnionType(constituents);
    }

    public enum CarrierShape
    {
        Function,
        OptionalFunction,
        FunctionOrNumber,
        FunctionOrNumberOrVoid,
        TupleOfFunctionOrNumber,
        Number,
        OptionalNumber,
        NumberOrTupleOfNumbers,
    }
}