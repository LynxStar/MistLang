using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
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
/// Over hand-built members: an assignment whose value replaces an owned value its target is reached through is MIST0587,
/// read from the value's own exchanges and stores and from each callee's field uses, a local function's included; the
/// endings the backend cannot perform are MIST0586; and before a constructor stores a linear struct field, nothing that may
/// store into it runs and an exchange of it reads it (MIST0222).
/// </summary>
[Trait("Tier", "2")]
public sealed class StaleTargetTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly ClassType session;
    private readonly Field next;
    private readonly Field count;
    private readonly Method refresh;
    private readonly Method peek;

    public StaleTargetTests()
    {
        session = Class("Session", new MemberModifiers { IsOwned = true });
        next = Hold(session, "Next", session);
        count = Hold(session, "Count", f.Int32);
        refresh = Returning("Refresh", Run(Assign(Access(This(session), next), New(session))));
        peek = Returning("Peek", Run(Assign(Access(This(session), count), HandBuiltModel.Literal(f.Int32, 1))));
    }

    [Fact]
    public void AStoreThroughAFieldTheValueReplacesIsRefusedOnce()
    {
        var member = f.Body(session, "Stale", null, Run(Assign(Access(Access(This(session), next), count), CallOn(This(session), refresh))));

        var refused = Assert.Single(Stale(member));

        Assert.Equal("MIST0587", refused.Number.Value);
        Assert.Contains("'this.Next.Count' is reached through 'this.Next', which 'Refresh' replaces", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AStoreIsRefusedWhenAnElidedCloneHandsItsReceiverAwayAndAdmittedWhenTheCloneIsMade()
    {
        var eat = Static("Eat", f.Int32, Parameter("e", f.Engine, OwnershipKind.Owned));
        var g = Local("g", f.Engine, infers: true);
        var elided = f.Body(session, "Elided", null, Declare(g, New(f.Engine)), Run(Assign(Access(Ref(g), f.Rpm), Call(eat, Pending(g)))));
        var p = Bound(Parameter("p", f.Engine, OwnershipKind.Borrowed));
        var y = Local("y", f.Engine, infers: true);
        var made = f.Body(session, "Made", null,
            Declare(y, new CloneExpression(HandBuiltModel.Node(), Ref(p)) { PendingInto = y }), Run(Assign(Access(Ref(y), f.Rpm), Call(eat, Pending(y)))), Run(CallOn(Ref(y), f.Rev)));

        FlowGraphs.Shared.Register(elided.Body!);
        FlowGraphs.Shared.Register(made.Body!);

        var refused = Assert.Single(Stale(elided));
        Assert.Equal("MIST0587", refused.Number.Value);
        Assert.Contains("'g.Rpm' is reached through 'g', which the call that takes 'e' replaces", refused.Message, StringComparison.Ordinal);
        Assert.Empty(Stale(made));
    }

    [Fact]
    public void ACoalescingStoreIsRefusedWhenItsValueEndsTheReceiverAndAdmittedWhenTheValueIsFresh()
    {
        var eat = Static("Eat", f.Int32, Parameter("e", f.Engine, OwnershipKind.Owned));
        var o = Local("o", f.Engine, OwnershipKind.Owned);
        var ending = f.Body(session, "Ending", null, Declare(o, New(f.Engine)), Run(Filling(Access(Ref(o), f.Rpm), Call(eat, Ref(o)))));
        var fresh = f.Body(session, "Fresh", null, Declare(o, New(f.Engine)), Run(Filling(Access(Ref(o), f.Rpm), HandBuiltModel.Literal(f.Int32, 1))), Run(Call(eat, Ref(o))));

        Assert.Equal("MIST0587", Assert.Single(Stale(ending)).Number.Value);
        Assert.Empty(Stale(fresh));
    }

    [Theory]
    [InlineData("a selected owned argument")]
    [InlineData("an owned tuple element")]
    [InlineData("an initializer entry")]
    [InlineData("an assignment into an owned field")]
    [InlineData("a moving pattern")]
    public void AStoreIsRefusedWhenItsValueMovesTheReceiverIntoAnyOwningPosition(string position)
    {
        var o = Local("o", session, OwnershipKind.Owned);

        var refused = Assert.Single(Stale(f.Body(session, "Moving", null, Declare(o, New(session)), Run(Assign(Access(Ref(o), count), Owning(position, Ref(o)))))));

        Assert.Equal("MIST0587", refused.Number.Value);
        Assert.Contains("'o.Count' is reached through 'o'", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("a selected owned argument")]
    [InlineData("an owned tuple element")]
    [InlineData("an initializer entry")]
    [InlineData("an assignment into an owned field")]
    [InlineData("a moving pattern")]
    public void AStoreIsAdmittedWhenTheOwningPositionTakesAnotherValueOrAPatternOnlyLends(string position)
    {
        var o = Local("o", session, OwnershipKind.Owned);
        var other = Local("p", session, OwnershipKind.Owned);

        Assert.Empty(Stale(f.Body(session, "Other", null, Declare(o, New(session)), Declare(other, New(session)), Run(Assign(Access(Ref(o), count), Owning(position, Ref(other)))))));
        Assert.Empty(Stale(f.Body(session, "Lending", null, Declare(o, New(session)), Run(Assign(Access(Ref(o), count), Choice(Ref(o), moves: false))))));
    }

    [Fact]
    public void ACoalescingStoreIsJudgedOnlyAgainstAValueThatEndsAPlaceOnItsPath()
    {
        var lend = Static("Lend", f.Int32, Parameter("s", session, OwnershipKind.Borrowed));
        var o = Local("o", session, OwnershipKind.Owned);
        var target = Access(Access(Ref(o), next), count);

        Assert.Empty(Stale(f.Body(session, "Filling", null, Declare(o, New(session)), Run(Filling(target, Call(lend, Ref(o)))))));
        Assert.Equal("MIST0587", Assert.Single(Stale(f.Body(session, "Storing", null, Declare(o, New(session)), Run(Assign(target, Call(lend, Ref(o))))))).Number.Value);
    }

    private Expression Owning(string position, Expression value)
    {
        var eat = Static("Eat", f.Int32, Parameter("s", session, OwnershipKind.Owned));
        var pair = Tuple(session, f.Int32);
        return position switch
        {
            "a selected owned argument" => Call(eat, new CoalesceExpression(HandBuiltModel.Node(), New(session), value, session)),
            "an owned tuple element" => Call(Static("EatPair", f.Int32, Parameter("p", pair, OwnershipKind.Owned)), Literal(pair, value, HandBuiltModel.Literal(f.Int32, 1))),
            "an initializer entry" => Call(eat, new NewExpression(HandBuiltModel.Node(), session, [], null, [new ObjectInitializerAssignment(HandBuiltModel.Node(), "Next", value, session, member: new FieldResult(next, session, []))], null)),
            "an assignment into an owned field" => Access(Assign(Access(New(session), next), value), count),
            _ => Choice(value, moves: true),
        };
    }

    private SwitchExpression Choice(Expression scrutinee, bool moves)
    {
        var m = Local("m", session, moves ? OwnershipKind.Owned : OwnershipKind.Unrestricted);
        Expression result = moves ? Call(Static("Eat", f.Int32, Parameter("s", session, OwnershipKind.Owned)), Ref(m)) : Access(Ref(m), count);
        var arm = new SwitchArm(HandBuiltModel.Node(), new TypeTestPattern(HandBuiltModel.Node(), session, m) { MovesScrutinee = moves }, null, result);
        return new SwitchExpression(HandBuiltModel.Node(), scrutinee, [arm], f.Int32);
    }

    [Fact]
    public void ALocalFunctionWritesWhatItsBodyWrites()
    {
        var local = new Method("L", f.Int32, [], default) { Body = HandBuiltModel.Block(Run(Assign(Access(This(session), next), New(session)))) };
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), local), [], f.Int32, local, []);
        var member = f.Body(session, "Stale", null, new LocalFunctionStatement(local, []), Run(Assign(Access(Access(This(session), next), count), call)));

        Assert.Equal("MIST0587", Assert.Single(Stale(member)).Number.Value);
    }

    [Fact]
    public void AValueThatWritesOnlyBesideOrBelowThePathIsAdmitted()
    {
        var beside = f.Body(session, "Beside", null, Run(Assign(Access(Access(This(session), next), count), CallOn(This(session), peek))));
        var below = f.Body(session, "Below", null, Run(Assign(
            Access(Access(This(session), next), count),
            new ReplaceExpression(HandBuiltModel.Node(), Access(Access(This(session), next), count), HandBuiltModel.Literal(f.Int32, 5), f.Int32))));

        Assert.Empty(Stale(beside));
        Assert.Empty(Stale(below));
    }

    [Fact]
    public void AValueThatWritesOnlyBelowAFieldOfTheHolderIsAdmitted()
    {
        var tick = Returning("Tick", Run(Assign(Access(Access(This(session), next), count), HandBuiltModel.Literal(f.Int32, 1))));
        var member = f.Body(session, "M3", null, Run(new CompoundAssignmentExpression(
            HandBuiltModel.Node(), Access(Access(This(session), next), count), BinaryOperatorKind.Add, CallOn(This(session), tick), f.Int32, null, IncrementForm.None)));

        Assert.Empty(Stale(member));
    }

    [Fact]
    public void ACompoundAssignmentASetterOrARefLocalStillFindsTheReplacedHolder()
    {
        var property = new Property("Head", session, DeclarationFragments.Public)
        {
            DeclaringType = session,
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block(Run(Assign(Access(This(session), next), New(session)))) },
        };
        session.PropertiesList.Add(property);
        var setting = new MemberAccessExpression(HandBuiltModel.Node(), This(session), "Head", session, member: new PropertyResult(property, session, []));
        var alias = new LocalVariable("a", session) { IsRef = true };
        var compound = f.Body(session, "Compound", null, Run(new CompoundAssignmentExpression(
            HandBuiltModel.Node(), Access(Access(This(session), next), count), BinaryOperatorKind.Add, CallOn(This(session), refresh), f.Int32, null, IncrementForm.None)));
        var set = f.Body(session, "Set", null, Run(Assign(Access(Access(This(session), next), count), Count(Assign(setting, New(session))))));
        var aliased = f.Body(session, "Aliased", null, Declare(alias, Access(This(session), next)), Run(Assign(Access(Ref(alias), count), CallOn(This(session), refresh))));

        Assert.Equal("MIST0587", Assert.Single(Stale(compound)).Number.Value);
        Assert.Equal("MIST0587", Assert.Single(Stale(set)).Number.Value);
        Assert.Equal("MIST0587", Assert.Single(Stale(aliased)).Number.Value);
    }

    [Theory]
    [InlineData("a setter on this that writes below the field", false)]
    [InlineData("a setter on this that writes below a cast of the field", false)]
    [InlineData("a write below the field beside a call on this that writes nothing", false)]
    [InlineData("a write below an identity bang of the field beside a call on this that writes nothing", false)]
    [InlineData("a setter on this that stores the field", true)]
    [InlineData("a call on this that stores the field", true)]
    public void ACalleeReplacesAFieldThroughTheMembersItCallsOnThisOnlyWhereTheirOwnFieldUsesReplaceIt(string callee, bool refused)
    {
        var member = f.Body(session, "Stale", null, Run(Assign(Access(Access(This(session), next), count), CallOn(This(session), Callee(callee)))));

        Assert.Equal(refused ? ["MIST0587"] : [], Stale(member).Select(diagnostic => diagnostic.Number.Value));
    }

    private Method Callee(string callee)
    {
        var one = HandBuiltModel.Literal(f.Int32, 1);
        var below = Access(Access(This(session), next), count);
        var cast = Access(new CastExpression(HandBuiltModel.Node(), Access(This(session), next), session, [], session), count);
        var bang = Access(new ResultIdentityExpression(HandBuiltModel.Node(), Access(This(session), next)), count);
        return callee switch
        {
            "a setter on this that writes below the field" => Returning("SetBelow", Run(Assign(Setting("Below", Assign(below, one)), one))),
            "a setter on this that writes below a cast of the field" => Returning("SetCast", Run(Assign(Setting("Cast", Assign(cast, one)), one))),
            "a write below the field beside a call on this that writes nothing" => Returning("Direct", Run(Assign(below, one)), Run(CallOn(This(session), Returning("Nop")))),
            "a write below an identity bang of the field beside a call on this that writes nothing" => Returning("BangDirect", Run(Assign(bang, one)), Run(CallOn(This(session), Returning("Nop")))),
            "a setter on this that stores the field" => Returning("SetNext", Run(Assign(Setting("Next", Assign(Access(This(session), next), New(session))), one))),
            _ => Returning("Via", Run(CallOn(This(session), refresh))),
        };
    }

    [Theory]
    [InlineData("a store of the field through an identity bang of this", true)]
    [InlineData("a store of the field through a cast of this", true)]
    [InlineData("a setter on an identity bang of this that stores the field", true)]
    [InlineData("a call on an identity bang of this that stores the field", true)]
    [InlineData("a write below the field through an identity bang of this", false)]
    [InlineData("a call on an identity bang of this that writes nothing", false)]
    public void ACalleeReplacesAFieldThroughACastOrIdentityBangOfThisAsItDoesThroughThis(string callee, bool refused)
    {
        var member = f.Body(session, "Stale", null, Run(Assign(Access(Access(This(session), next), count), CallOn(This(session), Wrapped(callee)))));

        Assert.Equal(refused ? ["MIST0587"] : [], Stale(member).Select(diagnostic => diagnostic.Number.Value));
    }

    private Method Wrapped(string callee)
    {
        var one = HandBuiltModel.Literal(f.Int32, 1);
        var bang = new ResultIdentityExpression(HandBuiltModel.Node(), This(session));
        return callee switch
        {
            "a store of the field through an identity bang of this" => Returning("BangStore", Run(Assign(Access(bang, next), New(session)))),
            "a store of the field through a cast of this" => Returning(
                "CastStore", Run(Assign(Access(new CastExpression(HandBuiltModel.Node(), This(session), session, [], session), next), New(session)))),
            "a setter on an identity bang of this that stores the field" => Returning("BangSet", Run(Assign(Setting("BangNext", Assign(Access(This(session), next), New(session)), bang), one))),
            "a call on an identity bang of this that stores the field" => Returning("BangVia", Run(CallOn(bang, refresh))),
            "a write below the field through an identity bang of this" => Returning("BangBelow", Run(Assign(Access(Access(bang, next), count), one))),
            _ => Returning("BangNop", Run(CallOn(bang, Returning("Nop")))),
        };
    }

    private MemberAccessExpression Setting(string name, Expression write, Expression? holder = null)
    {
        var property = new Property(name, f.Int32, DeclarationFragments.Public)
        {
            DeclaringType = session,
            Getter = new PropertyAccessor { Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(f.Int32, 0), f.Int32)) },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block(Run(write)) },
        };
        session.PropertiesList.Add(property);
        return new MemberAccessExpression(HandBuiltModel.Node(), holder ?? This(session), name, f.Int32, member: new PropertyResult(property, session, []));
    }

    [Fact]
    public void AnExtensionMemberTakingItsReceiverAtBorrowedMayReplaceAnythingBelowIt()
    {
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = session, Receiver = new LocalVariable("self", session) { IsReceiver = true } };
        var renew = new Method("Renew", f.Int32, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            Body = HandBuiltModel.Block(Run(Assign(Access(Ref(block.Receiver!), next), New(session))), new ReturnStatement(HandBuiltModel.Literal(f.Int32, 1), f.Int32)),
        };
        block.MethodsList.Add(renew);
        var member = f.Body(session, "ViaExtension", null, Run(Assign(Access(Access(This(session), next), count), CallOn(This(session), renew))));

        Assert.Equal("MIST0587", Assert.Single(Stale(member)).Number.Value);
    }

    [Fact]
    public void AStructFieldIsEndedOnlyWhereTheConstructorStoredItOnEveryPathAndRefusedWhereOnlySome()
    {
        var ticket = Linear();
        var held = Hold(session, "Held", ticket);
        var go = Ref(Local("go", f.Int32));
        Statement store()
        {
            return Run(Assign(Read(held), New(ticket)));
        }

        var looped = Constructor(new WhileStatement(go, HandBuiltModel.Block(store())));
        var branched = Constructor(new IfStatement(go, HandBuiltModel.Block(store()), HandBuiltModel.Block(store())));
        var twice = Constructor(store(), store());
        var partly = Constructor(new IfStatement(go, HandBuiltModel.Block(store()), null), store());

        Assert.Equal("MIST0586", Assert.Single(Ended(looped)).Number.Value);
        Assert.Equal("MIST0586", Assert.Single(Ended(partly)).Number.Value);
        Assert.Empty(Ended(branched));
        Assert.Empty(Ended(twice));
        Assert.Equal(ConstructorStore.First, EndedValues.StoreOf(twice, (AssignmentExpression)((ExpressionStatement)twice.Body!.Statements[0]).Expression));
        Assert.Equal(ConstructorStore.Overwrite, EndedValues.StoreOf(twice, (AssignmentExpression)((ExpressionStatement)twice.Body.Statements[1]).Expression));
    }

    [Fact]
    public void ATypeParameterFieldsFirstStoreInItsConstructorEndsNothing()
    {
        var item = new TypeParameter("T", 0, new Scope(null), null);
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        var held = Hold(session, "Item", item);
        var store = Assign(Read(held), Ref(Local("v", item)));
        var constructor = Constructor(Run(store));

        Assert.Null(EndedValues.Overwritten(store.Target, constructor, _ => null, store));
        Assert.Equal(EndGuard.Null, EndedValues.Overwritten(store.Target, f.Body(session, "Put", null), _ => null, store));
    }

    [Fact]
    public void AnAutomaticPropertyIsEndedOnlyByAnAssignmentThatIsAStatementOfItsOwn()
    {
        var keeper = Keeper();
        var note = Note("Note", new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant });
        var held = Automatic(keeper, "Held", note);
        AssignmentExpression store(int offset)
        {
            var target = new MemberAccessExpression(HandBuiltModel.Node(), This(keeper), "Held", note, member: new PropertyResult(held, keeper, []));
            return new AssignmentExpression(HandBuiltModel.Node(offset), target, New(note), note);
        }

        var nested = f.Body(keeper, "Nested", null, Declare(Local("n", note), store(37)));
        var alone = f.Body(keeper, "Alone", null, Run(store(0)));

        var refused = Assert.Single(f.Model.Analyze(new StaleTargetAnalyzer(), nested.Body, [.. f.Types, keeper, note], keeper, nested));
        Assert.Equal("MIST0586", refused.Number.Value);
        Assert.Equal(37, Assert.IsType<SourceRange>(refused.Location).Offset);
        Assert.Empty(f.Model.Analyze(new StaleTargetAnalyzer(), alone.Body, [.. f.Types, keeper, note], keeper, alone));
    }

    [Fact]
    public void AStructTypedAutomaticPropertyStoredOnlyOnSomeConstructorPathsIsRefusedAndOneStoredOnEveryPathIsNot()
    {
        var keeper = Keeper();
        var mark = Mark();
        var held = Automatic(keeper, "Held", mark);
        var go = Ref(Local("go", f.Int32));
        Statement store()
        {
            return Run(Assign(new PropertyReferenceExpression(HandBuiltModel.Node(), held), New(mark)));
        }

        Constructor constructor(params Statement[] statements)
        {
            return new Constructor("Keeper", keeper, [], DeclarationFragments.Public) { DeclaringType = keeper, Body = HandBuiltModel.Block(statements), DeclarationNode = HandBuiltModel.Node() };
        }

        var partly = constructor(new IfStatement(go, HandBuiltModel.Block(store()), null), store());
        var twice = constructor(store(), store());

        var refused = Assert.Single(f.Model.Analyze(new StaleTargetAnalyzer(), partly.Body, [.. f.Types, keeper, mark], keeper, partly));
        Assert.Equal("MIST0586", refused.Number.Value);
        Assert.Contains("'Held'", refused.Message, StringComparison.Ordinal);
        Assert.Empty(f.Model.Analyze(new StaleTargetAnalyzer(), twice.Body, [.. f.Types, keeper, mark], keeper, twice));
    }

    [Fact]
    public void ASetterStoringAStructTypedPropertysBackingFieldIsRefusedAndAClassTypedOneIsNot()
    {
        var keeper = Keeper();
        var mark = Mark();
        var note = Note("Note", new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant });
        var marked = Written(keeper, "Marked", mark);
        var noted = Written(keeper, "Noted", note);
        var valued = f.Body(keeper, "SetMarked", null, Run(Assign(new BackingFieldReferenceExpression(HandBuiltModel.Node(37), marked), New(mark))));
        var referenced = f.Body(keeper, "SetNoted", null, Run(Assign(new BackingFieldReferenceExpression(HandBuiltModel.Node(), noted), New(note))));

        var refused = Assert.Single(f.Model.Analyze(new StaleTargetAnalyzer(), valued.Body, [.. f.Types, keeper, mark], keeper, valued));
        Assert.Equal("MIST0586", refused.Number.Value);
        Assert.Contains("a setter cannot tell a struct property's first store from an overwrite", refused.Message, StringComparison.Ordinal);
        Assert.Empty(f.Model.Analyze(new StaleTargetAnalyzer(), referenced.Body, [.. f.Types, keeper, note], keeper, referenced));
    }

    [Fact]
    public void AnUnusedReplaceInsideAForLoopIteratorCannotBeEndedButOneThatIsTheIteratorIs()
    {
        var ticket = Linear();
        var slot = Local("t", ticket);
        var direct = new ReplaceExpression(HandBuiltModel.Node(), Ref(slot), New(ticket), ticket);
        var nested = new ReplaceExpression(HandBuiltModel.Node(), Ref(slot), New(ticket), ticket);
        var peek = Static("Peek", f.Int32, Parameter("t", ticket, OwnershipKind.Frozen));
        var loop = f.Body(session, "Loop", null, new ForStatement(null, null, direct, HandBuiltModel.Block()));
        var lent = f.Body(session, "Lent", null, new ForStatement(null, null, Call(peek, nested), HandBuiltModel.Block()));

        Assert.Empty(f.Model.Analyze(new StaleTargetAnalyzer(), loop.Body, [.. f.Types, session, ticket], session, loop));
        Assert.Equal("MIST0586", Assert.Single(f.Model.Analyze(new StaleTargetAnalyzer(), lent.Body, [.. f.Types, session, ticket], session, lent)).Number.Value);
    }

    [Fact]
    public void BeforeALinearStructFieldIsStoredNoCodeThatMayStoreIntoItRuns()
    {
        var ticket = Linear();
        var held = Hold(session, "Held", ticket);
        var init = Returning("Init", Run(Assign(Access(This(session), held), New(ticket))));
        var keep = Static("Keep", f.Void, Parameter("s", session, OwnershipKind.Borrowed));
        var store = Run(Assign(Read(held), New(ticket)));

        Assert.Contains(Constructed(Run(CallOn(This(session), init, 37)), store), found => found.Number.Value == "MIST0222");
        Assert.Contains(Constructed(Run(Call(keep, This(session))), store), found => found.Number.Value == "MIST0222");
        Assert.DoesNotContain(Constructed(store, Run(CallOn(This(session), init))), found => found.Number.Value == "MIST0222");
        Assert.DoesNotContain(Constructed(store, Run(CallOn(This(session), peek))), found => found.Number.Value == "MIST0222");
    }

    [Fact]
    public void AnExchangeOfAFieldTheConstructorHasNotStoredReadsIt()
    {
        var replace = new ReplaceExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(37), next), New(session), session);

        Assert.Contains(Constructed(Run(replace), Run(Assign(Read(next), New(session)))), found => found.Number.Value == "MIST0222");
        Assert.DoesNotContain(Constructed(Run(Assign(Read(next), New(session))), Run(replace)), found => found.Number.Value == "MIST0222");
    }

    private static CloneExpression Pending(LocalVariable from)
    {
        return new CloneExpression(HandBuiltModel.Node(), Ref(from)) { PendingFrom = from };
    }

    private AssignmentExpression Filling(Expression target, Expression value)
    {
        return new AssignmentExpression(HandBuiltModel.Node(), target, value, f.Int32, isCoalescing: true);
    }

    private IReadOnlyList<Diagnostic> Stale(Method member)
    {
        return f.Model.Analyze(new StaleTargetAnalyzer(), member.Body, [.. f.Types, session], session, member);
    }

    private IReadOnlyList<Diagnostic> Ended(Constructor constructor)
    {
        return f.Model.Analyze(new StaleTargetAnalyzer(), constructor.Body, [.. f.Types, session], session, constructor);
    }

    private static InvocationExpression Count(Expression value)
    {
        var count = Static("Count", new OwnedSlotFragments().Int32, Parameter("s", value.Type, OwnershipKind.Frozen));
        return Call(count, value);
    }

    private IReadOnlyList<Diagnostic> Constructed(params Statement[] statements)
    {
        var constructor = Constructor(statements);
        return f.Model.Analyze(new DefiniteAssignmentAnalyzer(), constructor.Body, owner: session, member: constructor);
    }

    private Constructor Constructor(params Statement[] statements)
    {
        return new Constructor("Session", session, [], DeclarationFragments.Public) { DeclaringType = session, Body = HandBuiltModel.Block(statements), DeclarationNode = HandBuiltModel.Node() };
    }

    private Method Returning(string name, params Statement[] statements)
    {
        var method = new Method(name, f.Int32, [], DeclarationFragments.Public) { DeclaringType = session, Body = HandBuiltModel.Block(statements) };
        session.MethodsList.Add(method);
        return method;
    }

    private ClassType Keeper()
    {
        var keeper = Note("Keeper", new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant });
        keeper.ConstructorsList.Clear();
        return keeper;
    }

    private ClassType Note(string name, MemberModifiers modifiers)
    {
        var note = Class(name, modifiers);
        note.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = note, Body = HandBuiltModel.Block() });
        return note;
    }

    private StructType Mark()
    {
        var mark = HandBuiltModel.Struct("Mark");
        mark.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Relevant, Accessibility = Accessibility.Public };
        mark.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = mark, Body = HandBuiltModel.Block() });
        mark.ConstructorsList.Add(new Constructor("Mark", mark, [Parameter("id", f.Int32, OwnershipKind.Unrestricted)], default) { DeclaringType = mark });
        return mark;
    }

    private static Property Automatic(ClassType holder, string name, IMistType type)
    {
        var property = new Property(name, type, DeclarationFragments.Public) { DeclaringType = holder, Getter = new PropertyAccessor { IsAuto = true }, Setter = new PropertyAccessor { IsAuto = true } };
        holder.PropertiesList.Add(property);
        return property;
    }

    private static Property Written(ClassType holder, string name, IMistType type)
    {
        var property = new Property(name, type, DeclarationFragments.Public)
        {
            DeclaringType = holder,
            Getter = new PropertyAccessor { IsAuto = true },
            Setter = new PropertyAccessor { Body = HandBuiltModel.Block() },
            UsesBackingField = true,
        };
        holder.PropertiesList.Add(property);
        return property;
    }

    private StructType Linear()
    {
        var ticket = HandBuiltModel.Struct("Ticket");
        ticket.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear, Accessibility = Accessibility.Public };
        ticket.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = ticket, Body = HandBuiltModel.Block() });
        ticket.ConstructorsList.Add(new Constructor("Ticket", ticket, [Parameter("id", f.Int32, OwnershipKind.Unrestricted)], default) { DeclaringType = ticket });
        return ticket;
    }
}