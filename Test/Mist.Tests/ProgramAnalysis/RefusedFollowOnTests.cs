using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// Over hand-built bodies, each row with the twin that keeps the mistake it would otherwise hide: a use of a value whose
/// declaration, destination or conversion another rule refuses is silent, a selection handed to .NET hands over each leaf it
/// selects, and an extension member's struct receiver is lent as the type's own <c>this</c> is.
/// </summary>
public sealed class RefusedFollowOnTests
{
    private readonly OwnedSlotFragments f = new();
    private readonly AbstractType shape = new("IShape", "Probe", new Scope(null), null, null);

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("a result the declaration refuses", true)]
    [InlineData("an owned result", true)]
    [InlineData("a getter the declaration refuses", true)]
    [InlineData("a result of a type the field does not convert to", false)]
    public void AReturnIntoARefusedResultMovesOutOfItsFieldButOneOfAnUnconvertedValueDoesNot(string result, bool reported)
    {
        var car = Class("Car", new MemberModifiers { IsOwned = true });
        var main = Hold(car, "Main", f.Engine);
        var returned = new ReturnStatement(Access(This(car), main, 37), result == "a result of a type the field does not convert to" ? shape : f.Engine);
        object member;
        if(result == "a getter the declaration refuses")
        {
            var getter = new PropertyAccessor { Body = HandBuiltModel.Block(returned) };
            member = new Property("P", f.Engine, DeclarationFragments.Public) { DeclaringType = car, Getter = getter, DeclarationNode = HandBuiltModel.Node() };
        }
        else
        {
            member = new Method("Give", result == "a result of a type the field does not convert to" ? shape : f.Engine, [], DeclarationFragments.Public with { IsOwned = result != "a result the declaration refuses" })
            {
                DeclaringType = car,
                Body = HandBuiltModel.Block(returned),
                DeclarationNode = DeclarationFragments.At<MethodDeclarationNode>(),
            };
        }

        var root = member is Method method ? method.Body! : ((Property)member).Getter!.Body!;
        var found = f.Model.Analyze(new SlotMoveAnalyzer(), root, [car, f.Engine], owner: car, member: member);

        Assert.Equal(reported, found.Any(diagnostic => diagnostic.Number.Value == "MIST0584"));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void AnArgumentIsJudgedForOwnershipWhetherOrNotTheParameterCanTakeItsType(bool mismatched, bool reported)
    {
        var make = Static("Make", f.Engine);
        var keep = Static("Keep", f.Void, Parameter("p", mismatched ? f.Pass : f.Engine, OwnershipKind.Owned));
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), keep), [Call(make)], f.Void, keep, [keep.ParametersList[0].Type]);

        var found = f.Model.Analyze(new OwnershipAnalyzer(), HandBuiltModel.Block(Run(call)), f.Types);

        Assert.Equal(reported, found.Any(diagnostic => diagnostic.Number.Value == "MIST0264"));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void AValueOfAPropertyIsLentAtItsTierWhetherOrNotItsDeclarationIsRefused(bool declared, bool reported)
    {
        var car = Class("Car", new MemberModifiers { IsOwned = true });
        var p = new Property("P", f.Engine, DeclarationFragments.Public) { DeclaringType = car, Getter = new PropertyAccessor(), DeclarationNode = declared ? HandBuiltModel.Node() : null };
        car.PropertiesList.Add(p);
        var c = Local("c", car, OwnershipKind.Owned);
        var look = Static("Look", f.Void, Parameter("e", f.Engine, OwnershipKind.Frozen));
        var read = new MemberAccessExpression(HandBuiltModel.Node(37), Ref(c), "P", f.Engine, member: new PropertyResult(p, car, []));
        var body = HandBuiltModel.Block(Declare(c, New(car)), Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), look), [read], f.Void, look, [f.Engine])));

        var found = f.Model.Analyze(new TierAnalyzer(), body, [car, f.Engine]);

        Assert.Equal(reported, found.Any(diagnostic => diagnostic.Number.Value == "MIST0230"));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("a closing the instantiation rule refuses", true)]
    [InlineData("an abstract type", true)]
    public void AnOwnedValueHandedToADestinationWhoseTypeIsRefusedIsStillAHandOut(string destination, bool reported)
    {
        var box = new AbstractType("IBox<>", "Probe", new Scope(null), null, null);
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        var closed = f.Model.Interner.GetOrCreateConstructedType(box, [f.Engine]);
        f.Engine.BaseAbstractTypes.Add(closed);
        f.Engine.BaseAbstractTypes.Add(shape);
        IMistType to = destination == "an abstract type" ? shape : closed;
        var take = Static("Take", f.Void, Parameter("b", to, OwnershipKind.Unrestricted));
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var body = HandBuiltModel.Block(Declare(e, New(f.Engine)),
            Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), take), [Ref(e, 37)], f.Void, take, [to])));

        var found = f.Model.Analyze(new HandOutAnalyzer(), body, f.Types);

        Assert.Equal(reported ? ["MIST0486"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("a static field the declaration rules refuse", true, true)]
    [InlineData("a property the declaration rules refuse", true, true)]
    [InlineData("a static field the declaration rules refuse", false, false)]
    [InlineData("an instance field of an owned holder", true, true)]
    public void AValueOfARefusedDeclarationIsStillAnOwnedValueWhereverItIsHandedOut(string source, bool toAbstract, bool reported)
    {
        f.Engine.BaseAbstractTypes.Add(shape);
        var isStatic = source.Contains("static", StringComparison.Ordinal);
        var holder = Class(isStatic ? "Registry" : "Garage", isStatic ? default : new MemberModifiers { IsOwned = true });
        var spare = new Field("Spare", f.Engine, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsStatic = isStatic }) { DeclaringType = holder };
        holder.FieldsList.Add(spare);
        var p = new Property("P", f.Engine, DeclarationFragments.Public) { DeclaringType = holder, Getter = new PropertyAccessor(), DeclarationNode = HandBuiltModel.Node() };
        holder.PropertiesList.Add(p);
        var g = Local("g", holder, OwnershipKind.Owned);
        Expression read = source switch
        {
            "a property the declaration rules refuse" => new MemberAccessExpression(HandBuiltModel.Node(37), Ref(g), "P", f.Engine, member: new PropertyResult(p, holder, [])),
            _ when isStatic => new FieldReferenceExpression(HandBuiltModel.Node(37), spare),
            _ => Access(Ref(g), spare, 37),
        };
        var body = HandBuiltModel.Block(Declare(g, New(holder)), Declare(Local("s", toAbstract ? shape : f.Engine), read));

        var found = f.Model.Analyze(new HandOutAnalyzer(), body, [.. f.Types, holder]);

        Assert.Equal(reported ? ["MIST0486"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, new string[0])]
    [InlineData(false, new[] { "MIST0486", "MIST0486" })]
    public void ASelectionHandedToADotNetParameterHandsOverEachLeaf(bool foreign, string[] expected)
    {
        f.Engine.BaseAbstractTypes.Add(shape);
        IMistType top = shape;
        var take = new Method("Add", f.Void, [Parameter("value", top, OwnershipKind.Unrestricted)], new MemberModifiers { IsStatic = true, IsClrProjected = foreign })
        {
            DeclaringType = HandBuiltModel.Class("Api"),
        };
        var a = Local("a", f.Engine, OwnershipKind.Owned);
        var b = Local("b", f.Engine, OwnershipKind.Owned);
        var choice = Choice(top, Ref(a), Ref(b));
        var body = HandBuiltModel.Block(Declare(a, New(f.Engine)), Declare(b, New(f.Engine)),
            Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), take), [choice], f.Void, take, [top])));

        Assert.Equal(expected, f.Model.Analyze(new HandOutAnalyzer(), body, f.Types).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData("a selection of linear values typed as a shared type", 2)]
    [InlineData("a selection typed as the linear type", 1)]
    [InlineData("a selection of owned values that are not linear", 0)]
    public void AnObligationIsOwedForEachLinearLeafASelectionHandsToDotNet(string selection, int owed)
    {
        var top = f.Model.Type("Object");
        var take = new Method("Add", f.Void, [Parameter("value", top, OwnershipKind.Unrestricted)], new MemberModifiers { IsStatic = true, IsClrProjected = true })
        {
            DeclaringType = HandBuiltModel.Class("Api"),
        };
        var leaf = selection.Contains("not linear", StringComparison.Ordinal) ? f.Engine : (IMistType)f.Ticket;
        var choice = Choice(selection == "a selection typed as the linear type" ? f.Ticket : top, Ref(Local("a", leaf)), Ref(Local("b", leaf)));
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), take), [choice], f.Void, take, [top]);

        Assert.Equal(owed, ClrBoundary.Obligations([call], f.Clones()).Count());
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, new[] { "MIST0606" })]
    [InlineData(false, new string[0])]
    public void AnOwnedValueWrittenRefToADotNetInParameterIsRefusedOnce(bool writtenRef, string[] expected)
    {
        var peek = new Method("Peek", f.Void, [new Parameter("source", f.Engine, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In))],
            new MemberModifiers { IsStatic = true, IsClrProjected = true })
        {
            DeclaringType = HandBuiltModel.Class("Api"),
        };
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), peek), [Ref(e, 37)], f.Void, peek, [f.Engine])
        {
            WrittenRef = writtenRef ? [true] : [],
        };

        Assert.Equal(expected, f.Model.Analyze(new TierAnalyzer(), HandBuiltModel.Block(Declare(e, New(f.Engine)), Run(call)), f.Types).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(true, true, new string[0])]
    [InlineData(true, false, new[] { "MIST0209" })]
    [InlineData(false, false, new[] { "MIST0209" })]
    public void AnOwnedLocalMovedIntoADotNetInParameterIsPassedFromItsLocation(bool foreign, bool local, string[] expected)
    {
        var e = Local("e", f.Engine, OwnershipKind.Owned);
        var peek = new Method("Peek", f.Void, [new Parameter("source", f.Engine, new ParameterModifier(true, true, OwnershipKind.Unrestricted, ByRefDirection.In))],
            new MemberModifiers { IsStatic = true, IsClrProjected = foreign })
        {
            DeclaringType = HandBuiltModel.Class("Api"),
        };
        var call = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), peek), [local ? Ref(e, 37) : New(f.Engine)], f.Void, peek, [f.Engine]);

        Assert.Equal(expected, f.Model.Analyze(new PositionAnalyzer(), HandBuiltModel.Block(Declare(e, New(f.Engine)), Run(call)), f.Types).Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("lent to a borrowed parameter", new string[0])]
    [InlineData("lent to a borrowed parameter from an affine struct", new string[0])]
    [InlineData("lent to a borrowed parameter from a frozen receiver", new string[0])]
    [InlineData("reassigned", new[] { "MIST0207" })]
    [InlineData("replaced", new[] { "MIST0207" })]
    [InlineData("slot-borrowed", new[] { "MIST0207", "MIST0576" })]
    public void AnExtensionMembersStructReceiverIsLentByLocationButNeverReplaced(string use, string[] expected)
    {
        var tok = new StructType("Tok", "Probe", new Scope(null), null, DeclarationFragments.At<BodyTypeTypeDeclarationNode>())
        {
            Modifiers = DeclarationFragments.Public with { Discipline = use.Contains("affine", StringComparison.Ordinal) ? SubstructuralDiscipline.Affine : SubstructuralDiscipline.Linear },
        };
        _ = Hold(tok, "N", f.Int32);
        var block = new ExtensionBlock("self", "Probe", new Scope(null), null) { ResolvedReceiverType = tok, Receiver = new LocalVariable("self", tok) { IsReceiver = true } };
        var lend = Static("B", f.Void, Parameter("t", tok, OwnershipKind.Borrowed));
        var slot = Static("S", f.Void, new Parameter("t", tok, new ParameterModifier(false, true, OwnershipKind.Borrowed, ByRefDirection.Ref)));
        Statement statement = use switch
        {
            "reassigned" => Run(Assign(Ref(block.Receiver, 37), New(tok))),
            "replaced" => Run(new ReplaceExpression(HandBuiltModel.Node(), Ref(block.Receiver, 37), New(tok), tok)),
            "slot-borrowed" => Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), slot), [Ref(block.Receiver, 37)], f.Void, slot, [tok])
            {
                WrittenRef = [true],
            }),
            _ => Run(new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), lend), [Ref(block.Receiver, 37)], f.Void, lend, [tok])),
        };
        var member = new Method("ExB", f.Void, [], DeclarationFragments.Public)
        {
            DeclaringBlock = block,
            DeclaredThisTier = use.EndsWith("frozen receiver", StringComparison.Ordinal) ? ThisTier.Frozen : ThisTier.Borrowed,
            Body = HandBuiltModel.Block(statement),
            DeclarationNode = HandBuiltModel.Node(),
        };
        block.MethodsList.Add(member);
        f.Model.Model.Clones = new([tok]);
        var unit = new CompilationUnit { SourcePath = "hand-built.mist" };
        unit.Extensions.Add(block);
        unit.Types.Add(tok);
        f.Model.Model.AddSelfAssembly("Probe", isLibrary: true).CompilationUnits.Add(unit);
        using var entered = FlowGraphs.Enter(f.Model.Model);

        var found = f.Model.Analyze(new PositionAnalyzer(), member.Body, [tok], member: member, extensions: [block])
            .Concat(f.Model.Analyze(new SlotBorrowAnalyzer(), member.Body, [tok], member: member, extensions: [block]));

        Assert.Equal(expected, found.Select(diagnostic => diagnostic.Number.Value));
    }

    [Theory]
    [Trait("Tier", "1")]
    [InlineData(SubstructuralDiscipline.Linear, false, false)]
    [InlineData(SubstructuralDiscipline.Affine, false, true)]
    [InlineData(SubstructuralDiscipline.None, true, true)]
    public void AClassWhoseDropObligationDiffersFromItsOrdinaryBasesIsLeftToThatRule(SubstructuralDiscipline discipline, bool owned, bool reported)
    {
        var counter = Class("Counter", default);
        var derived = Class("Derived", new MemberModifiers { IsOwned = owned, Discipline = discipline });
        derived.BaseType = counter;

        var found = f.Model.Analyze(new DeclarationTierAnalyzer(), types: [counter, derived]);

        Assert.Equal(reported ? ["MIST0553"] : [], found.Select(diagnostic => diagnostic.Number.Value));
    }

    private SwitchExpression Choice(IMistType type, Expression first, Expression second)
    {
        return new SwitchExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(f.Int32, 0L), [
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, first),
            new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), f.Int32, null), null, second)], type);
    }
}