using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis.Ownership;

/// <summary>
/// Which drops the ownership check names for a type, read at the exit of a <c>with</c> scope that took a value of
/// it while a <c>Conn</c> is installed as <c>c</c> and an <c>Engine</c> as <c>x</c>. A drop that reads one of them
/// shows as a use of it. A constrained parameter may End without naming a drop, and the lookup also exposes member
/// order directly.
/// </summary>
[Trait("Tier", "2")]
public sealed class UsesTableDropsLookupTests
{
    private static readonly MemberModifiers Owned = new() { IsOwned = true };
    private static readonly MemberModifiers Linear = new() { Discipline = SubstructuralDiscipline.Linear };
    private static readonly string[] HandedBack = ["p:Replace"];
    private static readonly string[] Ends = ["q:End"];
    private static readonly string[] ReadsConn = ["c:Freeze", "q:End"];
    private static readonly string[] ReadsBoth = ["c:Freeze", "q:End", "x:Freeze"];

    private readonly NestedFragments n = new();
    private readonly UsesFragments u;
    private readonly ClassType closes;
    private readonly ClassType stops;

    public UsesTableDropsLookupTests()
    {
        u = n.U;
        closes = Dropping("Closes", n.Conn);
        stops = Dropping("Stops", u.F.Engine);
    }

    [Fact]
    public void AnAutoPropertysBackingSlotIsDroppedWithTheTypeThatDeclaresIt()
    {
        var pool = OwnedSlotFragments.Class("Pool", Owned);
        pool.PropertiesList.Add(Auto(pool, "Held", closes));

        Assert.Equal(ReadsConn, Ended(pool));
    }

    [Fact]
    public void AStructDropsTheSlotsItsBaseStructDeclares()
    {
        var hull = UsesFragments.Struct("Hull", Owned);
        hull.PropertiesList.Add(Auto(hull, "Held", closes));
        _ = OwnedSlotFragments.Hold(hull, "Kept", stops);
        var ship = UsesFragments.Struct("Ship", Owned);
        ship.BaseType = hull;

        Assert.Equal(ReadsBoth, Ended(ship));
    }

    [Fact]
    public void ASubclassThatHoldsSlotsOfItsOwnDropsThemAndRunsTheDropItsBaseDeclares()
    {
        var port = Dropping("Port", u.F.Engine);
        var dock = OwnedSlotFragments.Class("Dock", default);
        dock.BaseType = port;
        _ = OwnedSlotFragments.Hold(dock, "Held", closes);

        Assert.Equal(ReadsBoth, Ended(dock));
    }

    [Fact]
    public void ADeclaredDropStillOwesTheSlotsOfItsTypeAndTheDropItsBaseDeclares()
    {
        var port = Dropping("Port", u.F.Engine);
        var dock = OwnedSlotFragments.Class("Dock", default);
        dock.BaseType = port;
        _ = Drop(dock, null);
        _ = OwnedSlotFragments.Hold(dock, "Held", closes);

        Assert.Equal(ReadsBoth, Ended(dock));
    }

    [Fact]
    public void ASlotTypedByAConstrainedParameterStillRequiresReleaseWithNoNamedDrop()
    {
        Assert.Equal(Ends, Ended(Holding(TypeParameterConstraintKind.Relevant)));
        Assert.Equal(Ends, Ended(Holding(TypeParameterConstraintKind.Linear)));
        Assert.Equal(HandedBack, Ended(Holding(TypeParameterConstraintKind.Default)));
    }

    [Fact]
    public void ALinearParametersCandidateChargesItsReadAtTheEnd()
    {
        var token = new StructType("Token", "Resources", new Scope(null), null, null) { Modifiers = Linear };
        _ = Drop(token, n.Conn);
        var parameter = Parameter(OwnedSlotFragments.Class("Box<>", Owned), TypeParameterConstraintKind.Linear);

        Assert.Equal(ReadsConn, Ended(parameter, token));
    }

