using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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
    public void AStructFieldItsConstructorStoresTwiceCannotBeEnded()
    {
        var ticket = Linear();
        var held = Hold(session, "Held", ticket);
        var twice = Constructor(Run(Assign(Read(held), New(ticket))), Run(Assign(Read(held), New(ticket))));

        var refused = Assert.Single(f.Model.Analyze(new StaleTargetAnalyzer(), twice.Body, [.. f.Types, session, ticket], session, twice));

        Assert.Equal("MIST0586", refused.Number.Value);
        Assert.Empty(f.Model.Analyze(new StaleTargetAnalyzer(), Constructor(Run(Assign(Read(held), New(ticket)))).Body, [.. f.Types, session, ticket], session, Constructor()));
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

    private IReadOnlyList<Diagnostic> Stale(Method member)
    {
        return f.Model.Analyze(new StaleTargetAnalyzer(), member.Body, [.. f.Types, session], session, member);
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

    private StructType Linear()
    {
        var ticket = HandBuiltModel.Struct("Ticket");
        ticket.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear, Accessibility = Accessibility.Public };
        ticket.MethodsList.Add(new Method("Drop", f.Void, [], default) { DeclaringType = ticket, Body = HandBuiltModel.Block() });
        ticket.ConstructorsList.Add(new Constructor("Ticket", ticket, [Parameter("id", f.Int32, OwnershipKind.Unrestricted)], default) { DeclaringType = ticket });
        return ticket;
    }
}