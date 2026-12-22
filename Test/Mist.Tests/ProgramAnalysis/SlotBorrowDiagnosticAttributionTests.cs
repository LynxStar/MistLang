using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class SlotBorrowDiagnosticAttributionTests
{
    private readonly OwnedSlotFragments fragments = new();

    [Theory]
    [InlineData("local", "pet")]
    [InlineData("field", "Resident")]
    [InlineData("nested-local", "rig.First.Resident")]
    [InlineData("nested-this", "this.First.Resident")]
    public void ARefusedSlotBorrowNamesTheLocationAndBothTypesAtTheArgument(string shape, string expectedName)
    {
        var resident = Hold(fragments.Engine, "Resident", fragments.Dog);
        Expression argument = shape switch
        {
            "local" => new LocalReferenceExpression(HandBuiltModel.Node(37), Local("pet", fragments.Dog, OwnershipKind.Owned)),
            "field" => new FieldReferenceExpression(HandBuiltModel.Node(37), resident),
            "nested-local" => NestedLocation(new LocalReferenceExpression(HandBuiltModel.Node(8), Local("rig", fragments.Rig, OwnershipKind.Owned)), resident),
            "nested-this" => NestedLocation(new ThisExpression(HandBuiltModel.Node(8), fragments.Rig), resident),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        var owner = shape == "field" ? fragments.Engine : fragments.Rig;
        var finding = Assert.Single(fragments.Model.Analyze(new AssignabilityAnalyzer(),
            new ExpressionStatement(Call(argument, fragments.Animal)), owner: owner));

        Assert.Equal("MIST0577", finding.Number.Value);
        var range = Assert.IsType<SourceRange>(finding.Location);
        Assert.Equal("hand-built.mist", range.Path);
        Assert.Equal(37, range.Offset);
        Assert.Equal(1, range.Length);
        Assert.Equal<SlotValue>(
            [
                new NameValue(expectedName),
                new TypeValue("<synthetic>:Probe.Dog", "Dog"),
                new NameValue("replacement"),
                new TypeValue("<synthetic>:Probe.Animal", "Animal"),
            ],
            finding.Arguments);
    }

    [Fact]
    public void TheSameNestedLocationCanBeLentToAnExactlyMatchingParameter()
    {
        var resident = Hold(fragments.Engine, "Resident", fragments.Dog);
        var argument = NestedLocation(new LocalReferenceExpression(HandBuiltModel.Node(8), Local("rig", fragments.Rig, OwnershipKind.Owned)), resident);

        Assert.Empty(fragments.Model.Analyze(new AssignabilityAnalyzer(), new ExpressionStatement(Call(argument, fragments.Dog)), owner: fragments.Rig));
    }

    private MemberAccessExpression NestedLocation(Expression receiver, Field field)
    {
        var first = new MemberAccessExpression(HandBuiltModel.Node(15), receiver, "First", fragments.Engine,
            member: new FieldResult(fragments.First, fragments.Rig, []));
        return new MemberAccessExpression(HandBuiltModel.Node(37), first, field.Name, field.Type,
            member: new FieldResult(field, fragments.Engine, []));
    }

    private InvocationExpression Call(Expression argument, IMistType parameterType)
    {
        var modifier = new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref);
        var rotate = Static("Rotate", fragments.Void, new Parameter("replacement", parameterType, modifier));
        return new InvocationExpression(HandBuiltModel.Node(2), new MethodReferenceExpression(HandBuiltModel.Node(2), rotate),
            [argument], rotate.ReturnType, rotate, [parameterType])
        {
            WrittenRef = [true],
        };
    }
}