using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LendFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefAliasRefusalTests
{
    private readonly UsesFragments f = new();

    [Theory]
    [InlineData(false, "value")]
    [InlineData(true, "owner.Inner")]
    public void ABareRefLocalIsRefusedWhereItAliasesOwningStorage(bool field, string place)
    {
        var box = f.F.Engine;
        var owner = new LocalVariable(field ? "owner" : "value", field ? f.Gauge : box);
        var alias = new LocalVariable("alias", box) { IsRef = true };
        var source = field ? (Expression)Access(Ref(owner), f.Inner, 37) : Ref(owner, 37);
        var body = HandBuiltModel.Block(Declare(owner, UsesFragments.New(owner.Type, null, [])), Declare(alias, source));

        AssertRefusal(Assert.Single(Analyze(body)), place);
    }

    [Theory]
    [InlineData(false, false, "owner.V")]
    [InlineData(false, true, "owner.V")]
    [InlineData(true, false, "owner.Item2")]
    public void AWritableAliasOfACopyableSlotIsRefusedBeforeItCanSurviveAMove(bool element, bool byCall, string place)
    {
        var integer = f.F.Int32;
        var pair = OwnedSlotFragments.Tuple(f.Gauge, integer);
        Expression initial = element
            ? OwnedSlotFragments.Literal(pair, Fresh(f.Gauge), HandBuiltModel.Literal(integer, 1L))
            : Fresh(f.Gauge);
        var owner = new LocalVariable("owner", initial.Type) { Ownership = OwnershipKind.Owned };
        var alias = new LocalVariable("alias", integer) { IsRef = true };
        var slot = Access(Ref(owner), element ? pair.PositionalFields[1] : f.V, 37);
        var take = f.Static("Take", f.F.Void, UsesFragments.Taking("owned", owner.Type));
        Statement move = byCall
            ? Run(Call(take, null, 41, Ref(owner, 41)))
            : Declare(new LocalVariable("next", owner.Type) { Ownership = OwnershipKind.Owned }, Ref(owner, 41));
        var write = Run(StoreFragments.Assign(Ref(alias, 45), HandBuiltModel.Literal(integer, 9L)));
        var body = HandBuiltModel.Block(Declare(owner, initial), Declare(alias, slot), move, write);

        AssertRefusal(Assert.Single(Analyze(body)), place);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AReadonlyFieldViewPreventsAMoveThroughTheEndOfItsScope(bool scopeEndsBeforeMove)
    {
        var integer = f.F.Int32;
        var owner = new LocalVariable("owner", f.Gauge) { Ownership = OwnershipKind.Owned };
        var alias = new LocalVariable("alias", integer) { IsRef = true, IsReadonly = true };
        var view = Declare(alias, Access(Ref(owner), f.V, 37));
        var read = Run(Call(f.Static("Read", f.F.Void, new Parameter("value", integer)), null, 39, Ref(alias, 39)));
        var take = Run(Call(f.Static("Take", f.F.Void, UsesFragments.Taking("owned", owner.Type)), null, 41, Ref(owner, 41)));
        var declare = Declare(owner, Fresh(f.Gauge));
        var body = scopeEndsBeforeMove
            ? HandBuiltModel.Block(declare, HandBuiltModel.Block(view, read), take)
            : HandBuiltModel.Block(declare, view, read, take);
        var diagnostics = Analyze(body);

        if(scopeEndsBeforeMove)
        {
            Assert.Empty(diagnostics);
            return;
        }

        var diagnostic = Assert.Single(diagnostics);
        Assert.Same(ProgramAnalysisDiagnostics.LeaseViolation, diagnostic.Descriptor);
        Assert.Equal(41, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Fact]
    public void AWritableArrayElementAliasSurvivesPassingAnOrdinaryArrayByValue()
    {
        var integer = f.F.Int32;
        var model = f.F.Model;
        var array = model.Interner.GetOrCreateConstructedType(model.Type("Array<,>"), [integer, model.Interner.GetOrCreateUnknownValue(integer)]);
        var owner = new LocalVariable("items", array);
        var alias = new LocalVariable("alias", integer) { IsRef = true };
        var slot = new IndexExpression(HandBuiltModel.Node(37), Ref(owner), HandBuiltModel.Literal(integer, 0L), integer);
        var use = f.Static("Use", f.F.Void, new Parameter("items", array));
        var body = HandBuiltModel.Block(
            Declare(owner, new ArrayCreationExpression(HandBuiltModel.Node(), integer, HandBuiltModel.Literal(integer, 1L), array)),
            Declare(alias, slot),
            Run(Call(use, null, 41, Ref(owner, 41))),
            Run(StoreFragments.Assign(Ref(alias, 45), HandBuiltModel.Literal(integer, 9L))));

        Assert.Empty(Analyze(body));
    }

    [Theory]
    [InlineData("implicit", "Inner")]
    [InlineData("explicit", "this.Inner")]
    [InlineData("parameter", "owner.Inner")]
    [InlineData("copyable", "this.V")]
    public void ARefResultCannotExposeAnOwnedValuesField(string receiver, string place)
    {
        var host = f.Gauge;
        var owner = Parameter("owner", host, Tier("borrowed"));
        Expression value = receiver switch
        {
            "implicit" => new FieldReferenceExpression(HandBuiltModel.Node(37), f.Inner),
            "parameter" => Access(Ref(owner), f.Inner, 37),
            "copyable" => Access(new ThisExpression(HandBuiltModel.Node(), host), f.V, 37),
            _ => Access(new ThisExpression(HandBuiltModel.Node(), host), f.Inner, 37),
        };
        var body = HandBuiltModel.Block(new ReturnStatement(value, value.Type, isRef: true));
        var method = new Method("Get", value.Type, receiver == "parameter" ? [owner.Parameter!] : [],
            new MemberModifiers { IsRef = true, IsStatic = receiver == "parameter" })
        {
            DeclaringType = host,
            DeclaredThisTier = receiver == "parameter" ? null : ThisTier.ReadonlyRef,
            Body = body,
        };

        AssertRefusal(Assert.Single(Analyze(body, method)), place);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAliasOfOrdinaryStorageCanStillBePassedByRef(bool field)
    {
        var ordinary = HandBuiltModel.Class("Ordinary");
        var owner = new LocalVariable("owner", ordinary);
        var slot = Member(ordinary, "Slot", f.F.Int32);
        var scalar = new LocalVariable("value", f.F.Int32);
        var alias = new LocalVariable("alias", f.F.Int32) { IsRef = true };
        var use = f.Static("Use", f.F.Int32, new Parameter("value", f.F.Int32, Tier("ref")));
        var source = field ? (Expression)Access(Ref(owner), slot) : Ref(scalar);
        var body = HandBuiltModel.Block(Declare(owner, Fresh(ordinary)), Declare(scalar, HandBuiltModel.Literal(f.F.Int32, 0L)),
            Declare(alias, source), Run(Call(use, null, 0, Ref(alias))));

        Assert.Empty(Analyze(body));
    }

    private IReadOnlyList<Diagnostic> Analyze(Block body, Method? member = null)
    {
        return f.F.Model.Analyze(new OwnershipCheckAnalyzer(), body, [.. f.F.Types, f.Gauge], member?.DeclaringType, member);
    }

    private static void AssertRefusal(Diagnostic diagnostic, string place)
    {
        Assert.Equal("MIST0614", diagnostic.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains(place, diagnostic.Message, StringComparison.Ordinal);
    }
}