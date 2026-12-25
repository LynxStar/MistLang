using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class OperatorSelectionDecisionTests
{
    private readonly HandBuiltModel built = new();

    private ClassType Integer => built.Type("Int32");

    private ClassType Text => built.Type("String");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OperatorsEachBetterAtOneOperand_TieAndAreEachListedOnce(bool secondOnTheDerivedType)
    {
        var shape = HandBuiltModel.Class("Shape");
        var circle = HandBuiltModel.Class("Circle", shape);
        var exactRight = Declare(shape, OperatorKind.Plus, Text, shape, circle);
        var exactLeft = Declare(secondOnTheDerivedType ? circle : shape, OperatorKind.Plus, Text, circle, shape);

        var (selected, tied) = Select(OperatorKind.Plus, circle, circle);

        Assert.Null(selected);
        Assert.Equal(2, tied.Count);
        Assert.Contains(tied, candidate => ReferenceEquals(candidate.Declaration, exactRight));
        Assert.Contains(tied, candidate => ReferenceEquals(candidate.Declaration, exactLeft));
    }

    [Fact]
    public void ADeclarationFoundOnTwoConstructions_IsJudgedOnEach()
    {
        var label = HandBuiltModel.Class("Label");
        var tag = HandBuiltModel.Class("Tag", label);
        var held = new TypeParameter("T", 0, tag.Scope, tag);
        tag.TypeParametersList.Add(held);
        _ = Declare(tag, OperatorKind.Plus, held, label, built.Interner.GetOrCreateConstructedType(tag, [held]));
        var number = built.Interner.GetOrCreateConstructedType(tag, [Integer]);
        var word = built.Interner.GetOrCreateConstructedType(tag, [Text]);

        var endingInWord = Select(OperatorKind.Plus, number, word).Selected;
        var endingInNumber = Select(OperatorKind.Plus, word, number).Selected;

        Assert.Same(word, endingInWord?.Owner);
        Assert.Same(Text, endingInWord?.ReturnType);
        Assert.Same(number, endingInNumber?.Owner);
        Assert.Same(Integer, endingInNumber?.ReturnType);
    }

    [Fact]
    public void NegationAndSubtraction_AreToldApartByTheirOperandCount()
    {
        var money = HandBuiltModel.Struct("Money");
        var negate = Declare(money, OperatorKind.Minus, money, money);
        var subtract = Declare(money, OperatorKind.Minus, money, money, money);

        Assert.Same(negate, Select(OperatorKind.Minus, money).Selected?.Declaration);
        Assert.Same(subtract, Select(OperatorKind.Minus, money, money).Selected?.Declaration);
    }

    [Theory]
    [InlineData("Animal", true)]
    [InlineData("Dog", true)]
    [InlineData("Rock", false)]
    [InlineData("Costume", false)]
    public void AGenericOperator_CompetesOnlyWhereItsConstraintHolds(string operandName, bool constraintHolds)
    {
        var thing = HandBuiltModel.Class("Thing");
        var animal = HandBuiltModel.Class("Animal", thing);
        var costume = HandBuiltModel.Class("Costume", thing);
        _ = HandBuiltModel.Conversion(costume, costume, animal);
        var operand = new[] { animal, HandBuiltModel.Class("Dog", animal), HandBuiltModel.Class("Rock", thing), costume }
            .Single(type => type.Name == operandName);
        var bag = HandBuiltModel.Class("Bag");
        var forThings = Declare(bag, OperatorKind.Plus, Text, bag, thing);
        var forAnimals = DeclareGeneric(bag, item => (item, [bag, item]), animal);

        var selected = Select(OperatorKind.Plus, bag, operand).Selected;

        Assert.Same(constraintHolds ? forAnimals : forThings, selected?.Declaration);
        Assert.Same(constraintHolds ? operand : Text, selected?.ReturnType);
    }

    [Fact]
    public void AGenericOperatorWhoseConstraintFails_IsStillRefusedByTheOperatorRule()
    {
        var bag = HandBuiltModel.Class("Bag");
        _ = DeclareGeneric(bag, item => (item, [bag, item]), HandBuiltModel.Class("Animal"));

        Assert.Same(
            ProgramAnalysisDiagnostics.OperatorNotApplicable,
            OperatorDecision.Binary(BinaryOperatorKind.Add, bag, HandBuiltModel.Class("Rock"), type => built.Type(type.Name)));
    }

    [Fact]
    public void AGenericOperatorNoOperandTeaches_IsNotACandidate()
    {
        var bag = HandBuiltModel.Class("Bag");
        _ = DeclareGeneric(bag, item => (item, [bag, bag]));

        var (selected, tied) = Select(OperatorKind.Plus, bag, bag);

        Assert.Null(selected);
        Assert.Empty(tied);
    }

    [Fact]
    public void ANonGenericOperator_DoesNotSettleATieItsParametersLeaveOpen()
    {
        var money = HandBuiltModel.Struct("Money");
        var signed = Declare(money, OperatorKind.Plus, Text, money, built.Type("Int16"));
        var unsigned = DeclareGeneric(money, item => (Text, [item, built.Type("UInt32")]));

        var (selected, tied) = Select(OperatorKind.Plus, money, built.Type("Byte"));

        Assert.Null(selected);
        Assert.Equal(new[] { signed, unsigned }, tied.Select(candidate => candidate.Declaration));
    }

    [Fact]
    public void EqualityThroughConstraintsThatNameEachOther_FindsTheClassOperator()
    {
        var scope = new Scope(null);
        var entity = HandBuiltModel.Class("Entity");
        var equal = Declare(entity, OperatorKind.EqualEqual, built.Type("Boolean"), entity, entity);
        var first = new TypeParameter("T", 0, scope, null);
        var second = new TypeParameter("U", 1, scope, null);
        first.ConstraintsList.Add(new TypeConstraint(second));
        second.ConstraintsList.AddRange([new TypeConstraint(first), new TypeConstraint(entity)]);

        Assert.Same(equal, Select(OperatorKind.EqualEqual, first, first).Selected?.Declaration);
    }

    [Theory]
    [InlineData("number", true)]
    [InlineData("refined-number", true)]
    [InlineData("native-number", true)]
    [InlineData("unresolved", true)]
    [InlineData("text", false)]
    [InlineData("newtype", false)]
    [InlineData("enum", false)]
    [InlineData("union", false)]
    public void VariantsOfOneEnum_AreOrderedOnlyWhereItsUnderlyingTypeIsANumber(string shape, bool ordered)
    {
        var newtype = HandBuiltModel.Class("Num");
        newtype.CloneSource = Integer;
        newtype.CloneSourceType = Integer;
        _ = Declare(newtype, OperatorKind.LessThan, built.Type("Boolean"), newtype, newtype);
        IMistType underlying = shape switch
        {
            "number" => Integer,
            "refined-number" => HandBuiltModel.Refined(Integer),
            "native-number" => new StructType("IntPtr", "System", new Scope(null), null, null),
            "unresolved" => ErrorType.Instance,
            "text" => Text,
            "newtype" => newtype,
            "enum" => HandBuiltModel.Enum("Inner", Integer),
            "union" => new UnionType([Integer, Text]),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        var type = HandBuiltModel.Enum("Word", underlying);

        Assert.Same(ordered ? null : ProgramAnalysisDiagnostics.OperatorNotApplicable, judge(BinaryOperatorKind.LessThan));
        Assert.Same(ordered ? null : ProgramAnalysisDiagnostics.OperatorNotApplicable, judge(BinaryOperatorKind.GreaterThanOrEqual));
        Assert.Null(judge(BinaryOperatorKind.Equal));

        MistDiagnostic? judge(BinaryOperatorKind kind)
        {
            return OperatorDecision.Binary(kind, type, type, wellKnown => built.Type(wellKnown.Name));
        }
    }

    private (ClosedOperator? Selected, IReadOnlyList<ClosedOperator> Tied) Select(OperatorKind kind, params IMistType[] operands)
    {
        return OperatorSelection.Select(kind, operands, null, built.Interner);
    }

    private static Operator Declare(MemberType owner, OperatorKind kind, IMistType returns, params IMistType[] parameters)
    {
        var declared = new Operator(
            kind, returns, [.. parameters.Select((type, i) => new Parameter($"p{i}", type))], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            DeclarationNode = HandBuiltModel.Node(),
        };
        owner.OperatorsList.Add(declared);
        return declared;
    }

    private static Operator DeclareGeneric(
        MemberType owner, Func<TypeParameter, (IMistType Returns, IMistType[] Parameters)> signature, IMistType? constraint = null)
    {
        var item = new TypeParameter("T", 0, owner.Scope, null);
        if(constraint is not null)
        {
            item.ConstraintsList.Add(new TypeConstraint(constraint));
        }

        var (returns, parameters) = signature(item);
        var declared = Declare(owner, OperatorKind.Plus, returns, parameters);
        item.DeclaringMethod = declared;
        declared.TypeParametersList.Add(item);
        return declared;
    }
}