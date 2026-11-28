using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// drop-semantics 10.4 over hand-built bodies: an explicit call of a holder's synthesized <c>Drop</c> consumes the holder as
/// a declared one does, so a later use is a use after a move, nothing is released again at scope exit, and inside a
/// <c>with</c> that installed one of its fields the call is refused. A constructor's <c>this</c> gives no owned access, so a
/// <c>Drop</c> on it, synthesized or declared, is refused there.
/// </summary>
[Trait("Tier", "2")]
public sealed class SynthesizedDropConsumptionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("drops it and then reads a field", "MIST0227")]
    [InlineData("drops it twice", "MIST0227")]
    [InlineData("reads a field and then drops it", null)]
    [InlineData("drops it inside a with that installed a field", "MIST0479")]
    [InlineData("drops it after a with that installed a field", null)]
    public void AnExplicitSynthesizedDropConsumesTheHolder(string shape, string? expected)
    {
        var h = f.Local("h", f.Holder, OwnershipKind.Owned);
        var read = Run(f.Call(f.Peek, OwnedSlotFragments.Access(Ref(h), f.First)));
        Statement[] acts = shape switch
        {
            "drops it and then reads a field" => [Run(Dropping(h)), read],
            "drops it twice" => [Run(Dropping(h)), Run(Dropping(h))],
            "reads a field and then drops it" => [read, Run(Dropping(h))],
            "drops it inside a with that installed a field" => [With(OwnedSlotFragments.Access(Ref(h), f.First), HandBuiltModel.Block(Run(Dropping(h))))],
            _ => [With(OwnedSlotFragments.Access(Ref(h), f.First), HandBuiltModel.Block()), Run(Dropping(h))],
        };

        var found = f.AnalyzeMoves(HandBuiltModel.Block([Declare(h, f.New(1, f.Holder)), .. acts]));

        Assert.Equal(expected is null ? [] : [expected], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [InlineData(true, "None")]
    [InlineData(false, "AtExit")]
    public void AHolderDroppedExplicitlyIsNotReleasedAgainAtScopeExit(bool drops, string expected)
    {
        var h = f.Local("h", f.Holder, OwnershipKind.Owned);
        var body = drops ? HandBuiltModel.Block(Declare(h, f.New(1, f.Holder)), Run(Dropping(h))) : HandBuiltModel.Block(Declare(h, f.New(1, f.Holder)));

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), LocalLifetimes.Plan(body).ReleaseOf(h));
    }

    [Theory]
    [InlineData("drops this with its synthesized Drop", "MIST0231")]
    [InlineData("drops this with its declared Drop", "MIST0231")]
    [InlineData("drops an owned local holder", null)]
    public void AConstructorMayNotDropThis(string shape, string? expected)
    {
        var declared = shape == "drops this with its declared Drop";
        var type = declared ? f.Token : f.Holder;
        var local = f.Local("h", f.Holder, OwnershipKind.Owned);
        Statement[] body = shape == "drops an owned local holder"
            ? [Declare(local, f.New(1, f.Holder)), Run(Dropping(local))]
            : [Run(Call(new ThisExpression(HandBuiltModel.Node(37), type), declared ? type.MethodsList.Single(method => method.Name == "Drop") : Synthesized()))];
        var constructor = new Constructor(type.Name, type, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = type,
            Body = HandBuiltModel.Block(body),
            DeclarationNode = HandBuiltModel.Node(),
        };
        type.ConstructorsList.Add(constructor);

        var found = f.Model.Analyze(new OwnershipAnalyzer(), constructor.Body, [f.Token, f.Holder], type, constructor);

        Assert.Equal(expected is null ? [] : [expected], found.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(found, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    private Method Synthesized()
    {
        return f.Holder.SynthesizedDrop ??= new Method("Drop", f.Void, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = f.Holder,
            IsSynthesizedDrop = true,
        };
    }

    private InvocationExpression Dropping(LocalVariable holder)
    {
        return Call(Ref(holder), Synthesized());
    }

    private static InvocationExpression Call(Expression receiver, Method drop)
    {
        var callee = new MemberAccessExpression(receiver.Node, receiver, "Drop", drop.ReturnType);
        return new InvocationExpression(receiver.Node, callee, [], drop.ReturnType, drop, []);
    }
}