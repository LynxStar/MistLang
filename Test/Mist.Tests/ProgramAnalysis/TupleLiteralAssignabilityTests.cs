using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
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
    [InlineData(true)]
    [InlineData(false)]
    public void DeconstructionSuppliesExpressionsForLiteralElements(bool literalInitializer)
    {
        var model = new HandBuiltModel();
        var number = HandBuiltModel.Literal(model.Type("Int32"), 1);
        var nested = Tuple(model, Local(model.Type("String")), number);
        var tuple = Tuple(model, nested, number);
        var initializer = literalInitializer ? (Expression)tuple : Local(tuple.Type);
        var target = new LocalVariable("pair", nested.Type) { DeclarationNode = HandBuiltModel.Node(20) };
        var statement = new TupleDeconstructionStatement([target, new LocalVariable("number", number.Type)], initializer);

        var site = ValueTargets.Of(statement, model.Interner).First();

        Assert.Same(literalInitializer ? nested : null, site.Value);
        Assert.Same(nested.Type, site.From);
        Assert.Same(target.Type, site.To);
        Assert.Same(target.DeclarationNode, site.At);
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

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ATotalCastUsesTheLiteralElements(bool isLiteral, bool compatibleElement)
    {
        var model = new HandBuiltModel();
        var owner = HandBuiltModel.Class("G");
        var bound = new TypeParameter("A", 0, owner.Scope, owner);
        var source = new TypeParameter("T", 1, owner.Scope, owner);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        var integer = model.Type("Int32");
        var other = compatibleElement ? integer : model.Type("String");
        var literal = Tuple(model, Local(source), Local(other));
        var target = model.Interner.GetOrCreateTupleType([bound, integer]);
        var operand = isLiteral ? (Expression)literal : Local(literal.Type);
        var cast = new CastExpression(HandBuiltModel.Node(), operand, target, [], target);

        Assert.Same(isLiteral && compatibleElement ? null : ProgramAnalysisDiagnostics.CastHasNoConversion,
            CastAnalyzer.Judge(cast, model.Interner, new Dictionary<CastOperator, ConversionRefusal>()));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0, true)]
    [InlineData(256, false)]
    public void ARefinedElementMustReachItsBase(int value, bool fits)
    {
        var types = new HandBuiltRefinements();
        var model = types.Built;
        var refined = types.Refine(model.Type("Byte"), ComparisonKind.GreaterThan, 0, "PositiveByte");
        var slot = model.Interner.GetOrCreateUnionType([refined, model.Type("String")]);
        var number = types.Literal(value);
        var literal = Tuple(model, number, types.Literal(1));
        var destination = model.Interner.GetOrCreateTupleType([slot, number.Type]);

        Assert.Same(fits ? null : ProgramAnalysisDiagnostics.NoImplicitConversion, Assignability.Judge(literal, destination, model.Interner));
    }

    [Fact]
    public void ANestedLiteralExposesTheElementThatOwesAProof()
    {
        var types = new HandBuiltRefinements();
        var model = types.Built;
        var refined = types.Refine(types.Int, ComparisonKind.GreaterThan, 0, "Positive");
        var uncheckedValue = types.Literal(-1);
        var alreadyProved = Local(refined);
        var nested = Tuple(model, alreadyProved, uncheckedValue);
        var literal = Tuple(model, nested, types.Literal(1));
        var nestedTarget = model.Interner.GetOrCreateTupleType([refined, refined]);
        var destination = model.Interner.GetOrCreateTupleType([nestedTarget, types.Int]);

        var site = Assert.Single(TupleRefinementSites.Of(literal, destination, model.Interner));

        Assert.Same(uncheckedValue, site.Element);
        Assert.Same(refined, site.Target);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void UnionEntryChoosesTheBestApplicableTupleConstituent(bool optional, bool competing)
    {
        var model = new HandBuiltModel();
        var owner = HandBuiltModel.Class("G");
        var bound = new TypeParameter("A", 0, owner.Scope, owner);
        var source = new TypeParameter("T", 1, owner.Scope, owner);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        var number = HandBuiltModel.Literal(model.Type("Int32"), 1);
        var literal = Tuple(model, Local(source), number);
        var tuple = model.Interner.GetOrCreateTupleType([bound, number.Type]);
        IMistType other = competing ? model.Interner.GetOrCreateTupleType([bound, model.Type("Int64")])
            : model.Type(optional ? "Void" : "String");
        var target = model.Interner.GetOrCreateUnionType([tuple, other]);

        Assert.Same(tuple, TupleLiteralConversion.Target(literal, target, model.Interner));
    }

    [Fact]
    public void UnionEntryRefusesEquallyGoodTupleConstituents()
    {
        var model = new HandBuiltModel();
        var owner = HandBuiltModel.Class("G");
        var bound = new TypeParameter("A", 0, owner.Scope, owner);
        var source = new TypeParameter("T", 1, owner.Scope, owner);
        source.ConstraintsList.Add(new TypeConstraint(bound));
        var number = HandBuiltModel.Literal(model.Type("Int32"), 1);
        var wider = model.Type("Int64");
        var pair = Tuple(model, number, number);
        var literal = Tuple(model, Local(source), pair);
        var first = model.Interner.GetOrCreateTupleType([bound, model.Interner.GetOrCreateTupleType([number.Type, wider])]);
        var second = model.Interner.GetOrCreateTupleType([bound, model.Interner.GetOrCreateTupleType([wider, number.Type])]);
        var target = model.Interner.GetOrCreateUnionType([first, second]);

        Assert.Null(TupleLiteralConversion.Target(literal, target, model.Interner));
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