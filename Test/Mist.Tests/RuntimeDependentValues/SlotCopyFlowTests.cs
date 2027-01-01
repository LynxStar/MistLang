using Mist.Common.Diagnostics;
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

namespace Mist.Tests.RuntimeDependentValues;

[Trait("Tier", "2")]
public sealed class SlotCopyFlowTests
{
    private readonly HandBuiltSlots slots = new();
    private int position;

    [Theory]
    [InlineData("struct")]
    [InlineData("class")]
    [InlineData("abstract")]
    [InlineData("generic-abstract")]
    [InlineData("generic-class")]
    [InlineData("generic-inherited")]
    public void AChainOfCopiesCarriesTheSlotBeforeItsFirstRead(string kind)
    {
        var (type, slot, method) = Receiver(kind);
        var source = new LocalVariable("t", type);
        var first = new LocalVariable("u", type);
        var last = new LocalVariable("v", type);

        Assert.Empty(Analyze(Copy(first, Read(source)), Copy(last, Read(first)), Take(Read(last), slot, method, Slot(Read(source), slot))));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void AnUnreadCopyCarriesTheSelectedConstraintClosing(bool sameClosing, bool replaceSource)
    {
        var take = HandBuiltSlots.Generic(new AbstractType("ITake<,>", "Probe", new Scope(null), null, null), "N", slots.ZeroOrPositive);
        var slot = take.TypeParametersList[0];
        take.TypeParametersList.Add(new TypeParameter("A", 1, take.Scope, take));
        var unknown = slots.Refinements.Built.Interner.GetOrCreateUnknownValue(slots.Int);
        var first = slots.Closed(take, unknown, slots.Int);
        var second = slots.Closed(take, unknown, slots.Refinements.String);
        var type = new TypeParameter("T", 0, new Scope(null), null);
        type.ConstraintsList.Add(new TypeConstraint(first));
        type.ConstraintsList.Add(new TypeConstraint(second));
        var source = new LocalVariable("source", type);
        var copy = new LocalVariable("copy", type);
        var other = new LocalVariable("other", type);
        var receiver = Read(copy);
        var method = new Method("Take", slots.Refinements.Built.Type("Void"), [new Parameter("items", slots.ArrayOf(slot))], new MemberModifiers()) { DeclaringType = take };
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType);
        var sourceRead = new MemberAccessExpression(HandBuiltModel.Node(), Read(source), slot.Name, slots.ZeroOrPositive, member: new TypeResult(slot, [sameClosing ? second : first]));
        var length = new SlotCapture("source slot", slots.ZeroOrPositive, slots.Int, sourceRead, ++position);
        var call = HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), callee, [slots.Create(length)], method.ReturnType,
            method, [slots.ArrayOf(unknown)])
        { ReceiverPath = [second] });
        Statement[] writes = replaceSource ? [Write(Read(source), Read(other))] : [];

        var findings = Analyze([Copy(copy, Read(source)), .. writes, call]);

        if(sameClosing && !replaceSource)
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal("MIST0640", Assert.Single(findings).Number.Value);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnAssignmentCarriesTheSlotWhetherOrNotItWasAlreadyRead(bool readFirst)
    {
        var (type, slot, method) = Receiver("struct");
        var source = new LocalVariable("t", type);
        var copy = new LocalVariable("v", type);
        var observed = new LocalVariable("length", slots.ZeroOrPositive);
        Statement[] prefix = readFirst ? [Copy(observed, Slot(Read(source), slot))] : [];
        var length = readFirst ? (Expression)Read(observed) : Slot(Read(source), slot);

        Assert.Empty(Analyze([.. prefix, new LocalDeclarationStatement(copy, null), Write(Read(copy), Read(source)), Take(Read(copy), slot, method, length)]));
    }

    [Theory]
    [InlineData("class", false, false)]
    [InlineData("struct", false, false)]
    [InlineData("struct", true, false)]
    [InlineData("generic-abstract", false, false)]
    [InlineData("class", false, true)]
    [InlineData("struct", false, true)]
    [InlineData("struct", true, true)]
    [InlineData("generic-abstract", false, true)]
    public void AJoinedCopyRequiresTheSourceSlotOnEveryPath(string kind, bool readFirst, bool differentSource)
    {
        var (type, slot, method) = Receiver(kind);
        var source = new LocalVariable("t", type);
        var copy = new LocalVariable("v", type);
        var other = new LocalVariable("other", type);
        var flag = new LocalVariable("flag", slots.Refinements.Built.Type("Boolean"));
        var observed = new LocalVariable("length", slots.ZeroOrPositive);
        Statement[] prefix = readFirst ? [Copy(observed, Slot(Read(source), slot))] : [];
        var length = readFirst ? (Expression)Read(observed) : Slot(Read(source), slot);
        var branch = new IfStatement(Read(flag), HandBuiltModel.Block(Write(Read(copy), Read(source))),
            HandBuiltModel.Block(Write(Read(copy), Read(differentSource ? other : source))));

        var findings = Analyze([.. prefix, Copy(copy, Read(other)), branch, Take(Read(copy), slot, method, length)]);

        if(differentSource)
        {
            Assert.Equal("MIST0640", Assert.Single(findings).Number.Value);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData("class", 2, false)]
    [InlineData("struct", 2, false)]
    [InlineData("generic-abstract", 2, false)]
    [InlineData("generic-inherited", 3, false)]
    [InlineData("struct", 3, false)]
    [InlineData("class", 2, true)]
    [InlineData("struct", 2, true)]
    [InlineData("generic-abstract", 2, true)]
    public void JoiningNestedTupleCopiesPreservesTheSlotWhenEveryPathCopiesTheSameElement(string kind, int depth, bool differentSource)
    {
        var (type, slot, method) = Receiver(kind);
        var tuple = PairType(PairType(type));
        if(depth == 3)
        {
            tuple = PairType(tuple);
        }

        var source = new LocalVariable("source", tuple) { Parameter = new Parameter("source", tuple) };
        var separate = new LocalVariable("separate", tuple) { Parameter = new Parameter("separate", tuple) };
        var copy = new LocalVariable("copy", type);
        var other = new LocalVariable("other", type);
        var flag = new LocalVariable("flag", slots.Refinements.Built.Type("Boolean"));
        var branch = new IfStatement(Read(flag), HandBuiltModel.Block(Write(Read(copy), leaf(source))),
            HandBuiltModel.Block(Write(Read(copy), leaf(differentSource ? separate : source))));
        var findings = Analyze(Copy(copy, Read(other)), branch, Take(Read(copy), slot, method, Slot(leaf(source), slot)));

        if(differentSource)
        {
            Assert.Equal("MIST0640", Assert.Single(findings).Number.Value);
        }
        else
        {
            Assert.Empty(findings);
        }

        Expression leaf(LocalVariable root)
        {
            var nested = Element(Element(root));
            return depth == 3 ? Element(nested) : nested;
        }
    }

    [Theory]
    [InlineData("struct", false)]
    [InlineData("struct", true)]
    [InlineData("class", false)]
    [InlineData("class", true)]
    [InlineData("generic-abstract", false)]
    [InlineData("generic-abstract", true)]
    public void ReassigningEitherLocationEndsItsSlotRelation(string kind, bool writeCopy)
    {
        var (type, slot, method) = Receiver(kind);
        var source = new LocalVariable("t", type);
        var copy = new LocalVariable("v", type);
        var other = new LocalVariable("other", type);

        var refused = Analyze(Copy(copy, Read(source)), Write(Read(writeCopy ? copy : source), Read(other)),
            Take(Read(copy), slot, method, Slot(Read(source), slot)));

        Assert.Equal("MIST0640", Assert.Single(refused).Number.Value);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AJoinedCopySharesTheSlotOfAStoredPropertyButNotAFreshGetterResult(bool fresh)
    {
        var (type, slot, method) = Receiver("struct");
        var box = HandBuiltModel.Class("Box");
        var source = new LocalVariable("source", box);
        var copy = new LocalVariable("copy", type);
        var flag = new LocalVariable("flag", slots.Refinements.Bool);
        var factory = new Method("Make", type, [], new MemberModifiers { IsStatic = true });
        var make = new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), factory), [], type, factory, []);
        var property = new Property("Value", type, new MemberModifiers())
        {
            DeclaringType = box,
            Getter = fresh ? new PropertyAccessor { ExpressionBody = make } : new PropertyAccessor { IsAuto = true },
        };

        MemberAccessExpression get()
        {
            return new MemberAccessExpression(HandBuiltModel.Node(), Read(source), property.Name, type, member: new PropertyResult(property, box, []));
        }

        var branch = new IfStatement(Read(flag), HandBuiltModel.Block(Write(Read(copy), get())), HandBuiltModel.Block(Write(Read(copy), get())));
        var findings = Analyze(new LocalDeclarationStatement(copy, null), branch, Take(Read(copy), slot, method, Slot(get(), slot)));

        if(fresh)
        {
            Assert.Equal("MIST0640", Assert.Single(findings).Number.Value);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData("struct", "none", true)]
    [InlineData("struct", "source", true)]
    [InlineData("struct", "copy", true)]
    [InlineData("struct", "tuple", true)]
    [InlineData("struct", "none", false)]
    [InlineData("struct", "source", false)]
    [InlineData("struct", "copy", false)]
    [InlineData("struct", "tuple", false)]
    [InlineData("class", "tuple", true)]
    [InlineData("generic-abstract", "source", true)]
    public void ACopyNeedsTheSameSlotOnEveryLoopExit(string kind, string replaced, bool breaks)
    {
        var (type, slot, method) = Receiver(kind);
        var tuple = PairType(type);
        var pair = new LocalVariable("pair", tuple) { Parameter = new Parameter("pair", tuple) };
        var source = new LocalVariable("t", type);
        var copy = new LocalVariable("v", type);
        var other = new LocalVariable("other", type);
        var boolean = slots.Refinements.Built.Type("Boolean");
        var flag = new LocalVariable("flag", boolean);
        var body = new List<Statement>();
        switch(replaced)
        {
            case "source":
                body.Add(Write(Read(source), Read(other)));
                break;
            case "copy":
                body.Add(Write(Read(copy), Read(other)));
                break;
            case "tuple":
                body.Add(Write(Read(pair), Tuple(tuple, Read(other))));
                break;
        }

        body.Add(breaks ? new BreakStatement() : Write(Read(flag), slots.Refinements.Literal(false, boolean)));
        var loop = new WhileStatement(Read(flag), HandBuiltModel.Block([.. body]));
        var findings = Analyze(Copy(copy, original()), loop, Take(Read(copy), slot, method, Slot(original(), slot)));

        if(replaced == "none")
        {
            Assert.Empty(findings);
        }
        else
        {
            Assert.Equal("MIST0640", Assert.Single(findings).Number.Value);
        }

        Expression original()
        {
            return replaced == "tuple" ? Element(pair) : Read(source);
        }
    }

    [Theory]
    [InlineData("struct", false, true, true)]
    [InlineData("struct", true, true, true)]
    [InlineData("struct", false, false, false)]
    [InlineData("class", false, true, false)]
    [InlineData("class", true, true, false)]
    [InlineData("generic-class", false, true, false)]
    [InlineData("generic-class-chain", false, true, false)]
    [InlineData("generic-abstract", false, true, true)]
    public void ArgumentEvaluationCanReplaceTheStructReceiver(string kind, bool inlineCopy, bool writeCopy, bool refuses)
    {
        var (type, slot, method) = Receiver(kind);
        var source = new LocalVariable("t", type);
        var copy = new LocalVariable("v", type);
        var location = Read(writeCopy ? copy : source);
        var copied = Copy(copy, inlineCopy ? Element(Tuple(PairType(type), Read(source))) : Read(source));
        var size = new SlotCapture("source slot", slots.ZeroOrPositive, slots.Int, Slot(Read(source), slot), ++position);
        var findings = Analyze(copied, CallTake(Read(copy), slot, method, Change(location, slots.ArrayOf(size.Value), size)));

        if(refuses)
        {
            Assert.Equal("MIST0640", Assert.Single(findings).Number.Value);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData("class", false, false, false)]
    [InlineData("class", false, false, true)]
    [InlineData("struct", false, false, false)]
    [InlineData("struct", false, false, true)]
    [InlineData("struct", true, false, false)]
    [InlineData("struct", true, false, true)]
    [InlineData("struct", true, true, false)]
    [InlineData("struct", true, true, true)]
    public void ArgumentEvaluationUsesTheSlotOfTheFieldReceiver(string kind, bool structContainer, bool readonlyMethod, bool readAfterReplacement)
    {
        var (type, slot, method) = Receiver(kind, readonlyMethod);
        var boxType = structContainer ? (ConcreteType)HandBuiltModel.Struct("Box") : HandBuiltModel.Class("Box");
        var field = new Field("Value", type, OwnershipKind.Unrestricted, new MemberModifiers { IsReadonly = true }) { DeclaringType = boxType };
        var box = new LocalVariable("box", boxType);
        var saved = new LocalVariable("saved", slots.ZeroOrPositive);
        var receiver = fieldRead();
        var length = readAfterReplacement ? (Expression)Slot(fieldRead(), slot) : Read(saved);
        var size = new SlotCapture("field slot", slots.ZeroOrPositive, slots.Int, length, ++position);
        method.ParametersList.Insert(0, new Parameter("dummy", slots.Int));
        var findings = Analyze(Copy(saved, Slot(fieldRead(), slot)), CallTake(receiver, slot, method, Change(Read(box), slots.Int), slots.Create(size)));

        if(readAfterReplacement != (structContainer && readonlyMethod))
        {
            Assert.Equal("MIST0640", Assert.Single(findings).Number.Value);
        }
        else
        {
            Assert.Empty(findings);
        }

        MemberAccessExpression fieldRead()
        {
            return new MemberAccessExpression(HandBuiltModel.Node(), Read(box), field.Name, field.Type, member: new FieldResult(field, boxType, []));
        }
    }

    [Theory]
    [InlineData("struct", false)]
    [InlineData("generic-struct", false)]
    [InlineData("generic-stampable", false)]
    [InlineData("class", true)]
    [InlineData("generic-class", true)]
    [InlineData("generic-abstract", true)]
    public void TheNewSlotFitsOnlyIfTheCallMustUseTheReplacement(string kind, bool refuses)
    {
        var (type, slot, method) = Receiver(kind);
        var source = new LocalVariable("t", type);
        var copy = new LocalVariable("v", type);
        method.ParametersList.Insert(0, new Parameter("dummy", slots.Int));
        var size = new SlotCapture("replacement slot", slots.ZeroOrPositive, slots.Int, Slot(Read(copy), slot), ++position);
        var findings = Analyze(Copy(copy, Read(source)), CallTake(Read(copy), slot, method, Change(Read(copy), slots.Int), slots.Create(size)));

        if(refuses)
        {
            Assert.Equal("MIST0640", Assert.Single(findings).Number.Value);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Fact]
    public void EitherGenericReceiverCanProveTheSameSlot()
    {
        var (type, slot, method) = Receiver("generic-abstract");
        var source = new LocalVariable("t", type);
        var copy = new LocalVariable("v", type);
        method.ParametersList.Insert(0, new Parameter("dummy", slots.Int));
        var same = HandBuiltRefinements.Assign(Read(copy), Read(source));
        var size = new SlotCapture("source slot", slots.ZeroOrPositive, slots.Int, Slot(Read(source), slot), ++position);

        Assert.Empty(Analyze(Copy(copy, Read(source)), CallTake(Read(copy), slot, method, Slot(same, slot), slots.Create(size))));
    }

    [Theory]
    [InlineData("struct", true)]
    [InlineData("class", false)]
    public void ALaterArgumentCanReplaceTheReceiverAfterASwitchArm(string kind, bool refuses)
    {
        var (type, slot, method) = Receiver(kind);
        var source = new LocalVariable("t", type);
        var copy = new LocalVariable("v", type);
        var flag = new LocalVariable("flag", slots.Refinements.Built.Type("Boolean"));
        method.ParametersList.Add(new Parameter("dummy", slots.Int));
        var size = new SlotCapture("source slot", slots.ZeroOrPositive, slots.Int, Slot(Read(source), slot), ++position);
        var items = slots.Create(size);
        var switched = new SwitchExpression(HandBuiltModel.Node(), Read(flag),
            [new SwitchArm(HandBuiltModel.Node(), new CatchAllPattern(HandBuiltModel.Node(), flag.Type, null), null, items)], items.Type);

        var findings = Analyze(Copy(copy, Read(source)), CallTake(Read(copy), slot, method, switched, Change(Read(copy), slots.Int)));

        if(refuses)
        {
            Assert.Equal("MIST0640", Assert.Single(findings).Number.Value);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData("struct", true, true)]
    [InlineData("struct", false, false)]
    [InlineData("class", true, false)]
    public void AnAbsentOperandLeavesTheFallbackToMeetTheReceiverAtInvocation(string kind, bool replaceCopy, bool refuses)
    {
        var (type, slot, method) = Receiver(kind);
        var source = new LocalVariable("t", type);
        var copy = new LocalVariable("v", type);
        method.ParametersList.Add(new Parameter("dummy", slots.Int));
        var unrelated = slots.Capture(new LocalVariable("otherLength", slots.ZeroOrPositive));
        var payload = slots.ArrayOf(unrelated.Value);
        var optional = slots.Refinements.Built.Interner.GetOrCreateUnionType([payload, method.ReturnType]);
        var absent = new LocalVariable("absent", optional);
        var unset = new VoidLiteralExpression(HandBuiltModel.Node(), VoidReading.Absence, optional);
        var size = new SlotCapture("source slot", slots.ZeroOrPositive, slots.Int, Slot(Read(source), slot), ++position);
        var argument = new CoalesceExpression(HandBuiltModel.Node(), Read(absent), slots.Create(size), payload);
        var findings = Analyze(Copy(copy, Read(source)), HandBuiltSlots.Declare(absent, unset, unrelated),
            CallTake(Read(copy), slot, method, argument, Change(Read(replaceCopy ? copy : source), slots.Int)));

        if(refuses)
        {
            Assert.Equal("MIST0640", Assert.Single(findings).Number.Value);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData("class")]
    [InlineData("struct")]
    public void CopyingFromATupleElementCarriesItsSlotAcrossBothElementNames(string kind)
    {
        var (type, slot, method) = Receiver(kind);
        var tuple = PairType(type);
        var pair = new LocalVariable("pair", tuple) { Parameter = new Parameter("pair", tuple) };
        var copy = new LocalVariable("v", type);
        var other = new LocalVariable("other", type);
        var alias = new LocalVariable("alias", pair.Type) { IsRef = true };
        var copied = Copy(copy, Element(pair));
        var take = Take(Read(copy), slot, method, Slot(Element(pair, named: true), slot));

        Assert.Empty(Analyze(copied, take));
        Assert.Equal("MIST0640", Assert.Single(Analyze(copied, Write(Element(pair), Read(other)), take)).Number.Value);
        Assert.Equal("MIST0640", Assert.Single(Analyze(copied, Copy(alias, Read(pair)), Write(Element(alias), Read(other)), take)).Number.Value);
        Assert.Equal("MIST0640", Assert.Single(Analyze(copied, Write(Read(pair), Tuple(pair.Type, Read(other))), take)).Number.Value);

        var receiver = new LocalVariable("self", tuple) { IsReceiver = true };
        Assert.Empty(Analyze(Copy(copy, Element(receiver)),
            Take(Read(copy), slot, method, Slot(Element(receiver, named: true), slot))));
    }

    [Theory]
    [InlineData("class", false)]
    [InlineData("class", true)]
    [InlineData("struct", false)]
    [InlineData("struct", true)]
    public void WritingAnotherTupleElementPreservesTheCopiedSlot(string kind, bool secondIsParameter)
    {
        var (type, slot, method) = Receiver(kind);
        var tuple = PairType(type);
        var pair = new LocalVariable("pair", tuple) { Parameter = new Parameter("pair", tuple) };
        var second = new LocalVariable("second", tuple) { Parameter = secondIsParameter ? new Parameter("second", tuple) : null };
        var copy = new LocalVariable("v", type);
        var initial = new LocalVariable("initial", type);
        var other = new LocalVariable("other", type);
        Statement[] declarations = secondIsParameter ? [] : [Copy(second, Tuple(tuple, Read(initial)))];

        Assert.Empty(Analyze([.. declarations, Copy(copy, Element(pair)), Write(Element(second, named: true), Read(other)),
            Take(Read(copy), slot, method, Slot(Element(pair), slot))]));
    }

    [Fact]
    public void CopyingThroughATupleLiteralUsesTheOriginalSourceSlot()
    {
        var (type, slot, method) = Receiver("struct");
        var pair = new LocalVariable("pair", PairType(type));
        var source = new LocalVariable("t", type);
        var copy = new LocalVariable("v", type);
        var other = new LocalVariable("other", type);
        var declared = Copy(pair, Tuple(pair.Type, Read(source)));
        var copied = Copy(copy, Element(pair));
        var take = Take(Read(copy), slot, method, Slot(Read(source), slot));

        Assert.Empty(Analyze(declared, copied, take));
        Assert.Equal("MIST0640", Assert.Single(Analyze(declared, Write(Read(source), Read(other)), copied, take)).Number.Value);
    }

    [Theory]
    [InlineData("class", false)]
    [InlineData("class", true)]
    [InlineData("struct", false)]
    [InlineData("struct", true)]
    [InlineData("generic-abstract", false)]
    [InlineData("generic-class", false)]
    [InlineData("generic-inherited", false)]
    public void CopyingAnInlineTupleElementUsesTheValueAtEvaluation(string kind, bool nested)
    {
        var (type, slot, method) = Receiver(kind);
        var tuple = PairType(type);
        var source = new LocalVariable("t", type);
        var previous = new LocalVariable("previous", type);
        var copy = new LocalVariable("v", type);
        var other = new LocalVariable("other", type);
        var literal = Tuple(tuple, Read(source));
        var projection = nested ? Element(Element(Tuple(PairType(tuple), literal))) : Element(literal);
        var copied = Copy(copy, projection);
        var take = Take(Read(copy), slot, method, Slot(Read(source), slot));
        var effectful = new TupleLiteralExpression(HandBuiltModel.Node(),
            [Read(source), HandBuiltRefinements.Assign(Read(source), Read(other))], [null, null], PairType(type, type));

        Assert.Empty(Analyze(copied, take));
        Assert.Equal("MIST0640", Assert.Single(Analyze(copied, Write(Read(source), Read(other)), take)).Number.Value);
        Assert.Equal("MIST0640", Assert.Single(Analyze(copied, Write(Read(copy), Read(other)), take)).Number.Value);
        Assert.Equal("MIST0640", Assert.Single(Analyze(Copy(copy, Element(effectful)), take)).Number.Value);
        Assert.Empty(Analyze(Copy(previous, Read(source)), Copy(copy, Element(effectful)),
            Take(Read(copy), slot, method, Slot(Read(previous), slot))));
    }

    [Theory]
    [InlineData("class")]
    [InlineData("struct")]
    public void CopyingANestedTupleElementTracksWritesToItsStorage(string kind)
    {
        var (type, slot, method) = Receiver(kind);
        var inner = PairType(type);
        var tuple = PairType(inner);
        var pair = new LocalVariable("pair", tuple) { Parameter = new Parameter("pair", tuple) };
        var separate = new LocalVariable("separate", tuple) { Parameter = new Parameter("separate", tuple) };
        var alias = new LocalVariable("alias", tuple) { IsRef = true };
        var source = new LocalVariable("t", type);
        var copy = new LocalVariable("v", type);
        var other = new LocalVariable("other", type);
        var copied = Copy(copy, Element(Element(Read(pair))));
        var take = Take(Read(copy), slot, method, Slot(Element(Element(Read(pair), named: true), named: true), slot));

        Assert.Empty(Analyze(copied, take));
        Assert.Empty(Analyze(copied, Write(Element(Element(Read(separate))), Read(other)), take));
        Assert.Empty(Analyze(Write(Read(pair), Tuple(tuple, Tuple(inner, Read(source)))), copied,
            Take(Read(copy), slot, method, Slot(Read(source), slot))));
        Assert.Equal("MIST0640", Assert.Single(Analyze(copied, Write(Element(Element(Read(pair))), Read(other)), take)).Number.Value);
        Assert.Equal("MIST0640", Assert.Single(Analyze(copied, Write(Element(pair), Tuple(inner, Read(other))), take)).Number.Value);
        Assert.Equal("MIST0640", Assert.Single(Analyze(copied, Write(Read(pair), Tuple(tuple, Tuple(inner, Read(other)))), take)).Number.Value);
        Assert.Equal("MIST0640", Assert.Single(Analyze(copied, Copy(alias, Read(pair)), Write(Element(Element(Read(alias))), Read(other)), take)).Number.Value);
        Assert.Equal("MIST0640", Assert.Single(Analyze(copied, Write(Read(copy), Read(other)), take)).Number.Value);
    }

    private (IMistType Type, TypeParameter Slot, Method Method) Receiver(string kind, bool readonlyMethod = false)
    {
        var range = new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, 11L, 29L, "Range"), null);
        var take = (AbstractType)HandBuiltSlots.Generic(new AbstractType("ITake<>", "Probe", new Scope(null), null, null), "N", slots.ZeroOrPositive);
        var owner = kind switch
        {
            "struct" => HandBuiltSlots.Generic(HandBuiltModel.Struct("Cell<>"), "N", slots.ZeroOrPositive),
            "class" or "generic-class" => HandBuiltSlots.Generic(HandBuiltModel.Class("Taker<>"), "N", slots.ZeroOrPositive),
            "generic-inherited" => HandBuiltSlots.Generic(new AbstractType("IMore<>", "Probe", new Scope(null), null, null), "M", slots.ZeroOrPositive),
            _ => take,
        };
        var slot = owner.TypeParametersList[0];
        if(kind == "generic-inherited")
        {
            owner.BaseAbstractTypes.Add(slots.Closed(take, slot));
        }

        var declaring = kind == "generic-inherited" ? take : owner;
        var modifiers = new MemberModifiers { IsReadonly = readonlyMethod };
        var method = new Method("Take", slots.Refinements.Built.Type("Void"), [new Parameter("items", slots.ArrayOf(declaring.TypeParametersList[0]))], modifiers)
        {
            DeclaringType = declaring,
        };
        var closed = slots.Closed(owner, range);
        if(!kind.StartsWith("generic-", StringComparison.Ordinal))
        {
            return (closed, slot, method);
        }

        var generic = new TypeParameter("T", 0, new Scope(null), null);
        generic.ConstraintsList.Add(new TypeConstraint(closed));
        if(kind == "generic-struct")
        {
            generic.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Struct));
        }
        else if(kind == "generic-stampable")
        {
            generic.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        }

        if(kind == "generic-class-chain")
        {
            generic.ConstraintsList.Add(new TypeConstraint(HandBuiltModel.Class("Parent")));
            var outer = new TypeParameter("U", 1, new Scope(null), null);
            outer.ConstraintsList.Add(new TypeConstraint(generic));
            return (outer, slot, method);
        }

        return (generic, slot, method);
    }

    private NamedTupleType PairType(IMistType type, IMistType? second = null)
    {
        var pair = slots.Refinements.Built.Interner.GetOrCreateTupleType([type, second ?? slots.Int]);
        return new NamedTupleType(pair, ["value", null]);
    }

    private TupleLiteralExpression Tuple(IMistType type, Expression element)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), [element, slots.Refinements.Literal(0L)], ["value", null], type);
    }

    private static MemberAccessExpression Element(LocalVariable local, bool named = false)
    {
        return Element(Read(local), named);
    }

    private static MemberAccessExpression Element(Expression receiver, bool named = false)
    {
        var tuple = (NamedTupleType)receiver.Type;
        var field = named ? tuple.Fields[^1] : tuple.Fields[0];
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, field.Name, field.Type, member: new FieldResult(field, tuple, []));
    }

    private static LocalReferenceExpression Read(LocalVariable local)
    {
        return HandBuiltRefinements.Read(local);
    }

    private static LocalDeclarationStatement Copy(LocalVariable local, Expression source)
    {
        return HandBuiltSlots.Declare(local, source);
    }

    private static ExpressionStatement Write(Expression target, Expression source)
    {
        return HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(target, source));
    }

    private MemberAccessExpression Slot(Expression receiver, TypeParameter slot)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, slot.Name, slots.ZeroOrPositive, member: new TypeResult(slot));
    }

    private ExpressionStatement Take(Expression receiver, TypeParameter slot, Method method, Expression expression)
    {
        var size = new SlotCapture("source slot", slots.ZeroOrPositive, slots.Int, expression, ++position);
        return CallTake(receiver, slot, method, slots.Create(size));
    }

    private ExpressionStatement CallTake(Expression receiver, TypeParameter slot, Method method, Expression argument, params Expression[] remaining)
    {
        var own = new SlotCapture("copied slot", slots.ZeroOrPositive, slots.Int, Slot(receiver, slot), ++position);
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType);
        var parameters = method.ParametersList.Select(parameter => parameter.Type == slots.Int ? slots.Int : slots.ArrayOf(own.Value)).ToList();
        return HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), callee, [argument, .. remaining], method.ReturnType,
            method, parameters)
        { Captures = [own] });
    }

    private static InvocationExpression Change(Expression location, IMistType result, params SlotCapture[] captures)
    {
        var byRef = new ParameterModifier(false, true, OwnershipKind.Unrestricted, ByRefDirection.Ref);
        var change = new Method("Change", result, [new Parameter("target", location.Type, byRef)], new MemberModifiers { IsStatic = true });
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), change),
            [location], result, change, [location.Type])
        { Captures = captures, WrittenRef = [true] };
    }

    private IReadOnlyList<Diagnostic> Analyze(params Statement[] statements)
    {
        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(statements));
    }
}