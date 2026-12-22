using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// Which unrelated constituents of a union could hold a value the erased test takes, so that the length they
/// leave open leaves the test unestablished (runtime-dependent-values Requirement 9.2).
/// </summary>
[Trait("Tier", "1")]
public sealed class ErasedArgumentDescendantTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly AbstractType root = Library("Root<>");
    private readonly AbstractType left = Library("Left<>");
    private readonly AbstractType right = Library("Right<>");
    private readonly AbstractType keyed = Library("Keyed<,>");
    private readonly ConstructedType four;
    private readonly ConstructedType unsized;

    public ErasedArgumentDescendantTests()
    {
        four = slots.ArrayOf(slots.Literal(4));
        unsized = slots.ArrayOf(new UnknownValueType(slots.Int));
        _ = DeclarationFragments.Parameter(root, root.Scope, "T");
        _ = DeclarationFragments.Parameter(keyed, keyed.Scope, "TKey");

        foreach(var narrower in new[] { left, right })
        {
            narrower.BaseAbstractTypes.Add(slots.Closed(root, DeclarationFragments.Parameter(narrower, narrower.Scope, "T")));
        }

        keyed.BaseAbstractTypes.Add(slots.Closed(root, DeclarationFragments.Parameter(keyed, keyed.Scope, "T")));
    }

    [Fact]
    public void TwoLibraryAbstractsAreSettledOnlyByWhatTheirSharedAncestorSays()
    {
        var tested = slots.Closed(right, four);

        Assert.Same(tested, Unstated(tested, slots.Closed(left, unsized)));
        Assert.Null(Unstated(tested, slots.Closed(left, four)));
        Assert.Null(Unstated(tested, slots.Closed(left, slots.Int)));
    }

    [Fact]
    public void ALengthTheSharedAncestorDoesNotCarryIsUnstated()
    {
        var tested = slots.Closed(keyed, four, slots.Int);

        Assert.Same(tested, Unstated(tested, slots.Closed(left, slots.Int)));
    }

    [Fact]
    public void ALibraryAbstractThatSharesNothingWithTheTestedOneLeavesItUnstated()
    {
        var marker = Library("Marker");
        var tested = slots.Closed(right, four);

        Assert.Same(tested, Unstated(tested, marker));
        Assert.Null(Unstated(tested, new AbstractType("Own", "Probe", new(null), null, null)));
    }

    [Fact]
    public void ALibraryClassIsJoinedToAnAbstractOnlyByAKnownDescendant()
    {
        var marker = Library("Marker");
        var held = HandBuiltModel.Class("Held<>");
        _ = DeclarationFragments.Parameter(held, held.Scope, "T");
        var narrower = HandBuiltModel.Class("Narrower<>");
        narrower.BaseType = slots.Closed(held, DeclarationFragments.Parameter(narrower, narrower.Scope, "T"));
        narrower.BaseAbstractTypes.Add(marker);
        var tested = slots.Closed(held, four);

        Assert.Null(Unstated(tested, marker));

        using(ErasedArguments.Enter([narrower]))
        {
            Assert.Same(tested, Unstated(tested, marker));
        }
    }

    [Fact]
    public void ADescendantThatForwardsOneParameterToBothCarriesTheHeldArgumentAcross()
    {
        var (first, second) = (new AbstractType("First<>", "Probe", new(null), null, null), new AbstractType("Second<>", "Probe", new(null), null, null));
        _ = DeclarationFragments.Parameter(first, first.Scope, "T");
        _ = DeclarationFragments.Parameter(second, second.Scope, "T");
        var both = HandBuiltModel.Class("Both<>");
        var forwarded = DeclarationFragments.Parameter(both, both.Scope, "T");
        both.BaseAbstractTypes.Add(slots.Closed(first, forwarded));
        both.BaseAbstractTypes.Add(slots.Closed(second, forwarded));
        var tested = slots.Closed(second, four);

        using var known = ErasedArguments.Enter([both]);

        Assert.Same(tested, Unstated(tested, slots.Closed(first, unsized)));
        Assert.Null(Unstated(tested, slots.Closed(first, four)));
        Assert.Null(Unstated(tested, slots.Closed(first, slots.Int)));
    }

    [Fact]
    public void AnArrayIsHeldAsTheAbstractsTheRuntimeGivesIt()
    {
        var list = new AbstractType("IList<>", "System.Collections.Generic", new(null), null, null) { ClrMetadataName = "System.Collections.Generic.IList`1" };
        _ = DeclarationFragments.Parameter(list, list.Scope, "T");
        var tested = slots.Closed(list, four);

        using var known = ErasedArguments.Enter([list]);

        Assert.Same(tested, Unstated(tested, slots.Closed(slots.Array, unsized, slots.Literal(1))));
        Assert.Null(Unstated(tested, slots.Closed(slots.Array, four, slots.Literal(1))));
    }

    [Fact]
    public void ALibraryAbstractClosedOverANarrowerArgumentIsHeldAsTheWiderClosing()
    {
        var tested = slots.Closed(root, slots.Closed(root, four));

        Assert.Same(tested, Unstated(tested, slots.Closed(root, slots.Closed(left, unsized))));
        Assert.Null(Unstated(tested, slots.Closed(root, slots.Closed(left, four))));
        Assert.Null(Unstated(tested, slots.Closed(root, slots.Closed(left, slots.Int))));
    }

    private static IMistType? Unstated(ConstructedType tested, IMistType other)
    {
        return ErasedArguments.Unstated(tested, new UnionType([other, tested]));
    }

    private static AbstractType Library(string name)
    {
        return new AbstractType(name, "Library", new(null), null, null) { ClrMetadataName = $"Library.{name}" };
    }
}