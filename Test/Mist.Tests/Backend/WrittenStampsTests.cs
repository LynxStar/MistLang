using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.GenericDefaultShapes;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class WrittenStampsTests
{
    private readonly GenericDefaultShapes shapes = new();

    private readonly WrittenStamps stamps = new();

    [Fact]
    public void AnArgumentOfAStampableParameter_IsClosedByTheUseThatGivesIt()
    {
        var seven = shapes.Type("Seven", isStruct: true);

        Assert.Equal(["Seven"], Closed(Construct(Cell(), seven)));
        Assert.Empty(Closed(Construct(shapes.Box(), seven)));
        Assert.Equal(["Seven"], Closed(Construct(shapes.Box(), Construct(Cell(), seven))));
        Assert.Equal(["Seven"], Closed(new TupleType([shapes.Integer, Construct(Cell(), seven)])));
    }

    [Fact]
    public void AnArgumentThatSpellsATypeParameter_IsClosedAsWritten()
    {
        var parameter = Parameter(shapes.Type("Bank"));
        var box = shapes.Box(isStruct: true);

        Assert.Equal(["T"], Closed(Construct(Cell(), parameter)));
        Assert.Equal(["Probe.Box<T>"], Closed(Construct(Cell(), Construct(box, parameter))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WhatADeclarationStoresOrDerivesFrom_IsClosedAsTheUseClosesTheDeclaration(bool isBase)
    {
        var box = shapes.Box(isStruct: true);
        var holder = shapes.Type("Holder");
        var named = Construct(Cell(), Construct(box, Parameter(holder)));

        if(isBase)
        {
            holder.BaseType = named;
        }
        else
        {
            _ = Slot(holder, "Kept", named);
        }

        Assert.Equal(["Probe.Box<Seven>"], Closed(Construct(holder, shapes.Type("Seven", isStruct: true))));
        Assert.Equal(["Probe.Box<Probe.Box<int>>"], Closed(Construct(holder, Construct(box, shapes.Integer))));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(40)]
    public void WhatADeclarationReachesThroughOthers_IsClosedHoweverManyLieBetween(int links)
    {
        var box = shapes.Box(isStruct: true);
        var last = shapes.Type("Last");
        _ = Slot(last, "Kept", Construct(Cell(), Parameter(last)));
        var first = last;

        foreach(var ordinal in Enumerable.Range(0, links))
        {
            var link = shapes.Type($"Link{ordinal}");
            _ = Slot(link, "Next", Construct(first, Construct(box, Parameter(link))));
            first = link;
        }

        var closed = Assert.Single(stamps.ClosedBy(Construct(first, shapes.Type("Seven", isStruct: true))));

        Assert.Equal(links, Depth(closed.Argument, box));
    }

    [Fact]
    public void ADeclarationThatReachesItselfAgain_IsEnteredOnce()
    {
        var node = shapes.Type("Node");
        var parameter = Parameter(node);
        _ = Slot(node, "Kept", Construct(Cell(), parameter));
        _ = Slot(node, "Deeper", Construct(node, Construct(shapes.Box(isStruct: true), parameter)));

        Assert.Equal(["Seven"], Closed(Construct(node, shapes.Type("Seven", isStruct: true))));
    }

    [Fact]
    public void ADeclarationThatNamesNoStampableParameter_ClosesNothing()
    {
        var holder = shapes.Type("Holder");
        _ = Slot(holder, "Kept", Construct(shapes.Box(), Parameter(holder)));

        Assert.Empty(Closed(Construct(holder, shapes.Type("Seven", isStruct: true))));
    }

    [Fact]
    public void EveryArgumentADeclarationWrites_IsClosedWhateverTheirNumber()
    {
        var holder = shapes.Type("Holder");
        var cell = Cell();

        foreach(var ordinal in Enumerable.Range(0, 300))
        {
            _ = Slot(holder, $"Kept{ordinal}", Construct(cell, shapes.Type($"L{ordinal}", isStruct: true)));
        }

        Assert.Equal(Enumerable.Range(0, 300).Select(ordinal => $"L{ordinal}"), Closed(holder));
    }

    [Fact]
    public void APartOfAnArgument_IsHeldOnlyWhereItStoresATypeParameter()
    {
        var parameter = Parameter(shapes.Type("Bank"));
        var pair = shapes.Type("Pair", isStruct: true);
        _ = Slot(pair, "Open", Construct(shapes.Box(isStruct: true), Parameter(pair)));
        _ = Slot(pair, "Shut", shapes.Type("Seven", isStruct: true));

        Assert.Equal(["Probe.Pair<T>", "Probe.Box<T>"], stamps.Held(Construct(pair, parameter)).Select(TypeNameEmitter.Emit));
        Assert.Equal(["Probe.Pair<int>"], stamps.Held(Construct(pair, shapes.Integer)).Select(TypeNameEmitter.Emit));
        Assert.Empty(stamps.Held(parameter));
    }

    private IEnumerable<string> Closed(IMistType written)
    {
        return stamps.ClosedBy(written).Select(given => TypeNameEmitter.Emit(given.Argument));
    }

    private static int Depth(IMistType type, IMistType definition)
    {
        return type is ConstructedType constructed && ReferenceEquals(constructed.Definition, definition) ? 1 + Depth(constructed.TypeArguments[0], definition) : 0;
    }

    private ConcreteType Cell()
    {
        var cell = shapes.Type("Cell");
        Parameter(cell).ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        return cell;
    }
}