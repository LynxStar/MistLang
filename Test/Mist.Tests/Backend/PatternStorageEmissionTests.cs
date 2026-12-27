using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class PatternStorageEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Fact]
    public void ForeachPatternBorrowsFromTheWritableIterationLocal()
    {
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var optional = f.Model.Interner.GetOrCreateUnionType([gauge, f.Void]);
        var item = f.Local("item", optional);
        var payload = f.Local("payload", gauge, OwnershipKind.Borrowed);
        var items = f.Local("items", SizedSequenceTypes.ArrayOf(optional, 2));
        var pattern = new TypeTestPattern(HandBuiltModel.Node(), gauge, payload);
        var branch = MatchAndRead(Ref(item), pattern, payload);
        var loop = new ForEachStatement(item, Ref(items), HandBuiltModel.Block(branch));

        using var active = LifetimeLowering.Enter(LifetimePlan.Empty);
        var emitted = Emitted(HandBuiltModel.Block(loop));

        Assert.Matches(@"foreach \(Gauge\? (\S+) in items\)\s*\{\s*Gauge\? item = \1;", emitted);
        Assert.Contains("ref Gauge payload = ref MistOwnership.PresentPayload(ref item)[0];", emitted);
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed, false, "t.Item1")]
    [InlineData(OwnershipKind.Borrowed, true, "t.Item1.Item1")]
    [InlineData(OwnershipKind.Unrestricted, false, "payload")]
    public void PositionalPatternUsesTupleStorageOnlyWhenLent(OwnershipKind ownership, bool nested, string receiver)
    {
        var node = HandBuiltModel.Node();
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var payload = f.Local("payload", gauge);
        var inner = f.Model.Interner.GetOrCreateTupleType([gauge, f.Int32]);
        var ignore = new CatchAllPattern(node, f.Int32, null);
        var typeTest = new TypeTestPattern(node, gauge, payload);
        var first = new TuplePattern(node, [typeTest, ignore], inner, null, null);
        var outer = f.Model.Interner.GetOrCreateTupleType([inner, f.Int32]);
        var pattern = nested ? new TuplePattern(node, [first, ignore], outer, null, null) : first;
        var source = f.Local("t", pattern.NarrowedType, ownership);
        var emitted = EmitMatch(Ref(source), pattern, payload);

        Assert.Contains(ownership == OwnershipKind.Borrowed ? "Gauge _" : "Gauge payload", emitted);
        Assert.Contains($"return {receiver}.Rpm;", emitted);
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed, "Gauge _", "MistOwnership.PresentPayload(ref t.Item1)[0].Item1")]
    [InlineData(OwnershipKind.Unrestricted, "Gauge payload", "payload")]
    public void NestedPositionalPatternUsesThePresentTupleStorageOnlyWhenLent(
        OwnershipKind ownership, string designation, string receiver)
    {
        var node = HandBuiltModel.Node();
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var payload = f.Local("payload", gauge);
        var inner = f.Model.Interner.GetOrCreateTupleType([gauge, f.Int32]);
        var optional = f.Model.Interner.GetOrCreateUnionType([inner, f.Void]);
        var outer = f.Model.Interner.GetOrCreateTupleType([optional, f.Int32]);
        var ignore = new CatchAllPattern(node, f.Int32, null);
        var nested = new TuplePattern(node, [new TypeTestPattern(node, gauge, payload), ignore], inner, null, null);
        var pattern = new TuplePattern(node, [nested, ignore], outer, null, null);
        var source = f.Local("t", outer, ownership);
        var emitted = EmitMatch(Ref(source), pattern, payload);

        Assert.Contains($"if (t is (({designation}, var _), var _))", emitted);
        Assert.Contains($"return {receiver}.Rpm;", emitted);
    }

    [Theory]
    [InlineData(OwnershipKind.Borrowed, false, "Gauge _", "t.Item1.Item1")]
    [InlineData(OwnershipKind.Borrowed, true, "Gauge _", "MistOwnership.PresentPayload(ref t.Item1)[0].Item1")]
    [InlineData(OwnershipKind.Unrestricted, false, "Gauge payload", "payload")]
    public void PositionalPatternOnTupleMemberUsesLenderStorage(
        OwnershipKind ownership, bool optional, string designation, string receiver)
    {
        var node = HandBuiltModel.Node();
        var gauge = HandBuiltModel.OwnedStruct("Gauge");
        var payload = f.Local("payload", gauge);
        var inner = f.Model.Interner.GetOrCreateTupleType([gauge, f.Int32]);
        var memberType = optional ? f.Model.Interner.GetOrCreateUnionType([inner, f.Void]) : inner;
        var outer = f.Model.Interner.GetOrCreateTupleType([memberType, f.Int32]);
        var field = outer.PositionalFields[0];
        var member = new MemberAccessExpression(node, Ref(f.Local("t", outer, ownership)), field.Name, memberType,
            member: new FieldResult(field, outer, []));
        var ignore = new CatchAllPattern(node, f.Int32, null);
        var pattern = new TuplePattern(node, [new TypeTestPattern(node, gauge, payload), ignore], inner, null, null);
        var emitted = EmitMatch(member, pattern, payload);

        Assert.Contains($"if (t.Item1 is ({designation}, var _))", emitted);
        Assert.Contains($"return {receiver}.Rpm;", emitted);
    }

    private string EmitMatch(Expression source, TuplePattern pattern, LocalVariable payload)
    {
        var branch = MatchAndRead(source, pattern, payload);
        var plan = new LifetimePlan(new FlowGraphs(), new Dictionary<LocalVariable, LocalDeclarationStatement>())
        {
            Tiers = new LocalTiers(local => ReferenceEquals(local, payload) ? Holder.Borrowed : null, _ => null),
        };

        using var active = LifetimeLowering.Enter(plan);
        return Emitted(HandBuiltModel.Block(branch));
    }

    private IfStatement MatchAndRead(Expression source, Pattern pattern, LocalVariable payload)
    {
        var test = new IsPatternExpression(HandBuiltModel.Node(), source, pattern, f.Boolean);
        var read = new MemberAccessExpression(HandBuiltModel.Node(), Ref(payload), "Rpm", f.Int32);
        return new IfStatement(test, HandBuiltModel.Block(Return(read)), null);
    }
}