    [Fact]
    public void TwoLinearCandidatesAreNamedInProgramDeclarationOrder()
    {
        var zebra = OwnedSlotFragments.Class("Zebra", Linear);
        var ant = OwnedSlotFragments.Class("Ant", Linear);
        var first = Drop(zebra, n.Conn);
        var second = Drop(ant, u.F.Engine);
        var parameter = Parameter(OwnedSlotFragments.Class("Box<>", Owned), TypeParameterConstraintKind.Linear);

        Assert.Equal([first, second], NamedDrops(parameter, zebra, ant));
        Assert.Equal(ReadsBoth, Ended(parameter, zebra, ant));
    }

    [Theory]
    [InlineData(TypeParameterConstraintKind.Owned, SubstructuralDiscipline.None, SubstructuralDiscipline.Linear)]
    [InlineData(TypeParameterConstraintKind.Linear, SubstructuralDiscipline.Linear, SubstructuralDiscipline.Affine)]
    [InlineData(TypeParameterConstraintKind.Affine, SubstructuralDiscipline.Affine, SubstructuralDiscipline.Relevant)]
    [InlineData(TypeParameterConstraintKind.Relevant, SubstructuralDiscipline.Relevant, SubstructuralDiscipline.Affine)]
    public void TheDisciplineKeywordExcludesACandidateOfAnotherDiscipline(TypeParameterConstraintKind keyword, SubstructuralDiscipline discipline, SubstructuralDiscipline excluded)
    {
        var admitted = OwnedSlotFragments.Class("Admitted", new MemberModifiers { IsOwned = discipline == SubstructuralDiscipline.None, Discipline = discipline });
        var refused = OwnedSlotFragments.Class("Refused", new MemberModifiers { Discipline = excluded });
        var named = Drop(admitted, n.Conn);
        _ = Drop(refused, u.F.Engine);
        var parameter = Parameter(OwnedSlotFragments.Class("Box<>", Owned), keyword);

        Assert.Equal([named], NamedDrops(parameter, admitted, refused));
    }

    [Fact]
    public void AnAffineParameterCanNameALinearCandidate()
    {
        var token = OwnedSlotFragments.Class("Token", Linear);
        var named = Drop(token, n.Conn);
        var parameter = Parameter(OwnedSlotFragments.Class("Box<>", Owned), TypeParameterConstraintKind.Affine);

        Assert.Equal([named], NamedDrops(parameter, token));
    }

    [Fact]
    public void AnOwnedParameterCanNameTheDropOfASubclassThatInheritsOwnership()
    {
        var parent = OwnedSlotFragments.Class("Parent", Owned);
        _ = Drop(parent, null);
        var child = OwnedSlotFragments.Class("Child", default);
        child.BaseType = parent;
        _ = Drop(child, n.Conn);
        var parameter = Parameter(OwnedSlotFragments.Class("Box<>", Owned), TypeParameterConstraintKind.Owned);
        parameter.ConstraintsList.Add(new TypeConstraint(child));

        Assert.Equal(ReadsConn, Ended(parameter, parent, child));
    }

    [Fact]
    public void AClassBoundAdmitsASubclassAndExcludesAnotherClosing()
    {
        var basis = OwnedSlotFragments.Class("Base<>", Linear);
        _ = DeclarationFragments.Parameter(basis, basis.Scope, "T");
        var closed = new ConstructedType(basis, [u.F.Int32]);
        var admitted = OwnedSlotFragments.Class("Admitted", default);
        admitted.BaseType = closed;
        var refused = OwnedSlotFragments.Class("Refused", default);
        refused.BaseType = new ConstructedType(basis, [u.Text]);
        var named = Drop(admitted, n.Conn);
        var alternate = Drop(refused, u.F.Engine);
        var parameter = Parameter(OwnedSlotFragments.Class("Box<>", Owned), TypeParameterConstraintKind.Linear);
        parameter.ConstraintsList.Add(new TypeConstraint(closed));

        Assert.Equal([named], NamedDrops(parameter, admitted, refused));

        parameter.ConstraintsList[1] = new TypeConstraint(new ConstructedType(basis, [UnknownType.Instance]));
        Assert.Equal([named, alternate], NamedDrops(parameter, admitted, refused));
    }

