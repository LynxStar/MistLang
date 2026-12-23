using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

public sealed class UnknownViewPlaceTests
{
    private readonly DeclarationFragments fragment = new();
    private readonly StructType point;
    private readonly StructType pair;
    private readonly Field x;
    private readonly Field first;
    private readonly Field count;
    private readonly Method raise;

    public UnknownViewPlaceTests()
    {
        point = fragment.Struct("Point");
        x = OwnedSlotFragments.Hold(point, "X", Integer);
        pair = fragment.Struct("Pair");
        first = OwnedSlotFragments.Hold(pair, "First", DeclarationFragments.Parameter(pair, pair.Scope, "A"));
        count = OwnedSlotFragments.Hold(pair, "Count", Integer);
        var stored = OwnedSlotFragments.Assign(new FieldReferenceExpression(HandBuiltModel.Node(), count), HandBuiltModel.Literal(Integer));
        raise = new Method("Raise", Integer, [], DeclarationFragments.Public) { DeclaringType = pair, Body = HandBuiltModel.Block(OwnedSlotFragments.Run(stored)) };
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(false, true, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(true, false, false)]
    public void AValueWhoseTypeHoldsUnknownIsACopyWhereItsHolderDoes(bool isStruct, bool isUnknown, bool isCopy)
    {
        var held = Held(isStruct, isUnknown ? UnknownType.Instance : Integer);
        var description = "the copy that 'Slot' gives on 'Box<unknown>', whose storage is reached only by narrowing the receiver to a concrete type";

        Assert.Equal(isCopy ? description : null, UnknownViewPlaces.CopyWritten(held));
        Assert.Equal(isCopy ? $"a field of {description}" : null, StorageLocations.NotAssignable(Read(held, first, UnknownType.Instance)));
    }

    [Fact]
    [Trait("Tier", "1")]
    public void AFieldWhoseTypeCSharpCanNameIsReachedInsideTheCopy()
    {
        var holder = Holder(isStruct: false);
        var at = OwnedSlotFragments.Hold(holder, "At", point);
        var view = View(holder, UnknownType.Instance);
        var held = Held(isStruct: false, UnknownType.Instance);

        Assert.Null(StorageLocations.NotAssignable(Read(Read(view, at, point), x, Integer)));
        Assert.Null(StorageLocations.NotAssignable(Read(held, count, Integer)));
        Assert.Null(StorageLocations.NotAssignable(held));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void AMemberThatWritesIsNotCalledOnAValueHeldThroughUnknown(bool isUnknown, bool isRefused)
    {
        var held = Held(isStruct: false, isUnknown ? UnknownType.Instance : Integer);
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), held, "Raise", Integer);
        var call = new InvocationExpression(HandBuiltModel.Node(), callee, [], Integer, raise, []);

        var reported = fragment.Built.Analyze(new PositionAnalyzer(), HandBuiltModel.Block(OwnedSlotFragments.Run(call)));

        Assert.Equal(isRefused ? ["MIST0209"] : [], reported.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void AReferenceIntoAValueHeldThroughUnknownIsRefused(bool isUnknown, bool isRefused)
    {
        var closing = isUnknown ? UnknownType.Instance : Integer;
        var alias = new LocalVariable("alias", closing) { IsRef = true };
        var declared = OwnedSlotFragments.Declare(alias, Read(Held(isStruct: false, closing), first, closing));

        var reported = fragment.Built.Analyze(new PositionAnalyzer(), HandBuiltModel.Block(declared));

        Assert.Equal(isRefused ? ["MIST0209"] : [], reported.Select(diagnostic => diagnostic.Number.Value));
    }

    private IMistType Integer => fragment.Built.Type("Int32");

    private ConcreteType Holder(bool isStruct)
    {
        ConcreteType holder = isStruct ? fragment.Struct("Box") : fragment.Class("Box");
        _ = DeclarationFragments.Parameter(holder, holder.Scope, "T");
        return holder;
    }

    private MemberAccessExpression Held(bool isStruct, IMistType closing)
    {
        var holder = Holder(isStruct);
        var slot = OwnedSlotFragments.Hold(holder, "Slot", new ConstructedType(pair, [holder.TypeParametersList[0]]));
        return Read(View(holder, closing), slot, new ConstructedType(pair, [closing]));
    }

    private static LocalReferenceExpression View(ConcreteType holder, IMistType closing)
    {
        return OwnedSlotFragments.Ref(new LocalVariable("view", new ConstructedType(holder, [closing])));
    }

    private static MemberAccessExpression Read(Expression holder, Field field, IMistType type)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), holder, field.Name, type, member: new FieldResult(field, holder.Type, []));
    }
}