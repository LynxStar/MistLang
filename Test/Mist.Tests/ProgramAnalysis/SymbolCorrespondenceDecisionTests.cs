using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

// The correspondence a conformance judgment reads symbols through, built directly from slot and filler
// members and parameters. SymbolicImplicationTests holds the cases ContractImplication reaches through
// it: one answer per slot, conflicting fillers, positional parameters, out parameters and receivers.
[Trait("Tier", "1")]
public sealed class SymbolCorrespondenceDecisionTests
{
    private readonly IMistType integer = new HandBuiltModel().Type("Int32");

    // An abstract type reached under two closings asks for its slot twice. The same filler answering
    // both times is no conflict, so the slot still names the filler's value.
    [Fact]
    public void ASlotAnsweredByTheSameFillerUnderEveryClosingStillCorresponds()
    {
        var (slot, filler) = (Member("Count"), Member("Count"));

        var symbols = SymbolCorrespondence.OfMembers([(slot, filler), (slot, filler)]);

        Assert.True(symbols.SameMember(slot, filler));
    }

    // Slots are told apart by identity, not spelling: one filler answering two same-spelled slots of
    // different abstract types corresponds to each, and a third same-spelled slot whose fillers conflict
    // corresponds to neither filler without taking the other two slots with it.
    [Fact]
    public void EachSlotIsAnsweredOnItsOwnWhateverItsSpelling()
    {
        var (sized, counted, conflicted) = (Member("Count"), Member("Count"), Member("Count"));
        var (filler, other) = (Member("Count"), Member("Count"));

        var symbols = SymbolCorrespondence.OfMembers([(sized, filler), (counted, filler), (conflicted, filler), (conflicted, other)]);

        Assert.True(symbols.SameMember(sized, filler));
        Assert.True(symbols.SameMember(counted, filler));
        Assert.False(symbols.SameMember(conflicted, filler));
        Assert.False(symbols.SameMember(conflicted, other));
    }

    // A slot `Take(int first, params TArgs rest, int last)` whose pack is bound to two elements is filled
    // by four parameters, so the filler's third parameter is the pack's second element, not `last`.
    // Positions that cannot be trusted relate no parameter wrongly, and the member answers survive.
    [Fact]
    public void ParametersAPackShiftsRelateNoPositionButKeepTheMemberAnswers()
    {
        var (slot, filler) = (Member("Count"), Member("Count"));
        var pack = new TypeParameter("TArgs", 0, new Scope(null), null) { PackKind = TypePackKind.Unbracketed };
        var (first, rest, last) = (Parameter("first"), new Parameter("rest", new TupleType([new SpreadType(pack)])) { IsFlattened = true }, Parameter("last"));
        var (filledFirst, rest1, rest2, filledLast) = (Parameter("first"), Parameter("rest1"), Parameter("rest2"), Parameter("last"));

        var symbols = SymbolCorrespondence.OfMembers([(slot, filler)]).WithParameters([first, rest, last], [filledFirst, rest1, rest2, filledLast]);

        Assert.False(symbols.SameParameter(last, rest2));
        Assert.True(symbols.SameMember(slot, filler));
    }

    // A slot filled by its own default reads the same parameters on both sides, which name one value
    // whether or not positions correspond. Receivers that are not parameters correspond only by identity.
    [Fact]
    public void ASymbolCorrespondsToItselfAndOnlyItselfWhenNoPositionRelatesIt()
    {
        var parameter = Parameter("bound");
        var (local, spelledAlike) = (new LocalVariable("items", integer), new LocalVariable("items", integer));

        Assert.True(SymbolCorrespondence.None.SameParameter(parameter, parameter));
        Assert.True(SymbolCorrespondence.None.SameReceiver(local, local));
        Assert.False(SymbolCorrespondence.None.SameReceiver(local, spelledAlike));
    }

    private Property Member(string name)
    {
        return new Property(name, integer, DeclarationFragments.Public) { Getter = new PropertyAccessor() };
    }

    private Parameter Parameter(string name)
    {
        return new Parameter(name, integer);
    }
}