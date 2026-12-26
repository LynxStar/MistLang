using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Packed;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Packed;

public sealed class PackedComparisonTests
{
    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ANonBooleanComponentIsRefusedAtTheComparison(bool unequal)
    {
        var built = new HandBuiltModel();
        var component = Component(built, "Int32");
        var packed = Packed(component);
        var comparison = new BinaryExpression(HandBuiltModel.Node(10), HandBuiltModel.Literal(packed), unequal ? BinaryOperatorKind.NotEqual : BinaryOperatorKind.Equal,
            HandBuiltModel.Literal(packed), built.Type("Boolean"));

        var finding = Assert.Single(built.Analyze(new PackedStorageAnalyzer(), comparison));

        Assert.Equal(ProgramAnalysisDiagnostics.InvalidPackedStorage.Number, finding.Number);
        Assert.Contains("Boolean", finding.Message, StringComparison.Ordinal);
        Assert.Equal(10, Assert.IsType<SourceRange>(finding.Location).Offset);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadingAndWritingTheComponentDoesNotRequireEquality(bool read)
    {
        var built = new HandBuiltModel();
        var component = Component(built, "Int32");
        var packed = Packed(component);
        var field = packed.FieldsList[0];
        var access = new MemberAccessExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(packed), field.Name, component, member: new FieldResult(field, packed, []));
        Expression expression = read ? access : new AssignmentExpression(HandBuiltModel.Node(), access, HandBuiltModel.Literal(component), component);

        Assert.Empty(built.Analyze(new PackedStorageAnalyzer(), expression, [packed]));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Boolean")]
    [InlineData(null)]
    public void BooleanAndFieldwiseComponentEqualityRemainAccepted(string? result)
    {
        var built = new HandBuiltModel();
        var packed = Packed(Component(built, result));
        var comparison = new BinaryExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(packed), BinaryOperatorKind.Equal,
            HandBuiltModel.Literal(packed), built.Type("Boolean"));

        Assert.Empty(built.Analyze(new PackedStorageAnalyzer(), comparison));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("plain", true)]
    [InlineData("nested", true)]
    [InlineData("component operator", false)]
    [InlineData("whole operator", false)]
    [InlineData("inherited operator", true)]
    public void OnlyAnInvokedNonBooleanOperatorIsRefused(string kind, bool refused)
    {
        var built = new HandBuiltModel();
        var component = Component(built, "Int32");
        if(kind == "inherited operator")
        {
            var derived = HandBuiltModel.Struct("Derived");
            derived.BaseType = component;
            _ = GenericDefaultShapes.Slot(derived, "Value", component);
            component = derived;
        }

        var packed = Packed(component);
        if(kind is "nested" or "component operator")
        {
            packed = Packed(packed);
            if(kind == "component operator")
            {
                var inner = (StructType)packed.FieldsList[0].Type;
                inner.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, built.Type("Boolean"),
                    [new Parameter("left", inner), new Parameter("right", inner)], default)
                { DeclaringType = inner });
            }
        }
        else if(kind == "whole operator")
        {
            packed.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, built.Type("Boolean"),
                [new Parameter("left", packed), new Parameter("right", packed)], default)
            { DeclaringType = packed });
        }

        Assert.Equal(refused, PackedComparisons.Refusal(packed, built.Interner) is not null);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Boolean", false)]
    [InlineData("Int32", true)]
    public void AClosedGenericComponentUsesItsClosedOperatorResult(string result, bool refused)
    {
        var built = new HandBuiltModel();
        var component = HandBuiltModel.Struct("Component<>");
        var parameter = GenericDefaultShapes.Parameter(component);
        var open = new ConstructedType(component, [parameter]);
        component.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, parameter,
            [new Parameter("left", open), new Parameter("right", open)], default)
        { DeclaringType = component });
        var packed = Packed(new ConstructedType(component, [built.Type(result)]));

        Assert.Equal(refused, PackedComparisons.Refusal(packed, built.Interner) is not null);
    }

    private static StructType Component(HandBuiltModel built, string? result)
    {
        var component = HandBuiltModel.Struct("Component");
        if(result is not null)
        {
            component.OperatorsList.Add(new Operator(OperatorKind.EqualEqual, built.Type(result),
                [new Parameter("left", component), new Parameter("right", component)], default)
            { DeclaringType = component });
        }

        return component;
    }

    private static StructType Packed(IMistType component)
    {
        var packed = HandBuiltModel.Struct("Packet");
        var field = GenericDefaultShapes.Slot(packed, "Value", component);
        var region = new PackedRegion(HandBuiltModel.Node(), true, null, null);
        region.Entries.Add(new PackedEntry(field, 0, HandBuiltModel.Node()));
        packed.PackedRegions.Add(region);
        return packed;
    }
}