    [Fact]
    public void EveryAbstractBoundMustBeSatisfied()
    {
        var first = Abstract("First", reads: null, declares: false);
        var second = Abstract("Second", reads: null, declares: false);
        var admitted = Conforming("Admitted", first);
        admitted.BaseAbstractTypes.Add(second);
        var refused = Conforming("Refused", first);
        var named = Drop(admitted, n.Conn);
        _ = Drop(refused, u.F.Engine);
        var parameter = Parameter(OwnedSlotFragments.Class("Box<>", Owned), TypeParameterConstraintKind.Owned);
        parameter.ConstraintsList.Add(new TypeConstraint(first));
        parameter.ConstraintsList.Add(new TypeConstraint(second));

        Assert.Equal([named], NamedDrops(parameter, admitted, refused));
    }

    [Fact]
    public void AParameterWithNoCandidateNamesNothingAndTheScopeStillEndsIt()
    {
        var parameter = Parameter(OwnedSlotFragments.Class("Box<>", Owned), TypeParameterConstraintKind.Linear);

        Assert.Empty(NamedDrops(parameter));
        Assert.Equal(Ends, Ended(parameter));
    }

    [Fact]
    public void AGenericSubclassHeldThroughItsClosedBaseNamesDropsOfItsOwnParameters()
    {
        var basis = OwnedSlotFragments.Class("Base<>", Owned);
        _ = DeclarationFragments.Parameter(basis, basis.Scope, "T");
        var closed = new ConstructedType(basis, [u.F.Int32]);
        var subclass = OwnedSlotFragments.Class("Subclass<>", default);
        subclass.BaseType = closed;
        var item = Parameter(subclass, TypeParameterConstraintKind.Linear);
        _ = OwnedSlotFragments.Hold(subclass, "Item", item);
        var token = OwnedSlotFragments.Class("Token", Linear);
        _ = Drop(token, n.Conn);

        Assert.Equal(ReadsConn, Ended(closed, basis, subclass, token));
    }

    [Fact]
    public void AGenericConformerNamesTheDropOfTheArgumentItsAbstractClosingFixes()
    {
        var sink = Abstract("Sink<>", reads: null);
        _ = DeclarationFragments.Parameter(sink, sink.Scope, "T");
        var bin = OwnedSlotFragments.Class("Bin<>", Owned);
        var item = Parameter(bin, TypeParameterConstraintKind.Owned);
        bin.BaseAbstractTypes.Add(new ConstructedType(sink, [item]));
        _ = OwnedSlotFragments.Hold(bin, "Item", item);
        var closed = new ConstructedType(sink, [closes]);

        Assert.Equal(ReadsConn, Ended(Holding("Holder", closed), bin, closes));
    }

    [Fact]
    public void AGenericCandidateNamesDropsThroughItsOwnParameters()
    {
        var bin = OwnedSlotFragments.Class("Bin<>", Linear);
        var item = Parameter(bin, TypeParameterConstraintKind.Owned);
        _ = OwnedSlotFragments.Hold(bin, "Item", item);
        var parameter = Parameter(OwnedSlotFragments.Class("Box<>", Owned), TypeParameterConstraintKind.Linear);

        Assert.Equal(ReadsConn, Ended(parameter, bin, closes));
    }

    [Fact]
    public void AParameterHeldByItsOwnCandidateExpandsOnce()
    {
        var loop = OwnedSlotFragments.Class("Loop<>", Linear);
        var item = Parameter(loop, TypeParameterConstraintKind.Linear);
        _ = OwnedSlotFragments.Hold(loop, "First", item);
        _ = OwnedSlotFragments.Hold(loop, "Second", item);
        var token = OwnedSlotFragments.Class("Token", Linear);
        var named = Drop(token, n.Conn);

        Assert.Equal([named], NamedDrops(loop, loop, token));
    }

