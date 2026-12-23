using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class UnknownViewReferenceTests
{
    private const string Copy = "the copy that 'Slot' gives on 'Box<unknown>', whose storage is reached only by narrowing the receiver to a concrete type";

    private readonly DeclarationFragments fragment = new();
    private readonly ClassType box;
    private readonly TypeParameter element;
    private readonly StructType point;
    private readonly Field x;

    public UnknownViewReferenceTests()
    {
        box = fragment.Class("Box");
        element = DeclarationFragments.Parameter(box, box.Scope, "T");
        point = HandBuiltModel.Struct("Point");
        x = OwnedSlotFragments.Hold(point, "X", Integer);
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("unknown", true, false, false)]
    [InlineData("unknown", true, true, true)]
    [InlineData("unknown", false, true, false)]
    [InlineData("Int32", true, true, false)]
    [InlineData("Int32", true, false, false)]
    public void AReferenceThatCannotLeaveTheClassIsACopy(string closing, bool returnsRef, bool lendsLocation, bool isCopy)
    {
        var call = Call(closing, point, returnsRef, lendsLocation);

        Assert.Equal(isCopy ? Copy : null, UnknownViewReferences.CopyOf(call));
        Assert.Equal(isCopy ? $"a field of {Copy}" : returnsRef ? null : "a field of the result of 'Slot'", StorageLocations.NotALocation(Read(call)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AReferenceToATypeClosedWithUnknownIsACopyHoweverItIsReached()
    {
        var pair = fragment.Built.Interner.GetOrCreateTupleType([UnknownType.Instance, Integer]);
        var written = fragment.Built.Interner.GetOrCreateTupleType([element, Integer]);
        var property = new Property("Slot", written, Returning) { DeclaringType = box };
        var read = new MemberAccessExpression(HandBuiltModel.Node(), View("unknown"), "Slot", pair, member: new PropertyResult(property, box, []));
        var indexed = new IndexExpression(HandBuiltModel.Node(), View("unknown"), HandBuiltModel.Literal(Integer), pair)
        {
            Indexer = new Indexer(written, [new Parameter("at", Integer)], Returning) { DeclaringType = box },
        };

        Assert.Equal(Copy, StorageLocations.NotAssignable(Call("unknown", pair, returnsRef: true, lendsLocation: false)));
        Assert.Equal(Copy, StorageLocations.NotAssignable(read));
        Assert.Equal(Copy.Replace("'Slot'", "the indexer", StringComparison.Ordinal), StorageLocations.NotAssignable(indexed));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("a member that writes the copy", true)]
    [InlineData("a member that writes a field of the copy", true)]
    [InlineData("a member that only reads", false)]
    [InlineData("a member of a returned location", false)]
    public void AMemberThatWritesItsReceiverIsNotCalledOnACopy(string called, bool isRefused)
    {
        var writes = called != "a member that only reads";
        Expression receiver = Call("unknown", point, returnsRef: true, lendsLocation: called != "a member of a returned location");
        var holder = point;
        if(called == "a member that writes a field of the copy")
        {
            var outer = HandBuiltModel.Struct("Outer");
            receiver = new MemberAccessExpression(HandBuiltModel.Node(), Call("unknown", outer, returnsRef: true, lendsLocation: true), "At", point,
                member: new FieldResult(OwnedSlotFragments.Hold(outer, "At", point), outer, []));
        }

        var own = new FieldReferenceExpression(HandBuiltModel.Node(), x);
        Expression body = writes ? new AssignmentExpression(HandBuiltModel.Node(), own, HandBuiltModel.Literal(Integer), Integer) : own;
        var bump = new Method("Bump", Integer, [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = holder,
            Body = HandBuiltModel.Block(OwnedSlotFragments.Run(body)),
        };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Bump", Integer);
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [], Integer, bump, []);

        var reported = fragment.Built.Analyze(new PositionAnalyzer(), HandBuiltModel.Block(OwnedSlotFragments.Run(call)));

        Assert.Equal(isRefused ? ["MIST0209"] : [], reported.Select(diagnostic => diagnostic.Number.Value));
        Assert.All(reported, diagnostic => Assert.Contains("so it cannot be the receiver of 'Bump', which writes to it", diagnostic.Message, StringComparison.Ordinal));
    }

    private IMistType Integer => fragment.Built.Type("Int32");

    private static MemberModifiers Returning => new() { Accessibility = Accessibility.Public, IsRef = true };

    private LocalReferenceExpression View(string closing)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("view", new ConstructedType(box, [closing == "unknown" ? UnknownType.Instance : fragment.Built.Type(closing)])));
    }

    private InvocationExpression Call(string closing, IMistType returns, bool returnsRef, bool lendsLocation)
    {
        var count = new Parameter("count", Integer, new ParameterModifier(false, lendsLocation, OwnershipKind.Unrestricted, lendsLocation ? ByRefDirection.Ref : ByRefDirection.None));
        var slot = new Method("Slot", returns, [count], Returning with { IsRef = returnsRef }) { DeclaringType = box, Body = HandBuiltModel.Block() };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), View(closing), "Slot", returns);
        var argument = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("count", Integer));
        return new InvocationExpression(HandBuiltModel.Node(), callee, [argument], returns, slot, [Integer]);
    }

    private MemberAccessExpression Read(Expression holder)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), holder, x.Name, x.Type, member: new FieldResult(x, point, []));
    }
}