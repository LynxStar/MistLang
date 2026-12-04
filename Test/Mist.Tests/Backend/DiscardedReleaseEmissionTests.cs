using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DiscardedReleaseEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("class", "local")]
    [InlineData("class", "field")]
    [InlineData("struct", "local")]
    [InlineData("struct", "field")]
    [InlineData("relevant", "element")]
    public void APlanMarkedReplaceReleasesTheReturnedValueOnce(string shape, string slot)
    {
        var relevant = shape == "relevant";
        var type = f.DisciplinedValue(relevant ? "class" : shape, relevant ? SubstructuralDiscipline.Relevant : SubstructuralDiscipline.Linear);
        var field = new Field("slot", type, OwnershipKind.Owned, default) { DeclaringType = f.Sink };
        var array = new ConstructedType(f.Model.Type("Array<,>"), [type]);
        Expression target = slot switch
        {
            "field" => new FieldReferenceExpression(HandBuiltModel.Node(), field),
            "element" => new IndexExpression(HandBuiltModel.Node(), Ref(f.Local("slots", array)), HandBuiltModel.Literal(f.Int32, 0), type),
            _ => Ref(f.Local("slot", type)),
        };
        var replace = new ReplaceExpression(HandBuiltModel.Node(), target, Fresh(type), type);
        var statement = Run(replace);
        var plan = new LifetimePlan(new Dictionary<LocalVariable, LocalDeclarationStatement>());
        plan.DiscardAt(statement);
        using var active = LifetimeLowering.Enter(plan);

        var emitted = Emitted(HandBuiltModel.Block(statement));

        Assert.StartsWith("MistOwnership.Ended(MistExchange.Replace", emitted);
        var storage = slot switch
        {
            "field" => "this.slot",
            "element" => "slots[0]",
            _ => "slot",
        };
        Assert.Contains($"ref {storage}", emitted);
        Assert.EndsWith(".Drop(); });", emitted);
        Assert.Equal(2, emitted.Split(".Drop()", StringSplitOptions.None).Length);
    }
}