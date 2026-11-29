using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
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
/// A struct constructor's store of an owned parameter or local into the whole of <c>this</c> moves it into the value it
/// builds, whatever the struct's discipline: it is not released at the constructor's exit, and a later use of it is a use
/// after a move. A field is never moved out of that way (ownership-v3 Requirement 9.1), and a lease is not stored there;
/// each is reported once.
/// </summary>
[Trait("Tier", "2")]
public sealed class WholeThisMoveTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData("stores it into this whole", "None")]
    [InlineData("only lends it", "AtExit")]
    [InlineData("stores an owned local into this whole", "None")]
    [InlineData("only lends an owned local", "AtExit")]
    public void AnOwnedValueStoredIntoThisWholeIsNotReleasedAtTheConstructorsExit(string shape, string expected)
    {
        var (constructor, given) = Building(shape, "linear");

        Assert.Equal(Enum.Parse<LifetimeRelease>(expected), LocalLifetimes.Plan(constructor.Body!, constructor).ReleaseOf(given));
    }

    [Theory]
    [InlineData("stores it into this whole and lends it after", "linear", "MIST0227")]
    [InlineData("lends it and stores it into this whole after", "linear", null)]
    [InlineData("stores it into this whole and lends it after", "affine", "MIST0227")]
    [InlineData("stores it into this whole", "affine", null)]
    [InlineData("stores it into this whole and lends it after", "owned", "MIST0227")]
    [InlineData("stores it into this whole", "owned", null)]
    [InlineData("stores it into this whole and lends it after", "generic", "MIST0227")]
    [InlineData("stores it into this whole", "generic", null)]
    [InlineData("stores an owned local into this whole and lends it after", "linear", "MIST0227")]
    [InlineData("stores an owned local into this whole", "linear", null)]
    [InlineData("stores a field of an owned parameter into this whole", "linear", "MIST0584")]
    [InlineData("stores a field of a borrowed parameter into this whole", "linear", "MIST0508,MIST0584")]
    [InlineData("stores a borrowed parameter into this whole", "linear", "MIST0508,MIST0229,MIST0264")]
    [InlineData("stores a local leasing a frozen parameter into this whole", "linear", "MIST0508,MIST0229,MIST0264")]
    public void AnOwnedValueStoredIntoThisWholeIsMovedAndAFieldOrALeaseIsRefused(string shape, string kind, string? expected)
    {
        var (constructor, _) = Building(shape, kind);
        var pack = (StructType)constructor.DeclaringType!;
        IProgramAnalyzer[] analyzers = [new OwnershipAnalyzer(), new SlotMoveAnalyzer()];

        var reported = analyzers.SelectMany(analyzer => f.Model.Analyze(analyzer, constructor.Body, [pack], pack, constructor)).ToList();

        Assert.Equal(expected is null ? [] : expected.Split(','), reported.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(reported, diagnostic => Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset));
    }

    private (Constructor Constructor, object Given) Building(string shape, string kind)
    {
        var pack = HandBuiltModel.Struct("Pack");
        pack.Modifiers = kind switch
        {
            "affine" => new MemberModifiers { Discipline = SubstructuralDiscipline.Affine },
            "owned" => new MemberModifiers { IsOwned = true },
            _ => new MemberModifiers { Discipline = SubstructuralDiscipline.Linear },
        };
        pack.MethodsList.Add(new Method("Drop", f.Void, [], DeclarationFragments.Public) { DeclaringType = pack });
        IMistType self = pack;
        if(kind == "generic")
        {
            var item = new TypeParameter("T", 0, new Scope(null), null);
            item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
            pack.TypeParametersList.Add(item);
            _ = Hold(pack, "Item", item);
            self = f.Model.Interner.GetOrCreateConstructedType(pack, [item]);
        }
        else
        {
            _ = Hold(pack, "T", kind == "affine" ? f.Pass : kind == "owned" ? f.Engine : f.Ticket);
        }

        var outer = Class("Outer", new MemberModifiers { Discipline = SubstructuralDiscipline.Linear });
        var inside = Hold(outer, "P", self);
        var look = Static("Look", f.Void, Parameter("p", self, OwnershipKind.Frozen));
        var fielded = shape.Contains("a field of", StringComparison.Ordinal);
        var tier = shape.Contains("borrowed", StringComparison.Ordinal) ? OwnershipKind.Borrowed : shape.Contains("frozen", StringComparison.Ordinal) ? OwnershipKind.Frozen : OwnershipKind.Owned;
        var given = new Parameter("o", fielded ? outer : self, new ParameterModifier(IsReadonly: false, IsRef: false, tier)) { DeclarationNode = DeclarationFragments.At<ParameterNode>(0) };
        var bound = Bound(given);
        var local = Local("x", self, shape.Contains("owned local", StringComparison.Ordinal) ? OwnershipKind.Owned : OwnershipKind.Unrestricted, infers: shape.Contains("leasing", StringComparison.Ordinal));
        var declared = Declare(local, shape.Contains("owned local", StringComparison.Ordinal) ? New(self) : Ref(bound));
        var stored = shape.Contains("local", StringComparison.Ordinal) ? local : bound;
        Expression value = fielded ? Access(Ref(bound), inside, 37) : Ref(stored, tier == OwnershipKind.Owned ? 0 : 37);
        Statement store = Run(Assign(This(self), value));
        Statement lend = Run(Call(look, Ref(stored, 37)));
        Statement[] body = shape switch
        {
            "only lends it" => [lend],
            "only lends an owned local" => [declared, lend],
            "stores it into this whole and lends it after" => [store, lend],
            "lends it and stores it into this whole after" => [lend, store],
            "stores an owned local into this whole" or "stores a local leasing a frozen parameter into this whole" => [declared, store],
            "stores an owned local into this whole and lends it after" => [declared, store, lend],
            _ => [store],
        };
        var constructor = new Constructor("Pack", self, [given], DeclarationFragments.Public)
        {
            DeclaringType = pack,
            Body = HandBuiltModel.Block(body),
            DeclarationNode = HandBuiltModel.Node(),
        };
        pack.ConstructorsList.Add(constructor);
        return (constructor, shape.Contains("owned local", StringComparison.Ordinal) ? local : given);
    }
}