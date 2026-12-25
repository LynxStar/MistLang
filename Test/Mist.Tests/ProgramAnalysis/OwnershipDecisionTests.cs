using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class OwnershipDecisionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("read destination")]
    [InlineData("replace after move")]
    [InlineData("move on both branches")]
    [InlineData("read on other branch")]
    [InlineData("exit moved branch")]
    [InlineData("replace after join")]
    [InlineData("replace before loop back edge")]
    [InlineData("grant inside loop")]
    [InlineData("infer a view for later source use")]
    [InlineData("write before move")]
    [InlineData("read before move")]
    [InlineData("read a fresh local")]
    public void MovesAreAdmittedWhenNoLaterPathUsesTheMovedValue(string shape)
    {
        var type = f.DisciplinedValue("class", SubstructuralDiscipline.Linear);
        var source = f.Local("source", type);
        var destination = f.Local("destination", type, OwnershipKind.Owned);
        var take = new Method("Take", f.Void, [Owned("value", type)], new MemberModifiers { IsStatic = true });
        var read = Run(f.Count(source));
        Statement move()
        {
            return Run(f.Call(take, Ref(source)));
        }

        var moved = move();
        var replace = Run(Assign(source, Fresh(type)));
        var declared = Declare(source, Fresh(type));

        Statement[] after = shape switch
        {
            "read destination" => [Declare(destination, Ref(source)), Run(f.Count(destination))],
            "replace after move" => [Declare(destination, Ref(source)), replace, read],
            "move on both branches" => [f.If(HandBuiltModel.Block(moved), HandBuiltModel.Block(move()))],
            "read on other branch" => [f.If(HandBuiltModel.Block(moved), HandBuiltModel.Block(read))],
            "exit moved branch" => [f.If(HandBuiltModel.Block(moved, new ReturnStatement(null, null))), read],
            "replace after join" => [f.If(HandBuiltModel.Block(moved)), replace, read],
            "replace before loop back edge" => [f.While(HandBuiltModel.Block(moved, replace)), read],
            "grant inside loop" => [f.While(HandBuiltModel.Block(Grant(source, "borrowed"))), read],
            "infer a view for later source use" => [Declare(f.Local("alias", type), Ref(source)), read],
            "write before move" => [Run(Write(source)), moved],
            "read before move" => [read, moved],
            _ => [read],
        };

        Assert.Empty(f.AnalyzeMoves(HandBuiltModel.Block([declared, .. after]), type));
    }

    [Theory]
    [InlineData("frozen", false)]
    [InlineData("frozen", true)]
    [InlineData("readonly ref", true)]
    [InlineData("borrowed", false)]
    public void ScopedGrantsProtectTheLenderUntilTheirScopeEnds(string tier, bool second)
    {
        var type = f.DisciplinedValue("class", SubstructuralDiscipline.Linear);
        var source = f.Local("source", type);
        var alias = Lease("alias", type, tier);
        var statements = new List<Statement> { Declare(alias, Ref(source)), Run(f.Count(alias)) };
        if(second)
        {
            var other = Lease("other", type, tier);
            statements.Add(Declare(other, Ref(source)));
            statements.Add(Run(f.Count(other)));
        }

        if(tier == "readonly ref")
        {
            statements.Add(Run(Write(source)));
        }
        else if(tier == "frozen")
        {
            statements.Add(Run(f.Count(source)));
        }

        var body = HandBuiltModel.Block(Declare(source, Fresh(type)), HandBuiltModel.Block([.. statements]), Run(Write(source)));

        Assert.Empty(f.AnalyzeMoves(body, type));
    }

    [Theory]
    [InlineData("break")]
    [InlineData("return")]
    public void LeavingALeaseScopeEarlyDoesNotExtendItsGrant(string exit)
    {
        var type = f.DisciplinedValue("class", SubstructuralDiscipline.Linear);
        var source = f.Local("source", type);
        var alias = Lease("alias", type, exit == "break" ? "frozen" : "borrowed");
        var loop = HandBuiltModel.Block(Declare(alias, Ref(source)), Run(f.Count(alias)), new BreakStatement());
        var branch = HandBuiltModel.Block(Declare(alias, Ref(source)), Run(Write(alias)), new ReturnStatement(null, null));
        var body = HandBuiltModel.Block(Declare(source, Fresh(type)), exit == "break" ? f.While(loop) : f.If(branch), Run(Write(source)));

        Assert.Empty(f.AnalyzeMoves(body, type));
    }

    [Theory]
    [InlineData("readonly ref")]
    [InlineData("frozen")]
    [InlineData("borrowed")]
    [InlineData("owned")]
    public void ACallGrantsOrTakesTheValueAtItsParameterTier(string tier)
    {
        var source = f.Local("source");
        var next = tier == "owned" ? Run(Drop(source)) : Run(f.Call(f.Peek, Ref(source)));
        var body = HandBuiltModel.Block(Declare(source, f.New(1)), Grant(source, tier), next);

        if(tier == "owned")
        {
            Assert.Equal("MIST0227", Assert.Single(f.AnalyzeMoves(body, f.Token)).Number.Value);
        }
        else
        {
            Assert.Empty(f.AnalyzeMoves(body, f.Token));
        }
    }

    [Fact]
    public void BorrowingAWholeValueWhileItIsFrozenIsRefused()
    {
        var source = f.Local("source");
        var frozen = Lease("frozen", f.Token, "frozen");
        var body = HandBuiltModel.Block(Declare(source, f.New(1)), Declare(frozen, Ref(source)), Grant(source, "borrowed"));

        Assert.Equal("MIST0229", Assert.Single(f.AnalyzeMoves(body, f.Token)).Number.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AMethodMayMutateAnOwnedReceiverWhetherItIsNamedOrFresh(bool named)
    {
        var owned = f.DisciplinedValue("class", SubstructuralDiscipline.Linear);
        var receiver = f.Local("holder", owned);
        var mutate = new Method("Mutate", f.Void, [], default) { DeclaredThisTier = ThisTier.Borrowed, DeclaringType = (MemberType)owned };
        ((MemberType)owned).MethodsList.Add(mutate);
        var call = LendFragments.Call(mutate, named ? Ref(receiver) : Fresh(owned));
        var body = named ? HandBuiltModel.Block(Declare(receiver, Fresh(owned)), Run(call)) : HandBuiltModel.Block(Run(call));

        Assert.Empty(f.AnalyzeMoves(body, owned));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConsumingCallCannotBeRepeatedWithoutReinitialization(bool loop)
    {
        var source = f.Local("source");
        var use = Run(Drop(source));
        var body = HandBuiltModel.Block(Declare(source, f.New(1)), loop ? f.While(HandBuiltModel.Block(use)) : HandBuiltModel.Block(use, Run(Drop(source))));

        var diagnostic = Assert.Single(f.AnalyzeMoves(body, f.Token));

        Assert.Equal("MIST0227", diagnostic.Number.Value);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ATaskCanBeDroppedRepeatedlyOnlyWhereItsDisciplineAllowsIt(bool linear, bool awaited)
    {
        var task = linear ? f.ValueTask : f.Task;
        var local = f.Local("task", task);
        var start = new Method("Start", task, [], new MemberModifiers { IsStatic = true }) { ReturnOwnership = linear ? OwnershipKind.Owned : OwnershipKind.Unrestricted };
        var call = f.Call(start);
        var first = Drop(local);
        var second = Drop(local);
        Statement consume(InvocationExpression drop)
        {
            return awaited ? Declare(f.Local("outcome", f.Int32), drop) : Run(drop);
        }

        var body = HandBuiltModel.Block(Declare(local, call), consume(first), consume(second));
        var diagnostics = f.AnalyzeMoves(body, task);

        if(linear)
        {
            Assert.Equal("MIST0227", Assert.Single(diagnostics).Number.Value);
        }
        else
        {
            Assert.Empty(diagnostics);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFailedOperandDoesNotProduceAnAdditionalOwnershipReport(bool afterMove)
    {
        var parameter = Owned("source", f.Token);
        var source = new LocalVariable("source", f.Token) { Parameter = parameter, IsFailed = true };
        var failed = new LocalReferenceExpression(HandBuiltModel.Node(37), source);
        var start = new List<Statement>();
        if(afterMove)
        {
            start.Add(Grant(source, "owned"));
        }

        var use = new Method("Use", f.Void, [Owned("value", f.Token)], new MemberModifiers { IsStatic = true });
        var body = HandBuiltModel.Block([.. start, Run(f.Call(use, failed))]);

        Assert.Empty(f.AnalyzeMoves(body, f.Token));
    }

    private static LocalVariable Lease(string name, IMistType type, string tier)
    {
        var written = LendFragments.Tier(tier);
        return new LocalVariable(name, type) { Ownership = written.Ownership, IsRef = written.IsRef, IsReadonly = written.IsReadonly };
    }

    private Statement Grant(LocalVariable local, string tier)
    {
        var parameter = new Parameter("value", local.Type, LendFragments.Tier(tier));
        var method = new Method("Use", f.Void, [parameter], new MemberModifiers { IsStatic = true });
        return Run(f.Call(method, Ref(local)));
    }

    private AssignmentExpression Write(LocalVariable local)
    {
        return new AssignmentExpression(HandBuiltModel.Node(), f.Count(local), HandBuiltModel.Literal(f.Int32, 1L), f.Int32);
    }
}