    [Fact]
    public void TwoCandidatesCanHoldValuesTypedByEachOthersParameters()
    {
        var first = OwnedSlotFragments.Class("First<>", Linear);
        var affine = Parameter(first, TypeParameterConstraintKind.Affine);
        _ = OwnedSlotFragments.Hold(first, "Other", affine);
        var second = OwnedSlotFragments.Class("Second<>", new MemberModifiers { Discipline = SubstructuralDiscipline.Affine });
        var linear = Parameter(second, TypeParameterConstraintKind.Linear);
        _ = OwnedSlotFragments.Hold(second, "Other", linear);
        var namedFirst = Drop(first, n.Conn);
        var namedSecond = Drop(second, u.F.Engine);
        var parameter = Parameter(OwnedSlotFragments.Class("Box<>", Owned), TypeParameterConstraintKind.Linear);

        Assert.Equal([namedFirst, namedSecond], NamedDrops(parameter, first, second));
    }

    [Fact]
    public void AClosingThatReachesItsOpenCandidateStillNamesTheOpenParametersDrops()
    {
        var loop = OwnedSlotFragments.Class("Loop<,>", Linear);
        var item = Parameter(loop, TypeParameterConstraintKind.Owned);
        var recursive = DeclarationFragments.Parameter(loop, loop.Scope, "U");
        recursive.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        recursive.ConstraintsList.Add(new TypeConstraint(new ConstructedType(loop, [item, recursive])));
        _ = OwnedSlotFragments.Hold(loop, "Value", item);
        _ = OwnedSlotFragments.Hold(loop, "Recursive", recursive);
        var plain = OwnedSlotFragments.Class("Plain", Owned);

        Assert.Equal(ReadsConn, Ended(new ConstructedType(loop, [plain, recursive]), loop, plain, closes));
    }

    [Fact]
    public void AParameterCanNameACandidateThatReentersOverAnEverLargerArgument()
    {
        var loop = OwnedSlotFragments.Class("Loop<>", Linear);
        var item = Parameter(loop, TypeParameterConstraintKind.Owned);
        var larger = new ConstructedType(Pair(), [item, stops]);
        _ = OwnedSlotFragments.Hold(loop, "Next", new ConstructedType(loop, [larger]));
        var parameter = Parameter(OwnedSlotFragments.Class("Box<>", Owned), TypeParameterConstraintKind.Linear);

        Assert.Equal(ReadsBoth, Ended(parameter, loop, closes));
    }

    [Fact]
    public void TwoClosingsOfOneDefinitionHeldSideBySideAnswerTheSameInEitherFieldOrder()
    {
        var id = OwnedSlotFragments.Class("Id<>", Owned);
        _ = DeclarationFragments.Parameter(id, id.Scope, "T");
        _ = OwnedSlotFragments.Hold(id, "Value", u.F.Int32);
        var plain = new ConstructedType(id, [u.F.Int32]);
        var naming = new ConstructedType(id, [closes]);

        Assert.Equal(HandedBack, Ended(Holding("Ahead", plain, naming)));
        Assert.Equal(HandedBack, Ended(Holding("Behind", naming, plain)));
    }

    [Fact]
    public void AClosingMetInsideItsDefinitionsOwnExpansionAnswersTheSameWhicheverFieldComesFirst()
    {
        var loop = OwnedSlotFragments.Class("Loop<>", Owned);
        _ = DeclarationFragments.Parameter(loop, loop.Scope, "T");
        _ = OwnedSlotFragments.Hold(loop, "Again", new ConstructedType(loop, [closes]));
        var itself = new ConstructedType(loop, [closes]);
        var other = new ConstructedType(loop, [u.F.Int32]);

        Assert.Equal(HandedBack, Ended(itself));
        Assert.Equal(ReadsConn, Ended(Holding("Ahead", itself, other)));
        Assert.Equal(ReadsConn, Ended(Holding("Behind", other, itself)));
    }

