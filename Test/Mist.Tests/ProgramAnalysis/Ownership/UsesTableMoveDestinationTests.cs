using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.UsesFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableMoveDestinationTests
{
    private readonly StatementUsesFragments s = new();

    [Theory]
    [InlineData("return", "return", "from this member")]
    [InlineData("expression return", "return", "from this member")]
    [InlineData("local", "store", "in 'kept'")]
    [InlineData("pattern binding", "store", "in 'kept'")]
    [InlineData("deconstruction", "store", "in the deconstructed bindings")]
    [InlineData("field root", "store", "in 'Inner'")]
    [InlineData("property root", "store", "in 'Slot'")]
    [InlineData("field assignment", "store", "in 'g.Inner'")]
    [InlineData("field through call", "store", "in 'Inner'")]
    [InlineData("local assignment", "store", "in 'kept'")]
    [InlineData("compound assignment", "store", "in 'kept'")]
    [InlineData("replace", "store", "in 'g.Inner'")]
    [InlineData("initializer", "store", "in 'Inner'")]
    [InlineData("result", "store", "in a result")]
    [InlineData("tuple", "store", "in a tuple")]
    [InlineData("conversion", "store", "in the result of this conversion")]
    public void AConsumingRowCarriesItsDestination(string form, string action, string destination)
    {
        var u = s.U;
        var value = Ref(u.Local("value", u.F.Engine));
        var kept = u.Local("kept", u.F.Engine);
        var gauge = Ref(u.Local("g", u.Gauge));
        var field = OwnedSlotFragments.Access(gauge, u.Inner);
        var slot = u.Property(u.Gauge, "Slot", u.F.Engine, ThisTier.ReadonlyRef);
        var made = Call(u.Static("Make", u.F.Engine), null);
        var pattern = new TypeTestPattern(Node(), u.F.Engine, kept);
        var pair = new TupleDeconstructionStatement([kept, u.Local("index", u.F.Int32)], Ref(u.Local("pair", s.Pair)));
        var stored = new ObjectInitializerAssignment(Node(), u.Inner.Name, value, value.Type, member: new FieldResult(u.Inner, u.Gauge, []));
        var number = Literal(u.F.Int32, 1L);
        var root = u.View(value);
        var calls = form switch
        {
            "return" => s.At(FlowStepKind.Evaluate, new ReturnStatement(value, value.Type)),
            "expression return" => UsesTable.Of(new FlowStep(FlowStepKind.End, value), root with { Body = value, Returns = new BodyResult(value.Type, false) }),
            "local" => s.Declared(StatementUsesFragments.Declare(kept, value)),
            "pattern binding" => u.At(pattern, new IsPatternExpression(Node(), made, pattern, u.F.Model.Type("Boolean")), FlowStepKind.Bind),
            "deconstruction" => s.At(FlowStepKind.Introduce, pair, variable: kept),
            "field root" => UsesTable.Of(new FlowStep(FlowStepKind.End, value), root with { Initializes = u.Inner }),
            "property root" => UsesTable.Of(new FlowStep(FlowStepKind.End, value), root with { Initializes = slot }),
            "field assignment" => u.At(StoreFragments.Assign(field, value)),
            "field through call" => u.At(StoreFragments.Assign(OwnedSlotFragments.Access(Call(u.Static("MakeGauge", u.Gauge), null), u.Inner), value)),
            "local assignment" => u.At(StoreFragments.Assign(Ref(kept), value)),
            "compound assignment" => u.At(StoreFragments.Compound(Ref(kept), value)),
            "replace" => u.At(StoreFragments.Replace(field, value)),
            "initializer" => u.At(stored, New(u.Gauge, null, [], stored)),
            "result" => u.At(new ResultConstructionExpression(Node(), value, new ResultModel().Result(value.Type, u.Text), ResultCase.Success)),
            "tuple" => u.At(new TupleLiteralExpression(Node(), [value, number], [null, null], s.Pair)),
            _ => u.At(Conversion(u)),
        };

        var move = Assert.Single(calls.SelectMany(call => call.Uses), use => use.Action == UseAction.Move);

        Assert.Equal(new MoveDestination(action, destination), Assert.IsType<MoveDestination>(move.For));
    }

    private static CastExpression Conversion(UsesFragments u)
    {
        var type = Newtype("Edge", u.Blade);
        var conversion = new CastOperator(type, new Parameter("value", u.Blade), false, new MemberModifiers { IsStatic = true }) { CopiesClone = true };

        return new CastExpression(Node(), Ref(u.Local("blade", u.Blade)), type, [new ConversionFunction(conversion, u.Blade, type)], type);
    }
}