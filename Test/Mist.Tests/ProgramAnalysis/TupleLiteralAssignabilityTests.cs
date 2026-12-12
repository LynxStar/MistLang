using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "1")]
public sealed class TupleLiteralAssignabilityTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AConstrainedElementConvertsToItsBound(bool transitive, bool nested)
    {
        var model = new HandBuiltModel();
        var owner = HandBuiltModel.Class("G");
        var target = new TypeParameter("A", 0, owner.Scope, owner);
        var source = new TypeParameter("T", 1, owner.Scope, owner);
        var bound = transitive ? new TypeParameter("B", 2, owner.Scope, owner) : target;
        if(transitive)
        {
            bound.ConstraintsList.Add(new TypeConstraint(target));
        }

        source.ConstraintsList.Add(new TypeConstraint(bound));
        var number = HandBuiltModel.Literal(model.Type("Int32"), 1);
        var literal = Tuple(model, Local(source), number);
        var slot = model.Interner.GetOrCreateTupleType([target, number.Type]);
        var value = nested ? Tuple(model, literal, number) : literal;
        var destination = nested ? model.Interner.GetOrCreateTupleType([slot, number.Type]) : slot;

        Assert.Null(Assignability.Judge(value, destination, model.Interner));
        Assert.Same(ProgramAnalysisDiagnostics.NoImplicitConversion, Assignability.Judge(Local(value.Type), destination, model.Interner));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(256, false)]
    public void EachElementUsesItsOwnConversion(int number, bool fits)
    {
        var model = new HandBuiltModel();
        var baseType = HandBuiltModel.Class("Base");
        var derived = HandBuiltModel.Class("Derived", baseType);
        var literal = Tuple(model, Local(derived), HandBuiltModel.Literal(model.Type("Int32"), number));
        var destination = new NamedTupleType(model.Interner.GetOrCreateTupleType([baseType, model.Type("Byte")]), ["item", "count"]);

        Assert.Same(fits ? null : ProgramAnalysisDiagnostics.NoImplicitConversion, Assignability.Judge(literal, destination, model.Interner));
    }

    [Fact]
    public void AConstraintDoesNotConvertAnElementToAnUnrelatedType()
    {
        var model = new HandBuiltModel();
        var owner = HandBuiltModel.Class("G");
        var bound = HandBuiltModel.Class("Base");
        var source = new TypeParameter("T", 0, owner.Scope, owner);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        var number = HandBuiltModel.Literal(model.Type("Int32"), 1);
        var literal = Tuple(model, Local(source), number);
        var destination = model.Interner.GetOrCreateTupleType([HandBuiltModel.Class("Derived", bound), number.Type]);

        Assert.Same(ProgramAnalysisDiagnostics.NoImplicitConversion, Assignability.Judge(literal, destination, model.Interner));
    }

    [Fact]
    public void AConstantInRangeDoesNotEstablishARefinement()
    {
        var model = new HandBuiltModel();
        var refined = HandBuiltModel.Refined(model.Type("Byte"), "RefinedByte");
        var slot = model.Interner.GetOrCreateUnionType([refined, model.Type("String")]);
        var number = HandBuiltModel.Literal(model.Type("Int32"), 1);
        var literal = Tuple(model, number, number);
        var destination = model.Interner.GetOrCreateTupleType([slot, number.Type]);

        Assert.Same(ProgramAnalysisDiagnostics.NoImplicitConversion, Assignability.Judge(literal, destination, model.Interner));
    }

    private static LocalReferenceExpression Local(IMistType type)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", type));
    }

    private static TupleLiteralExpression Tuple(HandBuiltModel model, Expression first, Expression second)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), [first, second], [null, null],
            model.Interner.GetOrCreateTupleType([first.Type, second.Type]));
    }
}