    [Fact]
    public void TypesThatAllHoldEachOtherAreEachExpandedOnce()
    {
        var peers = Enumerable.Range(0, 16).Select(index => OwnedSlotFragments.Class($"Peer{index}", Owned)).ToList();

        foreach(var peer in peers)
        {
            foreach(var other in peers.Where(other => !ReferenceEquals(other, peer)))
            {
                _ = OwnedSlotFragments.Hold(peer, other.Name, other);
            }
        }

        _ = OwnedSlotFragments.Hold(peers[^1], "Held", closes);

        Assert.Equal(ReadsConn, Ended(peers[0]));
    }

    [Fact]
    public void ADefinitionThatReentersItsOwnExpansionThroughAnotherTypeEndsByTheDropsOfItsArguments()
    {
        var chain = OwnedSlotFragments.Class("Chain<>", Owned);
        var item = DeclarationFragments.Parameter(chain, chain.Scope, "T");
        var link = OwnedSlotFragments.Class("Link<>", Owned);
        var linked = DeclarationFragments.Parameter(link, link.Scope, "S");
        _ = OwnedSlotFragments.Hold(chain, "Value", item);
        _ = OwnedSlotFragments.Hold(chain, "Hop", new ConstructedType(link, [item]));
        _ = OwnedSlotFragments.Hold(link, "Back", new ConstructedType(chain, [new ConstructedType(Pair(), [linked, stops])]));

        Assert.Equal(ReadsBoth, Ended(new ConstructedType(chain, [closes])));
    }

    [Fact]
    public void AnAbstractTypeWhoseDropHandsBackItselfOverAnEverLargerArgumentEndsByTheDropsOfThoseArguments()
    {
        var grow = new AbstractType("Grow<>", "Probe", new Scope(null), null, null);
        var item = DeclarationFragments.Parameter(grow, grow.Scope, "T");
        _ = Drop(grow, null, new ConstructedType(grow, [new ConstructedType(Pair(), [item, stops])]));

        Assert.Equal(ReadsBoth, Ended(Holding("Holder", new ConstructedType(grow, [closes]))));
    }

    [Fact]
    public void ASlotABaseDeclaresIsClosedByTheArgumentsTheDerivingTypeGivesItsBase()
    {
        var crate = OwnedSlotFragments.Class("Crate<>", Owned);
        var item = DeclarationFragments.Parameter(crate, crate.Scope, "T");
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        _ = OwnedSlotFragments.Hold(crate, "Item", item);
        var full = OwnedSlotFragments.Class("Full", default);
        full.BaseType = new ConstructedType(crate, [closes]);

        Assert.Equal(ReadsConn, Ended(full));
    }

    [Fact]
    public void ABaseReachedThroughAGenericDerivingTypeIsClosedByTheArgumentsThatTypeWasGiven()
    {
        var crate = OwnedSlotFragments.Class("Crate<>", Owned);
        var item = DeclarationFragments.Parameter(crate, crate.Scope, "T");
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        _ = OwnedSlotFragments.Hold(crate, "Item", item);
        var tray = OwnedSlotFragments.Class("Tray<>", default);
        var passed = DeclarationFragments.Parameter(tray, tray.Scope, "U");
        passed.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        tray.BaseType = new ConstructedType(crate, [passed]);
        var full = OwnedSlotFragments.Class("Full", default);
        full.BaseType = new ConstructedType(tray, [closes]);

        Assert.Equal(ReadsConn, Ended(full));
    }

    [Fact]
    public void AValueADropHandsBackIsDroppedInTurn()
    {
        var box = OwnedSlotFragments.Class("Box<>", Owned);
        var item = DeclarationFragments.Parameter(box, box.Scope, "T");
        _ = Drop(box, u.F.Engine, item);

        Assert.Equal(ReadsBoth, Ended(new ConstructedType(box, [closes])));
    }

