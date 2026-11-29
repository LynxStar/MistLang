using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 9.1 at each kind of use that takes a value owned: the move out of a field is the one
/// complaint, whatever other ownership rule also walks the body.
/// </summary>
[Trait("Tier", "2")]
public sealed class SlotMoveSiteTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("an owned binding", "move out of")]
    [InlineData("an owned parameter", "pass on")]
    [InlineData("a consuming receiver", "consume")]
    [InlineData("an explicit drop", "consume")]
    [InlineData("an owned field", "move out of")]
    [InlineData("a replace", "move out of")]
    [InlineData("an owned tuple", "put in a tuple")]
    public void AnOwnedValueTakenOutOfAFieldIsOneMoveOutOfIt(string use, string action)
    {
        var take = Static("Take", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var burn = f.Method(f.Engine, "Burn", ThisTier.Owned);
        var drop = f.Method(f.Engine, "Drop", null);
        var pair = Tuple(f.Engine, f.Int32);
        var field = Access(This(f.Rig), f.First, 37);
        Statement statement = use switch
        {
            "an owned binding" => Declare(Local("x", f.Engine, OwnershipKind.Owned), field),
            "an owned parameter" => Run(Call(take, field)),
            "a consuming receiver" => Run(CallOn(field, burn)),
            "an explicit drop" => Run(CallOn(field, drop)),
            "an owned field" => Run(Assign(Access(This(f.Rig), f.Second), field)),
            "a replace" => Run(new ReplaceExpression(HandBuiltModel.Node(), Access(This(f.Rig), f.Second), field, f.Engine)),
            _ => Declare(Local("t", pair, OwnershipKind.Owned), Literal(pair, field, HandBuiltModel.Literal(f.Int32, 1L))),
        };
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, statement);

        var refused = Assert.Single(Ownership(member));

        Assert.Equal("MIST0584", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
        Assert.StartsWith($"Cannot {action} 'this.First'", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOwnedValueReturnedOutOfAFieldIsOneMoveOutOfIt()
    {
        var give = new Method("Give", f.Engine, [], DeclarationFragments.Public with { IsOwned = true })
        {
            DeclaringType = f.Rig,
            DeclaredThisTier = ThisTier.Borrowed,
            Body = DeclarationFragments.Returning(Access(This(f.Rig), f.First, 37)),
        };
        f.Rig.MethodsList.Add(give);

        var refused = Assert.Single(Ownership(give));

        Assert.Equal("MIST0584", refused.Number.Value);
        Assert.StartsWith("Cannot return 'this.First'", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ALinearTypesOwnDropConsumesTheFieldsItDeclares()
    {
        var take = Static("Take", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var drop = f.Body(f.Rig, "Drop", null, Run(Call(take, Access(This(f.Rig), f.First))));

        Assert.Empty(Ownership(drop));
    }

    [Fact]
    public void ALocalFunctionInTheOwnDropIsNoPartOfIt()
    {
        var take = Static("Take", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var inner = new Method("Inner", f.Void, [], default) { Body = HandBuiltModel.Block(Run(Call(take, Access(This(f.Rig), f.First, 37)))) };
        var drop = f.Body(f.Rig, "Drop", null, new LocalFunctionStatement(inner, []));

        var refused = Assert.Single(Ownership(drop));

        Assert.Equal("MIST0584", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Theory]
    [InlineData("a lend")]
    [InlineData("a take")]
    [InlineData("a swap")]
    [InlineData("an explicit clone")]
    public void WhatLeavesTheFieldFilledIsNoMoveOutOfIt(string use)
    {
        var look = Static("Look", f.Void, Parameter("e", f.Engine, OwnershipKind.Frozen));
        var take = Static("Take", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var clone = new Method("Clone", f.Engine, [], DeclarationFragments.Public with { IsOwned = true }) { DeclaringType = f.Engine };
        f.Engine.MethodsList.Add(clone);
        var optional = new UnionType([f.Engine, f.Void]);
        var slot = Hold(f.Rig, "Spare", optional);
        Statement statement = use switch
        {
            "a lend" => Run(Call(look, Access(This(f.Rig), f.First))),
            "a take" => Declare(Local("x", optional, OwnershipKind.Owned),
                new ReplaceExpression(HandBuiltModel.Node(), Access(This(f.Rig), slot), new DefaultExpression(HandBuiltModel.Node(), optional), optional, isTake: true)),
            "a swap" => Run(new SwapExpression(HandBuiltModel.Node(), Access(This(f.Rig), f.First), Access(This(f.Rig), f.Second), f.Void)),
            _ => Run(Call(take, CallOn(Access(This(f.Rig), f.First), clone))),
        };
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, statement);

        Assert.Empty(Ownership(member));
    }

    [Theory]
    [InlineData("a second move", "MIST0227")]
    [InlineData("a read after the move", "MIST0227")]
    [InlineData("a move inside a loop", "MIST0228")]
    public void AFieldTheOwnDropConsumesIsGoneForTheRestOfIt(string shape, string number)
    {
        var take = Static("Take", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        Statement[] statements = shape switch
        {
            "a second move" => [Run(Call(take, Access(This(f.Rig), f.First))), Run(Call(take, Access(This(f.Rig), f.First, 37)))],
            "a read after the move" => [Run(Call(take, Access(This(f.Rig), f.First))), Declare(Local("n", f.Int32), Access(Access(This(f.Rig), f.First, 37), f.Rpm))],
            _ => [new WhileStatement(Ref(Local("go", f.Model.Type("Boolean"))), HandBuiltModel.Block(Run(Call(take, Access(This(f.Rig), f.First, 37)))))],
        };
        var drop = f.Body(f.Rig, "Drop", null, statements);

        var refused = Assert.Single(Ownership(drop));

        Assert.Equal(number, refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Theory]
    [InlineData("a coalesce")]
    [InlineData("a return of a coalesce")]
    public void AFieldAmongTheValuesASelectionChoosesIsOneMoveOutOfIt(string shape)
    {
        var either = new CoalesceExpression(HandBuiltModel.Node(), Access(This(f.Rig), f.First, 37), New(f.Engine), f.Engine);
        Method member;
        if(shape == "a coalesce")
        {
            member = f.Body(f.Rig, "M", ThisTier.Borrowed, Declare(Local("x", f.Engine, OwnershipKind.Owned), either));
        }
        else
        {
            member = new Method("Give", f.Engine, [], DeclarationFragments.Public with { IsOwned = true })
            {
                DeclaringType = f.Rig,
                DeclaredThisTier = ThisTier.Borrowed,
                Body = DeclarationFragments.Returning(either),
            };
            f.Rig.MethodsList.Add(member);
        }

        var refused = Assert.Single(Ownership(member));

        Assert.Equal("MIST0584", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
    }

    [Theory]
    [InlineData("a field and a fresh value", true)]
    [InlineData("two fresh values", false)]
    public void ADeconstructionTargetOwningASelectionWithAFieldIsOneMoveOutOfIt(string selected, bool refused)
    {
        Expression first = selected == "two fresh values" ? New(f.Engine) : Access(This(f.Rig), f.First, 37);
        var either = new CoalesceExpression(HandBuiltModel.Node(), first, New(f.Engine), f.Engine);
        var split = new TupleDeconstructionStatement([Local("x", f.Engine, OwnershipKind.Owned), Local("k", f.Int32)], Literal(Tuple(f.Engine, f.Int32), either, HandBuiltModel.Literal(f.Int32, 1L)));
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, split);

        var found = Ownership(member);

        Assert.Equal(refused ? ["MIST0584"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("a field", "an owned binding")]
    [InlineData("a field", "a moving pattern")]
    [InlineData("a borrowed ref parameter", "an owned binding")]
    [InlineData("a borrowed ref parameter", "a moving pattern")]
    public void ATakeThroughARefLocalOfASlotIsOneMoveOutOfIt(string aliased, string use)
    {
        var lent = Parameter("p", f.Engine, OwnershipKind.Borrowed, isRef: true);
        var r = new LocalVariable("r", f.Engine) { IsRef = true };
        var x = Local("x", f.Engine, OwnershipKind.Owned);
        Expression source = aliased == "a field" ? Access(This(f.Rig), f.First) : Ref(Bound(lent));
        Statement take = use == "an owned binding"
            ? Declare(x, Ref(r, 37))
            : Run(new IsPatternExpression(HandBuiltModel.Node(), Ref(r, 37), new TypeTestPattern(HandBuiltModel.Node(), f.Engine, x) { MovesScrutinee = true }, f.Model.Type("Boolean")));
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, Declare(r, source), take);
        member.ParametersList.Add(lent);

        var refused = Assert.Single(Ownership(member));

        Assert.Equal("MIST0584", refused.Number.Value);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void AMoveThroughAWritableRefLocalOfAnOwnedTypeParameterIsAMoveOfWhatItAliases(bool readonlyAlias, bool refused)
    {
        var item = new TypeParameter("T", 0, new Scope(null), null);
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        var v = Parameter("v", item, OwnershipKind.Owned);
        var take = Static("Take", f.Void, Parameter("s", item, OwnershipKind.Owned));
        var r = new LocalVariable("r", item) { IsRef = true, IsReadonly = readonlyAlias };
        var generic = new Method("G", f.Void, [v], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = f.Rig,
            Body = HandBuiltModel.Block(Declare(r, Ref(Bound(v))), Run(Call(take, Ref(r, 37)))),
        };
        generic.TypeParametersList.Add(item);
        f.Rig.MethodsList.Add(generic);

        var found = Ownership(generic);

        Assert.Equal(refused ? ["MIST0264"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData("an owned parameter", "pass on", "MIST0264")]
    [InlineData("an owned binding", "move out of", "MIST0264")]
    [InlineData("a replace", "move out of", "MIST0264")]
    [InlineData("a consuming receiver", "consume", "MIST0569")]
    public void ALocalLeasingAFieldMovesNothingOutOfItSoATakingUseIsAMoveOutOfTheFieldAndATierFailure(string use, string action, string tier)
    {
        var main = Hold(f.Rig, "Main", f.Ticket);
        var spare = Hold(f.Rig, "Spare", f.Ticket);
        var take = Static("Take", f.Void, Parameter("t", f.Ticket, OwnershipKind.Owned));
        var s = Local("s", f.Ticket, infers: true);
        Statement statement = use switch
        {
            "an owned parameter" => Run(Call(take, Ref(s, 37))),
            "an owned binding" => Declare(Local("x", f.Ticket, OwnershipKind.Owned), Ref(s, 37)),
            "a consuming receiver" => Run(CallOn(Ref(s, 37), f.Method(f.Ticket, "Burn", ThisTier.Owned), 37)),
            _ => Declare(Local("old", f.Ticket, OwnershipKind.Owned), new ReplaceExpression(HandBuiltModel.Node(), Access(This(f.Rig), spare), Ref(s, 37), f.Ticket)),
        };
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, Declare(s, Access(This(f.Rig), main)), statement);
        IProgramAnalyzer[] inference = [new TierInferenceAnalyzer()];
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Types.AddRange([f.Rig, f.Ticket]);
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        using var entered = FlowGraphs.Enter(f.Model.Model);

        List<Diagnostic> found = [.. Ownership(member), .. inference.SelectMany(analyzer => f.Model.Analyze(analyzer, member.Body!, f.Types, f.Rig, member))];

        Assert.Equal(["MIST0584", "MIST0584", tier], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.StartsWith("Cannot move out of 'this.Main'", found[0].Message, StringComparison.Ordinal);
        Assert.Equal(37, Assert.IsType<SourceRange>(found[1].Location).Offset);
        Assert.StartsWith($"Cannot {action} 'this.Main'", found[1].Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ACopyTheBinderMakesOfABareRefLocalIsAMoveOutOfTheFieldItAliases()
    {
        var take = Static("Take", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var r = new LocalVariable("r", f.Engine) { IsRef = true };
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, Declare(r, Access(This(f.Rig), f.First)), Run(Call(take, new CloneExpression(HandBuiltModel.Node(37), Ref(r, 37)))));

        var refused = Assert.Single(Ownership(member));

        Assert.Equal("MIST0584", refused.Number.Value);
        Assert.StartsWith("Cannot pass on 'this.First'", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("an argument")]
    [InlineData("a ref local's value")]
    public void ARefusedRefReturningCalleesResultIsStillJudgedWhereItIsMoved(string shape)
    {
        var take = Static("Take", f.Void, Parameter("e", f.Engine, OwnershipKind.Owned));
        var slot = new Method("Slot", f.Engine, [], DeclarationFragments.Public with { IsRef = true })
        {
            DeclaringType = f.Rig,
            DeclarationNode = HandBuiltModel.Node(11),
            Body = HandBuiltModel.Block(new ReturnStatement(Access(This(f.Rig), f.First), null, isRef: true)),
        };
        f.Rig.MethodsList.Add(slot);
        var r = new LocalVariable("r", f.Engine) { IsRef = true };
        Statement[] statements = shape == "an argument"
            ? [Run(Call(take, CallOn(This(f.Rig), slot)))]
            : [Declare(r, CallOn(This(f.Rig), slot)), Declare(Local("x", f.Engine, OwnershipKind.Owned), Ref(r))];
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, statements);

        Assert.Equal("MIST0264", Assert.Single(Ownership(member)).Number.Value);
    }

    [Theory]
    [InlineData("an await", "consume")]
    [InlineData("an object initializer entry", "move out of")]
    [InlineData("a deconstruction", "take apart")]
    public void AnOwnedValueTakenOutOfAFieldAtTheRemainingUsesIsOneMoveOutOfIt(string use, string action)
    {
        Field field;
        Statement statement;
        switch(use)
        {
            case "an await":
                var task = f.Model.Type("ValueTask<>");
                task.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear, IsIntrinsic = true };
                var drop = new Method("Drop", f.Int32, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = task };
                task.MethodsList.Add(drop);
                field = Hold(f.Rig, "Pending", f.Model.Interner.GetOrCreateConstructedType(task, [f.Int32]));
                statement = Run(CallOn(Access(This(f.Rig), field, 37), drop));
                break;
            case "an object initializer entry":
                field = f.First;
                var holder = Class("Holder", new MemberModifiers { IsOwned = true });
                var kept = Hold(holder, "Kept", f.Engine);
                var entry = new ObjectInitializerAssignment(HandBuiltModel.Node(), "Kept", Access(This(f.Rig), field, 37), f.Engine, member: new FieldResult(kept, holder, []));
                statement = Declare(Local("h", holder, OwnershipKind.Owned), new NewExpression(HandBuiltModel.Node(), holder, [], null, [entry], []));
                break;
            default:
                var pair = Tuple(f.Engine, f.Int32);
                field = Hold(f.Rig, "Pair", pair);
                statement = new TupleDeconstructionStatement([Local("e", f.Engine, OwnershipKind.Owned), Local("n", f.Int32)], Access(This(f.Rig), field, 37));
                break;
        }

        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, statement);

        var refused = Assert.Single(Ownership(member), found => found.Number.Value == "MIST0584");

        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
        Assert.StartsWith($"Cannot {action} 'this.{field.Name}'", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnOwnedValueInstalledOutOfAFieldOfAnOwnedLocalIsOneMoveOutOfIt()
    {
        var rig = Local("rig", f.Rig, OwnershipKind.Owned);
        var install = new WithBlockStatement(Access(Ref(rig), f.First, 37), HandBuiltModel.Block(), Local("w", f.Engine, OwnershipKind.Owned));
        var member = f.Body(f.Rig, "M", ThisTier.Borrowed, Declare(rig, New(f.Rig)), install);

        var refused = Assert.Single(Ownership(member));

        Assert.Equal("MIST0584", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
        Assert.StartsWith("Cannot install 'rig.First'", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFieldInitializerOrDefaultEntryTakingAFieldOfAFreshObjectIsOneMoveOutOfIt(bool entry)
    {
        var garage = Class("Garage", new MemberModifiers { IsOwned = true });
        var kept = Hold(garage, "Kept", f.Engine);
        var taken = Access(New(f.Rig), f.First, 37);
        object? member = kept;
        if(entry)
        {
            garage.DefaultBlock = new DefaultBlock([new DefaultValueEntry(kept.Name, taken)], new DefaultBlockDeclarationNode());
            member = null;
        }
        else
        {
            kept.Initializer = taken;
        }

        IProgramAnalyzer[] analyzers = [new OwnershipAnalyzer(), new SlotMoveAnalyzer(), new TierAnalyzer(), new HandOutAnalyzer()];
        var refused = Assert.Single(analyzers.SelectMany(analyzer => f.Model.Analyze(analyzer, taken, [.. f.Types, garage], garage, member)));

        Assert.Equal("MIST0584", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
        Assert.StartsWith("Cannot move out of 'First'", refused.Message, StringComparison.Ordinal);
    }

    private IReadOnlyList<Diagnostic> Ownership(Method member)
    {
        IProgramAnalyzer[] analyzers = [new ExchangeAnalyzer(), new OwnershipAnalyzer(), new SlotMoveAnalyzer(), new TierAnalyzer(), new HandOutAnalyzer()];
        return [.. analyzers.SelectMany(analyzer => f.Model.Analyze(analyzer, member.Body!, f.Types, f.Rig, member))];
    }
}