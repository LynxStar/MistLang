using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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

        Assert.Equal("MIST0626", Assert.Single(refused).Number.Value);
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
        Assert.Equal("MIST0626", Assert.Single(Analyze(copied, Write(Element(pair), Read(other)), take)).Number.Value);
        Assert.Equal("MIST0626", Assert.Single(Analyze(copied, Copy(alias, Read(pair)), Write(Element(alias), Read(other)), take)).Number.Value);
        Assert.Equal("MIST0626", Assert.Single(Analyze(copied, Write(Read(pair), Tuple(pair.Type, Read(other))), take)).Number.Value);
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
        Assert.Equal("MIST0626", Assert.Single(Analyze(declared, Write(Read(source), Read(other)), copied, take)).Number.Value);
    }

    private (IMistType Type, TypeParameter Slot, Method Method) Receiver(string kind)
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
        var method = new Method("Take", slots.Refinements.Built.Type("Void"), [new Parameter("items", slots.ArrayOf(declaring.TypeParametersList[0]))], new MemberModifiers())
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
        return (generic, slot, method);
    }

    private NamedTupleType PairType(IMistType type)
    {
        var pair = slots.Refinements.Built.Interner.GetOrCreateTupleType([type, slots.Int]);
        return new NamedTupleType(pair, ["value", null]);
    }

    private TupleLiteralExpression Tuple(IMistType type, Expression element)
    {
        return new TupleLiteralExpression(HandBuiltModel.Node(), [element, slots.Refinements.Literal(0L)], ["value", null], type);
    }

    private static MemberAccessExpression Element(LocalVariable local, bool named = false)
    {
        var tuple = (NamedTupleType)local.Type;
        var field = named ? tuple.Fields[^1] : tuple.Fields[0];
        return new MemberAccessExpression(HandBuiltModel.Node(), Read(local), field.Name, field.Type, member: new FieldResult(field, tuple, []));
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

    private ExpressionStatement Take(Expression receiver, TypeParameter slot, Method method, Expression length)
    {
        var own = new SlotCapture("copied slot", slots.ZeroOrPositive, slots.Int, Slot(receiver, slot), ++position);
        var size = new SlotCapture("source slot", slots.ZeroOrPositive, slots.Int, length, ++position);
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), receiver, method.Name, method.ReturnType) { Captures = [own] };
        return HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), callee, [slots.Create(size)], method.ReturnType, method, [slots.ArrayOf(own.Value)]));
    }

    private IReadOnlyList<Diagnostic> Analyze(params Statement[] statements)
    {
        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(statements));
    }
}