    [Fact]
    public void AValueTypedAsAClassRunsTheDropsOfWhicheverSubclassItHolds()
    {
        var shape = OwnedSlotFragments.Class("Shape", Owned);
        var circle = OwnedSlotFragments.Class("Circle<>", default);
        circle.BaseType = shape;
        var item = DeclarationFragments.Parameter(circle, circle.Scope, "T");
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        _ = OwnedSlotFragments.Hold(circle, "Item", item);
        var disc = OwnedSlotFragments.Class("Disc", default);
        disc.BaseType = new ConstructedType(circle, [closes]);
        _ = Drop(disc, u.F.Engine);

        Assert.Equal(ReadsBoth, Ended(shape, shape, circle, disc));
    }

    [Fact]
    public void ASlotTypedByAnAbstractTypeThatDeclaresDropRunsThatSlot()
    {
        var closable = new AbstractType("Closable", "Probe", new Scope(null), null, null);
        _ = Drop(closable, n.Conn);
        var holder = OwnedSlotFragments.Class("Holder", Owned);
        _ = OwnedSlotFragments.Hold(holder, "Held", closable);

        Assert.Equal(ReadsConn, Ended(holder));
    }

    [Fact]
    public void AValueTypedByAnAbstractTypeThatDeclaresDropRunsTheDropsOfTheSlotsAConformerHolds()
    {
        var closable = Abstract("Closable", n.Conn);
        var socket = Conforming("Socket", closable);
        _ = Drop(socket, null);
        _ = OwnedSlotFragments.Hold(socket, "Held", stops);

        Assert.Equal(ReadsBoth, Ended(Holding("Holder", closable), socket));
    }

    [Fact]
    public void AConformerReachedThroughItsBaseClassIsNamedWithTheBaseClosedByItsArguments()
    {
        var closable = Abstract("Closable", n.Conn);
        var stream = Conforming("Stream<>", closable);
        var item = DeclarationFragments.Parameter(stream, stream.Scope, "T");
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        _ = Drop(stream, null);
        _ = OwnedSlotFragments.Hold(stream, "Item", item);
        var file = OwnedSlotFragments.Class("File", default);
        file.BaseType = new ConstructedType(stream, [stops]);

        Assert.Equal(ReadsBoth, Ended(Holding("Holder", closable), stream, file));
    }

    [Fact]
    public void AConformerReachedThroughAnAbstractTypeThatExtendsTheFirstIsNamed()
    {
        var closable = Abstract("Closable", n.Conn);
        var socketlike = Abstract("Socketlike", reads: null, declares: false);
        socketlike.BaseAbstractTypes.Add(closable);
        var plug = Conforming("Plug", socketlike);
        _ = OwnedSlotFragments.Hold(plug, "Held", stops);

        Assert.Equal(ReadsBoth, Ended(Holding("Holder", closable), plug));
    }

    [Fact]
    public void AnAbstractTypeWithNoConformerNamesItsSlotAloneAndOneThatDeclaresNoDropNamesNothing()
    {
        var closable = Abstract("Closable", n.Conn);
        var loose = OwnedSlotFragments.Class("Loose", Owned);
        _ = OwnedSlotFragments.Hold(loose, "Held", stops);
        var plain = Abstract("Plain", reads: null, declares: false);
        var socket = Conforming("Socket", plain);
        _ = OwnedSlotFragments.Hold(socket, "Held", stops);

        Assert.Equal(ReadsConn, Ended(Holding("Holder", closable), loose, socket));
        Assert.Equal(HandedBack, Ended(Holding("Holder", plain), loose, socket));
    }

    [Fact]
    public void EveryConformerOfTheProgramIsNamed()
    {
        var closable = Abstract("Closable", reads: null);
        var socket = Conforming("Socket", closable);
        _ = OwnedSlotFragments.Hold(socket, "Held", closes);
        var pipe = Conforming("Pipe", closable);
        _ = OwnedSlotFragments.Hold(pipe, "Held", stops);

        Assert.Equal(ReadsBoth, Ended(Holding("Holder", closable), socket, pipe));
    }

