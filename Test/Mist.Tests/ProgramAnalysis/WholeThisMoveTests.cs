using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// A struct constructor's store of an owned parameter into the whole of <c>this</c> moves the parameter into the value it
/// builds: the parameter is not released at the constructor's exit, and a later use of it is a use after a move. A lease is
/// not stored there.
/// </summary>
[Trait("Tier", "2")]
public sealed class WholeThisMoveTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("stores it into this whole", "None")]
    [InlineData("only lends it", "AtExit")]
    public void AnOwnedParameterStoredIntoThisWholeIsNotReleasedAtTheConstructorsExit(string shape, string expected)
    {
        var (constructor, given) = Building(shape);

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), LocalLifetimes.Plan(constructor.Body!, constructor).ReleaseOf(given));
    }

    [Theory]
    [InlineData("stores it into this whole and lends it after", "MIST0227")]
    [InlineData("lends it and stores it into this whole after", null)]
    [InlineData("stores a borrowed parameter into this whole", "MIST0508")]
    public void AnOwnedParameterStoredIntoThisWholeIsMovedAndALeaseIsNotStored(string shape, string? expected)
    {
        var (constructor, _) = Building(shape);
        var pack = (StructType)constructor.DeclaringType!;

        var reported = f.Model.Analyze(new OwnershipAnalyzer(), constructor.Body, [pack], pack, constructor);

        Assert.Equal(expected is null ? [] : [expected], reported.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(reported, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    private (Constructor Constructor, Parameter Given) Building(string shape)
    {
        var pack = HandBuiltModel.Struct("Pack");
        pack.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        pack.MethodsList.Add(new Method("Drop", f.Void, [], DeclarationFragments.Public) { DeclaringType = pack });
        var look = Static("Look", f.Void, Parameter("p", pack, OwnershipKind.Frozen));
        var tier = shape == "stores a borrowed parameter into this whole" ? OwnershipKind.Borrowed : OwnershipKind.Owned;
        var given = new Parameter("o", pack, new ParameterModifier(IsReadonly: false, IsRef: false, tier)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) };
        var bound = Bound(given);
        Statement store = Run(Assign(This(pack), Ref(bound, tier == OwnershipKind.Borrowed ? 37 : 0)));
        Statement lend = Run(Call(look, Ref(bound, 37)));
        Statement[] body = shape switch
        {
            "stores it into this whole" or "stores a borrowed parameter into this whole" => [store],
            "only lends it" => [lend],
            "stores it into this whole and lends it after" => [store, lend],
            _ => [lend, store],
        };
        var constructor = new Constructor("Pack", pack, [given], DeclarationFragments.Public)
        {
            DeclaringType = pack,
            Body = HandBuiltModel.Block(body),
            DeclarationNode = HandBuiltModel.Node(),
        };
        pack.ConstructorsList.Add(constructor);
        return (constructor, given);
    }
}