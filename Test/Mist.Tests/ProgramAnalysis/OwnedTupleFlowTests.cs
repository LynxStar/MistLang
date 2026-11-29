using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirements 4.4 and 10.5 over hand-built bodies: a tuple literal that is built moves each owned value
/// it holds, one taken apart where it is written moves through its targets, and a tuple taken apart otherwise is
/// consumed whole. A place moves once per statement.
/// </summary>
[Trait("Tier", "2")]
public sealed class OwnedTupleFlowTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("declaration")]
    [InlineData("owned argument")]
    [InlineData("borrowed argument")]
    public void ATupleLiteralMovesTheOwnedValueItHolds(string destination)
    {
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var pair = Tuple(f.Engine, f.Int32);
        var literal = Literal(pair, Ref(e), One());
        Statement built = destination switch
        {
            "declaration" => Declare(new LocalVariable("t", pair) { InfersOwnership = true }, literal),
            "owned argument" => Run(Pass(Static("Hold", f.Void, Declared("t", pair, OwnershipKind.Owned)), literal)),
            _ => Run(Pass(Static("Look", f.Void, Declared("t", pair, OwnershipKind.Borrowed)), literal)),
        };

        var found = Analyze(Declare(e, New(f.Engine)), built, Run(Pass(Keep(), Ref(e, 37))));

        Assert.Equal(["MIST0227"], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Theory]
    [InlineData("a lease", true)]
    [InlineData("a clone of a lease", false)]
    [InlineData("a construction", false)]
    public void AnOwnedTupleElementMustBeOwned(string element, bool refused)
    {
        var b = Bound(Declared("b", f.Engine, OwnershipKind.Borrowed));
        f.Engine.MethodsList.Add(new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine });
        Expression value = element switch
        {
            "a lease" => Ref(b, 37),
            "a clone of a lease" => new CloneExpression(HandBuiltModel.Node(37), Ref(b)),
            _ => New(f.Engine),
        };

        var found = Analyze(Declare(new LocalVariable("t", Tuple(f.Engine, f.Int32)) { InfersOwnership = true }, Literal(Tuple(f.Engine, f.Int32), value, One())));

        Assert.Equal(refused ? ["MIST0264"] : [], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.True(!refused || found[0].Message.Contains("an owned tuple", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("a built tuple")]
    [InlineData("a deconstruction declaration")]
    [InlineData("a deconstructing assignment")]
    public void TwoMovesOfOnePlaceInOneStatementAreOneUseAfterMove(string statement)
    {
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var both = Tuple(f.Engine, f.Engine);
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var y = Local("y", f.Engine, OwnershipKind.Owned);
        Statement[] moving = statement switch
        {
            "a built tuple" => [Run(Pass(Static("Hold", f.Void, Declared("t", both, OwnershipKind.Owned)), Literal(both, Ref(e), Ref(e, 37))))],
            "a deconstruction declaration" => [new TupleDeconstructionStatement([x, y], Literal(both, Ref(e), Ref(e, 37)))],
            _ => [Declare(x, New(f.Engine)), Declare(y, New(f.Engine)), Run(Assign(Literal(both, Ref(x), Ref(y)), Literal(both, Ref(e), Ref(e, 37))))],
        };

        var found = Analyze([Declare(e, New(f.Engine)), .. moving]);

        Assert.Equal(["MIST0227"], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Equal(37, Assert.IsType<SourceRange>(found[0].Location).Offset);
    }

    [Fact]
    public void ADeconstructingSwapLeavesBothLive()
    {
        var a = Local("a", f.Engine, OwnershipKind.Owned);
        var b = Local("b", f.Engine, OwnershipKind.Owned);
        var both = Tuple(f.Engine, f.Engine);
        var keep = Keep();

        Assert.Empty(Analyze(
            Declare(a, New(f.Engine)), Declare(b, New(f.Engine)), Run(Assign(Literal(both, Ref(a), Ref(b)), Literal(both, Ref(b), Ref(a)))),
            Run(Pass(keep, Ref(a))), Run(Pass(keep, Ref(b)))));
    }

    [Theory]
    [InlineData("declaration")]
    [InlineData("assignment")]
    public void ADeconstructionConsumesATupleItTakesApartOnce(string form)
    {
        var pairType = Tuple(f.Engine, f.Int32);
        var pair = Local("pair", pairType, OwnershipKind.Owned);
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var n = Local("n", f.Int32);
        Statement[] split = form == "declaration"
            ? [new TupleDeconstructionStatement([x, n], Ref(pair))]
            : [Declare(x, New(f.Engine)), Declare(n, One()), Run(Assign(Literal(pairType, Ref(x), Ref(n)), Ref(pair)))];

        var found = Analyze([Declare(pair, Literal(pairType, New(f.Engine), One())), .. split, Run(Pass(Static("Hold", f.Void, Declared("t", pairType, OwnershipKind.Owned)), Ref(pair, 37)))]);

        Assert.Equal(["MIST0227"], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Contains("'pair'", found[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ALeaseCannotBeTakenApart()
    {
        var pairType = Tuple(f.Engine, f.Int32);
        var pair = Bound(Declared("pair", pairType, OwnershipKind.Borrowed));

        var found = Analyze(new TupleDeconstructionStatement([Local("x", f.Engine), Local("n", f.Int32)], Ref(pair, 37)));

        Assert.Equal(["MIST0264"], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Contains("the deconstruction that takes it apart", found[0].Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(OwnershipKind.Owned, true)]
    [InlineData(OwnershipKind.Borrowed, false)]
    [InlineData(OwnershipKind.Frozen, false)]
    public void ASpreadConsumesItsTupleOnlyWhereASlotKeepsWhatItIsGiven(OwnershipKind slot, bool consumed)
    {
        var pairType = Tuple(f.Engine, f.Int32);
        var pair = Local("pair", pairType, OwnershipKind.Owned);
        var take = Static("Take", f.Void, Declared("e", f.Engine, slot), Declared("n", f.Int32, OwnershipKind.Unrestricted));
        var first = Ref(pair);
        var second = Ref(pair);

        var found = Analyze(
            Declare(pair, Literal(pairType, New(f.Engine), One())),
            Run(Pass(take, Spread(first, 1, f.Engine), Spread(first, 2, f.Int32))),
            Run(Pass(take, Spread(second, 1, f.Engine), Spread(second, 2, f.Int32))));

        Assert.Equal(consumed ? ["MIST0227"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Fact]
    public void AnUnclonedLeaseSpreadIntoAnOwnedSlotIsRefusedOnce()
    {
        var pairType = Tuple(f.Engine, f.Engine);
        var pair = Bound(Declared("pair", pairType, OwnershipKind.Borrowed));
        var take = Static("Take", f.Void, Declared("a", f.Engine, OwnershipKind.Owned), Declared("b", f.Engine, OwnershipKind.Borrowed));
        var operand = Ref(pair, 37);

        var found = Analyze(Run(Pass(take, Spread(operand, 1, f.Engine), Spread(operand, 2, f.Engine))));

        Assert.Equal(["MIST0264"], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Contains("the call its spread fills", found[0].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ADeconstructionTargetDeclaredInALoopIsFreshEachIteration()
    {
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        var n = Local("n", f.Int32);
        var loop = new WhileStatement(One(), HandBuiltModel.Block(
            new TupleDeconstructionStatement([x, n], Literal(Tuple(f.Engine, f.Int32), New(f.Engine), One())), Run(Pass(Keep(), Ref(x, 37)))));

        Assert.Empty(Analyze(loop));
    }

    [Theory]
    [InlineData("a tuple literal", 1)]
    [InlineData("a split tuple literal", 0)]
    [InlineData("a literal a written declaration refuses", 1)]
    [InlineData("a typed local", 2)]
    [InlineData("an argument to a Mist parameter of the tuple type", 1)]
    [InlineData("an argument to a constructor parameter of the tuple type", 1)]
    [InlineData("an argument to a .NET parameter of the tuple type", 1)]
    [InlineData("an argument to a generic parameter", 1)]
    [InlineData("a lambda's return", 1)]
    [InlineData("a return in a local function with no tier position", 2)]
    public void ATupleHoldingALinearValueIsRefusedWhereItWouldExist(string site, int reports)
    {
        var ticketed = Tuple(f.Int32, f.Ticket);
        var literal = Literal(ticketed, One(), New(f.Ticket));

        var found = f.Model.Analyze(new TupleDisciplineAnalyzer(), HandBuiltModel.Block(Holding(site, ticketed, literal)));

        Assert.Equal(Enumerable.Repeat("MIST0567", reports), found.Select(diagnostic => diagnostic.Number.Value));
        var holder = site switch
        {
            "a typed local" => "local 't'",
            "a return in a local function with no tier position" => "the result of 'Make'",
            _ => "a tuple literal",
        };
        Assert.True(reports == 0 || found[0].Message.Contains(holder, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("affine", "a tuple literal")]
    [InlineData("relevant", "a tuple literal")]
    [InlineData("relevant", "an argument to a generic parameter")]
    [InlineData("relevant", "a lambda's return")]
    [InlineData("relevant", "a local function's return")]
    public void ATupleHoldingAnAffineOrRelevantValueIsRefused(string discipline, string site)
    {
        var held = discipline == "affine" ? f.Pass : Class("Note", new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant });
        var tuple = Tuple(f.Int32, held);

        var found = f.Model.Analyze(new TupleDisciplineAnalyzer(), HandBuiltModel.Block(Holding(site, tuple, Literal(tuple, One(), New(held)))));

        Assert.Equal(Enumerable.Repeat("MIST0567", site == "a local function's return" ? 2 : 1), found.Select(diagnostic => diagnostic.Number.Value));
        Assert.Contains(found, diagnostic => diagnostic.Message.Contains($"whose discipline is {discipline} in a tuple literal", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("parameter", "parameter 't'")]
    [InlineData("result", "the result of 'Make'")]
    [InlineData("cast result", "the result of 'explicit operator")]
    [InlineData("unmarked result", "the result of 'Make'")]
    public void ADeclarationWritingATupleWithALinearMemberIsRefusedOnceForTheTuple(string site, string holder)
    {
        var ticketed = Tuple(f.Int32, f.Ticket);
        var at = HandBuiltModel.Node(37);
        var declared = site switch
        {
            "parameter" => new Method("Make", f.Void, [Declared("t", ticketed, OwnershipKind.Owned)], DeclarationFragments.Public) { DeclaringType = f.Engine, DeclarationNode = at },
            "result" => new Method("Make", ticketed, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine, DeclarationNode = at },
            "cast result" => new CastOperator(ticketed, Declared("v", f.Engine, OwnershipKind.Owned), false, DeclarationFragments.Public with { IsStatic = true, IsOwned = true })
            {
                DeclaringType = f.Engine,
                DeclarationNode = at,
            },
            _ => new Method("Make", ticketed, [], DeclarationFragments.Public) { DeclaringType = f.Engine, DeclarationNode = at },
        };
        if(declared is CastOperator cast)
        {
            f.Engine.CastOperatorsList.Add(cast);
        }
        else
        {
            f.Engine.MethodsList.Add(declared);
        }

        var found = Assert.Single([.. f.Model.Analyze(new TupleDisciplineAnalyzer(), types: [f.Engine]), .. f.Model.Analyze(new DeclarationTierAnalyzer(), types: [f.Engine])]);

        Assert.Equal("MIST0567", found.Number.Value);
        Assert.Contains($"whose discipline is linear in {holder}", found.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ATupleLiteralItsTypeRefusesStillMovesWhatItHolds()
    {
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var counter = Local("c", f.Counter);
        var mixed = Tuple(f.Engine, f.Counter);

        var found = Analyze(
            Declare(e, New(f.Engine)), Declare(counter, New(f.Counter)), Declare(new LocalVariable("t", mixed), Literal(mixed, Ref(e), Ref(counter))),
            Run(Pass(Keep(), Ref(e))));

        Assert.Equal(["MIST0227"], found.Select(diagnostic => diagnostic.Number.Value));
    }

    private Statement Holding(string site, TupleType tuple, TupleLiteralExpression literal)
    {
        var function = f.Model.Interner.GetOrCreateFunctionType([], tuple);

        switch(site)
        {
            case "a split tuple literal":
                return new TupleDeconstructionStatement([Local("n", f.Int32), Local("t", tuple.ElementTypes[1])], literal);
            case "a literal a written declaration refuses":
                return new ReturnStatement(literal, tuple);
            case "a typed local":
                return Declare(new LocalVariable("t", tuple) { DeclarationNode = DeclarationFragments.At<TypedVariableDeclarationVariableDeclarationStatementNode>(37) }, literal);
            case "an argument to a Mist parameter of the tuple type":
                return Run(Pass(Static("Hold", f.Void, Declared("t", tuple, OwnershipKind.Owned)), literal));
            case "an argument to a constructor parameter of the tuple type":
                var constructor = new Constructor("Engine", f.Engine, [Declared("t", tuple, OwnershipKind.Owned)], DeclarationFragments.Public) { DeclaringType = f.Engine };
                return Run(new NewExpression(HandBuiltModel.Node(), f.Engine, [literal], constructor, [], [tuple]));
            case "an argument to a .NET parameter of the tuple type":
                return Run(Pass(new Method("Hold", f.Void, [Parameter("t", tuple, OwnershipKind.Unrestricted)], new MemberModifiers { IsStatic = true, IsClrProjected = true }), literal));
            case "an argument to a generic parameter":
                var identity = new Method("Id", f.Void, [], new MemberModifiers { IsStatic = true, Accessibility = Accessibility.Public }) { Scope = new Scope(null) };
                identity.ParametersList.Add(Declared("x", DeclarationFragments.Parameter(identity, identity.Scope, "T"), OwnershipKind.Unrestricted));
                return Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), identity), [literal], f.Void, identity, [tuple]));
            case "a lambda's return":
                return Run(new LambdaExpression(HandBuiltModel.Node(), [], null, HandBuiltModel.Block(new ReturnStatement(literal, tuple)), false, function));
            case "a local function's return" or "a return in a local function with no tier position":
                return new LocalFunctionStatement(new Method("Make", tuple, [], DeclarationFragments.Public)
                {
                    Body = HandBuiltModel.Block(new ReturnStatement(literal, tuple)),
                    DeclarationNode = HandBuiltModel.Node(37),
                }, []);
            default:
                return Declare(new LocalVariable("t", tuple) { InfersOwnership = true }, literal);
        }
    }

    private IReadOnlyList<Diagnostic> Analyze(params Statement[] statements)
    {
        return f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(statements));
    }

    private Method Keep()
    {
        return Static("Keep", f.Void, Declared("e", f.Engine, OwnershipKind.Owned));
    }

    private LiteralExpression One()
    {
        return HandBuiltModel.Literal(f.Int32, 1L);
    }

    private static MemberAccessExpression Spread(Expression operand, int item, IMistType type)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(90), operand, $"Item{item}", type);
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }

    private static Parameter Declared(string name, IMistType type, OwnershipKind ownership)
    {
        return new Parameter(name, type, new ParameterModifier(false, false, ownership)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(37) };
    }
}