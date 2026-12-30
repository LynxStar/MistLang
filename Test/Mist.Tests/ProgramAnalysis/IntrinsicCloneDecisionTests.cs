using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class IntrinsicCloneDecisionTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void NumericCloneWidensToLong()
    {
        var built = new HandBuiltModel();
        var source = new StructType("Int32", "Standard", null, null, null);
        var age = HandBuiltModel.Struct("Age");
        age.CloneSource = source;
        age.CloneSourceType = source;
        _ = CloneFragments.CopyConversion(age, age, source, isImplicit: true);

        Assert.Null(Assignability.Judge(HandBuiltModel.Literal(age), built.Type("Int64"), built.Interner));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void StringCloneUnwrapsToString()
    {
        var built = new HandBuiltModel();
        var source = built.Type("String");
        var label = HandBuiltModel.Class("Label");
        label.CloneSource = source;
        label.CloneSourceType = source;
        _ = CloneFragments.CopyConversion(label, label, source, isImplicit: true);

        Assert.Null(Assignability.Judge(HandBuiltModel.Literal(label), source, built.Interner));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void NumericSiblingCanBeCast()
    {
        var built = new HandBuiltModel();
        var source = new StructType("Double", "Standard", null, null, null);
        var meters = HandBuiltModel.Struct("Meters");
        var feet = HandBuiltModel.Struct("Feet");
        meters.CloneSource = source;
        meters.CloneSourceType = source;
        feet.CloneSource = source;
        feet.CloneSourceType = source;
        var value = HandBuiltModel.Literal(feet);
        var entered = CloneFragments.CopyConversion(meters, source, meters, isImplicit: false);
        _ = CloneFragments.CopyConversion(feet, feet, source, isImplicit: true);
        var cast = new CastExpression(value.Node, value, meters, [new ConversionFunction(entered, source, meters)], meters);

        Assert.Null(CastAnalyzer.Judge(cast, built.Interner, CloneConversionRefusals.None));
    }

    [Fact]
    [Trait("Tier", "2")]
    public void ABareNumericCloneArrayNeedsNoInitializer()
    {
        var h = new HandBuiltRefinements();
        var source = new StructType("Double", "Standard", null, null, null)
        {
            Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsReadonly = true },
        };
        var meters = HandBuiltModel.Struct("Meters");
        meters.CloneSource = source;
        meters.CloneSourceType = source;
        meters.Modifiers = source.Modifiers;
        meters.FieldsList.Add(new Field("Value", source, default, DeclarationFragments.Public) { DeclaringType = meters });
        var array = (ConstructedType)h.Sequence(length: 3L);
        var distances = h.Built.Interner.GetOrCreateConstructedType(array.Definition, [meters, array.TypeArguments[1]]);
        var allocation = new ArrayCreationExpression(HandBuiltModel.Node(), meters, h.Literal(3L), distances);
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(new LocalVariable("distances", distances), allocation));

        Assert.Empty(h.Built.Analyze(new StampabilityAnalyzer(), body));
    }
}