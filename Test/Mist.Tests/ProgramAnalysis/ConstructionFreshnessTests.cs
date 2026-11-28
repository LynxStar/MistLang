using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 1.3: a construction of an owned value is owned from its creation, so it is fresh wherever its
/// constructor keeps <c>this</c> private (<see cref="ThisEscapes"/>), and a construction of a ref struct of an owned type is
/// no view of another value (<see cref="Origins"/>, <see cref="FreshReturns"/>).
/// </summary>
[Trait("Tier", "2")]
public sealed class ConstructionFreshnessTests
{
    private static readonly IMistType Void = HandBuiltModel.Struct("Void");

    [Theory]
    [InlineData("stores a construction into this whole", false)]
    [InlineData("stores into this what a member with no body returns for it", true)]
    [InlineData("stores an owned parameter into this whole", false)]
    [InlineData("stores a borrowed parameter into this whole", false)]
    [InlineData("stores a readonly ref parameter into this whole", false)]
    [InlineData("stores a construction into this whole after storing a field", false)]
    [InlineData("stores an owned parameter into this whole and then hands this out", true)]
    [InlineData("moves this into an owned parameter inside a local function it calls", false)]
    [InlineData("runs a member with no body on this inside a local function it calls", true)]
    [InlineData("swaps this with an owned parameter", false)]
    [InlineData("calls its synthesized Drop on this", false)]
    [InlineData("calls a member with no body on this", true)]
    public void AConstructionIsFreshWhereItsConstructorKeepsThisPrivate(string constructor, bool retains)
    {
        var grip = Linear(HandBuiltModel.Struct("Grip"));
        var ticket = Linear(HandBuiltModel.Struct("Ticket"));
        var held = Hold(grip, "T", ticket);
        var peek = new Method("Peek", grip, [], DeclarationFragments.Public) { DeclaringType = grip };
        var take = Static("Take", Void, Parameter("g", grip, OwnershipKind.Owned));
        var drop = new Method("Drop", Void, [], DeclarationFragments.Public) { DeclaringType = grip, IsSynthesizedDrop = true };
        var given = constructor.Contains("readonly ref", StringComparison.Ordinal)
            ? new Parameter("o", grip, new ParameterModifier(IsReadonly: true, IsRef: true, OwnershipKind.Unrestricted))
            : Parameter("o", grip, constructor.Contains("borrowed", StringComparison.Ordinal) ? OwnershipKind.Borrowed : OwnershipKind.Owned);
        var plain = new Constructor("Grip", grip, [], DeclarationFragments.Public) { DeclaringType = grip, Body = HandBuiltModel.Block() };
        var whole = Run(Assign(This(grip), new NewExpression(HandBuiltModel.Node(), grip, [], plain, [], [])));
        var statements = constructor switch
        {
            "stores a construction into this whole" => [whole],
            "stores into this what a member with no body returns for it" => [Run(Assign(This(grip), CallOn(This(grip), peek)))],
            "stores an owned parameter into this whole" or "stores a borrowed parameter into this whole" or "stores a readonly ref parameter into this whole"
                => [Run(Assign(This(grip), Ref(Bound(given))))],
            "stores an owned parameter into this whole and then hands this out" => [Run(Assign(This(grip), Ref(Bound(given)))), .. Local(CallOn(This(grip), peek))],
            "stores a construction into this whole after storing a field" => [Run(Assign(Access(This(grip), held), New(ticket))), whole],
            "moves this into an owned parameter inside a local function it calls" => Local(Pass(take, This(grip))),
            "swaps this with an owned parameter" => [Run(new SwapExpression(HandBuiltModel.Node(), This(grip), Ref(Bound(given)), Void))],
            "calls its synthesized Drop on this" => [Run(CallOn(This(grip), drop))],
            "calls a member with no body on this" => [Run(CallOn(This(grip), peek))],
            _ => Local(CallOn(This(grip), peek)),
        };
        var make = new Constructor("Grip", grip, [given], DeclarationFragments.Public) { DeclaringType = grip, Body = HandBuiltModel.Block(statements) };
        grip.ConstructorsList.AddRange([plain, make]);
        grip.MethodsList.Add(peek);

        Assert.Equal(retains, LocalOwnership.Retains(new NewExpression(HandBuiltModel.Node(), grip, [], make, [], [])));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFieldStoreAfterAStoreIntoThisWholeOverwritesWhatThatStoreGaveIt(bool stored)
    {
        var grip = Linear(HandBuiltModel.Struct("Grip"));
        var ticket = Linear(HandBuiltModel.Struct("Ticket"));
        var field = Assign(Access(This(grip), Hold(grip, "T", ticket)), New(ticket));
        var body = stored ? HandBuiltModel.Block(Run(Assign(This(grip), New(grip))), Run(field)) : HandBuiltModel.Block(Run(field));
        var make = new Constructor("Grip", grip, [], DeclarationFragments.Public) { DeclaringType = grip, Body = body };

        Assert.Equal(stored ? ConstructorStore.Overwrite : ConstructorStore.First, EndedValues.StoreOf(make, field));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AMemberReturningAConstructionOfARefStructReturnsFreshOnlyWhereItsTypeIsOwned(bool linear, bool unfresh)
    {
        var lease = HandBuiltModel.Struct("Lease");
        lease.Modifiers = new MemberModifiers { IsRef = true, Discipline = linear ? SubstructuralDiscipline.Linear : SubstructuralDiscipline.None };
        var make = new Method("Make", lease, [], DeclarationFragments.Public with { IsStatic = true })
        {
            ReturnOwnership = OwnershipKind.Owned,
            Body = HandBuiltModel.Block(new ReturnStatement(New(lease), lease)),
        };

        Assert.Equal(unfresh, new FreshReturns(new HandBuiltModel().Model.Clones).Unfresh(make).Any());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AConstructionOfARefStructIsOwnedOnlyWhereItsTypeIsOwned(bool linear)
    {
        var lease = HandBuiltModel.Struct("Lease");
        lease.Modifiers = new MemberModifiers { IsRef = true, Discipline = linear ? SubstructuralDiscipline.Linear : SubstructuralDiscipline.None };
        var made = new NewExpression(HandBuiltModel.Node(), lease, [], null, [], []);
        var body = HandBuiltModel.Block(Run(made));

        Assert.Equal(linear ? Origin.Own : Origin.External, new Origins(body, member: null, ScopeKind.Readonly).Of(made));
    }

    private static StructType Linear(StructType type)
    {
        type.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        return type;
    }

    private static Statement[] Local(Expression use)
    {
        var function = new Method("K", Void, [], default) { Body = HandBuiltModel.Block(Run(use)) };
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), function), [], Void, function, []);
        return [new LocalFunctionStatement(function, []), Run(call)];
    }

    private static InvocationExpression Pass(Method method, params Expression[] arguments)
    {
        return new InvocationExpression(
            HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, method.ReturnType, method,
            [.. method.ParametersList.Select(parameter => parameter.Type)]);
    }
}