    [Fact]
    public void ConformersThatHoldTheAbstractTypeOrEachOtherAreEachExpandedOnce()
    {
        var closable = Abstract("Closable", reads: null);
        var socket = Conforming("Socket", closable);
        var pipe = Conforming("Pipe", closable);
        _ = OwnedSlotFragments.Hold(socket, "Back", closable);
        _ = OwnedSlotFragments.Hold(socket, "Peer", pipe);
        _ = OwnedSlotFragments.Hold(socket, "Held", closes);
        _ = OwnedSlotFragments.Hold(pipe, "Peer", socket);
        _ = OwnedSlotFragments.Hold(pipe, "Held", stops);

        Assert.Equal(ReadsBoth, Ended(socket, socket, pipe));
        Assert.Equal(ReadsBoth, Ended(Holding("Holder", closable), socket, pipe));
    }

    [Fact]
    public void AGenericConformerNamesItsOwnSlotsAndItsParametersCandidates()
    {
        var closable = Abstract("Closable", reads: null);
        var bin = Conforming("Bin<>", closable);
        var item = DeclarationFragments.Parameter(bin, bin.Scope, "T");
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Linear));
        _ = OwnedSlotFragments.Hold(bin, "Item", item);
        _ = OwnedSlotFragments.Hold(bin, "Held", stops);

        Assert.Equal(["q:End", "x:Freeze"], Ended(Holding("Holder", closable), bin));

        var token = OwnedSlotFragments.Class("Token", Linear);
        _ = Drop(token, n.Conn);

        Assert.Equal(ReadsBoth, Ended(Holding("Holder", closable), bin, token));
    }

    [Fact]
    public void AConformanceThatAnswersDropWithAnotherMemberNamesThatMember()
    {
        var closable = Abstract("Closable", n.Conn);
        var pipe = OwnedSlotFragments.Class("Pipe", Owned);
        var close = new Method("Close", u.F.Void, [], default) { DeclaringType = pipe };
        pipe.MethodsList.Add(n.Signed(close, NestedFragments.Reading(u.F.Engine, Holder.Frozen)));
        var mapping = new MethodMapping(close, closable.MethodsList.Single(), closable);
        pipe.ConformancesList.Add(new ConformanceDeclaration(pipe, closable, "Probe", [mapping], [], HandBuiltModel.Node()));

        Assert.Equal(ReadsBoth, Ended(Holding("Holder", closable), pipe));
    }

    [Fact]
    public void AConformanceNamesOnlyTheMemberItAnswersDropWith()
    {
        var closable = Abstract("Closable", n.Conn);
        var flush = new Method("Flush", u.F.Void, [], default) { DeclaringType = closable };
        closable.MethodsList.Add(n.Signed(flush, MemberSignature.Nothing));
        var pipe = OwnedSlotFragments.Class("Pipe", Owned);
        var close = new Method("Close", u.F.Void, [], default) { DeclaringType = pipe };
        var push = new Method("Push", u.F.Void, [], default) { DeclaringType = pipe };
        pipe.MethodsList.Add(n.Signed(close, MemberSignature.Nothing));
        pipe.MethodsList.Add(n.Signed(push, NestedFragments.Reading(u.F.Engine, Holder.Frozen)));
        MethodMapping[] mappings = [new(close, closable.MethodsList[0], closable), new(push, flush, closable)];
        pipe.ConformancesList.Add(new ConformanceDeclaration(pipe, closable, "Probe", [.. mappings], [], HandBuiltModel.Node()));

        Assert.Equal(ReadsConn, Ended(Holding("Holder", closable), pipe));
    }

    [Fact]
    public void AStructConformerIsNamed()
    {
        var closable = Abstract("Closable", n.Conn);
        var cell = UsesFragments.Struct("Cell", Owned);
        cell.BaseAbstractTypes.Add(closable);
        _ = OwnedSlotFragments.Hold(cell, "Held", stops);

        Assert.Equal(ReadsBoth, Ended(Holding("Holder", closable), cell));
    }

    [Fact]
    public void ASubclassOfATypeThatConformsByADeclarationIsNamedWithItsBaseClosedByItsArguments()
    {
        var closable = Abstract("Closable", n.Conn);
        var pipe = OwnedSlotFragments.Class("Pipe<>", Owned);
        var item = DeclarationFragments.Parameter(pipe, pipe.Scope, "T");
        item.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        _ = OwnedSlotFragments.Hold(pipe, "Item", item);
        pipe.ConformancesList.Add(new ConformanceDeclaration(pipe, closable, "Probe", [], [], HandBuiltModel.Node()));
        var tube = OwnedSlotFragments.Class("Tube", default);
        tube.BaseType = new ConstructedType(pipe, [stops]);

        Assert.Equal(ReadsBoth, Ended(Holding("Holder", closable), pipe, tube));
    }

    private string[] Ended(IMistType type, params MistType[] program)
    {
        var scope = NestedFragments.With(UsesFragments.Ref(u.Local("p", type)), u.Local("q", type, Holder.Borrowed));
        var conn = NestedFragments.With(UsesFragments.Ref(u.Local("h", n.Conn)), u.Local("c", n.Conn, Holder.Borrowed), scope);
        var outer = NestedFragments.With(UsesFragments.Ref(u.Local("e", u.F.Engine)), u.Local("x", u.F.Engine, Holder.Borrowed), conn);
        var view = n.View(outer) with { Clones = new CloneDerivation(program) };

        return [.. UsesFragments.Uses(UsesTable.WithExit(scope, view)).Order(StringComparer.Ordinal)];
    }

    private List<Method?> NamedDrops(IMistType type, params MistType[] program)
    {
        return UsesTable.Drops(type, n.View() with { Clones = new CloneDerivation(program) });
    }

    private AbstractType Abstract(string name, IMistType? reads, bool declares = true)
    {
        var type = new AbstractType(name, "Probe", new Scope(null), null, null);

        if(declares)
        {
            _ = Drop(type, reads);
        }

        return type;
    }

    private static ClassType Conforming(string name, AbstractType conformed)
    {
        var type = OwnedSlotFragments.Class(name, Owned);
        type.BaseAbstractTypes.Add(conformed);
        return type;
    }

    private ClassType Dropping(string name, IMistType reads)
    {
        var type = OwnedSlotFragments.Class(name, Owned);
        _ = Drop(type, reads);
        return type;
    }

    private Method Drop(MemberType type, IMistType? reads, IMistType? returns = null)
    {
        var drop = new Method("Drop", returns ?? u.F.Void, [], default) { DeclaringType = type };
        type.MethodsList.Add(n.Signed(drop, reads is null ? MemberSignature.Nothing : NestedFragments.Reading(reads, Holder.Frozen)));
        return drop;
    }

    private static ClassType Holding(TypeParameterConstraintKind constraint)
    {
        var bin = OwnedSlotFragments.Class($"Bin{constraint}<>", Owned);
        _ = OwnedSlotFragments.Hold(bin, "Item", Parameter(bin, constraint));
        return bin;
    }

    private static TypeParameter Parameter(MemberType owner, TypeParameterConstraintKind constraint)
    {
        var item = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        item.ConstraintsList.Add(new KeywordConstraint(constraint));
        return item;
    }

    private static ClassType Holding(string name, params IMistType[] held)
    {
        var holder = OwnedSlotFragments.Class(name, Owned);

        foreach(var type in held)
        {
            _ = OwnedSlotFragments.Hold(holder, $"Slot{holder.FieldsList.Count}", type);
        }

        return holder;
    }

    private static ClassType Pair()
    {
        var pair = OwnedSlotFragments.Class("Pair<,>", Owned);
        _ = OwnedSlotFragments.Hold(pair, "First", DeclarationFragments.Parameter(pair, pair.Scope, "A"));
        _ = OwnedSlotFragments.Hold(pair, "Second", DeclarationFragments.Parameter(pair, pair.Scope, "B"));
        return pair;
    }

    private static Property Auto(MemberType owner, string name, IMistType type)
    {
        return new Property(name, type, default) { DeclaringType = owner, Getter = new PropertyAccessor { IsAuto = true } };
    }
}