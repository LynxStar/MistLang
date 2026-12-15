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

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class TupleStorageFactIdentityTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly IMistType cell;
    private readonly TypeParameter slot;
    private readonly Method take;
    private readonly NamedTupleType pair;
    private int position;

    public TupleStorageFactIdentityTests()
    {
        var definition = HandBuiltSlots.Generic(HandBuiltModel.Struct("Cell<>"), "N", slots.ZeroOrPositive);
        slot = definition.TypeParametersList[0];
        take = new Method("Take", slots.Refinements.Built.Type("Void"), [new Parameter("items", slots.ArrayOf(slot))], new MemberModifiers()) { DeclaringType = definition };
        cell = slots.Closed(definition, new RefinementArgument(slots.Int, slots.Refinements.Between(slots.Int, 11L, 29L, "Range"), null));
        // The named element follows an unnamed one, so its element index differs from its place among the named fields.
        pair = new NamedTupleType(slots.Refinements.Built.Interner.GetOrCreateTupleType([slots.Int, cell]), [null, "cell"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BothSpellingsOfALaterNamedElementHoldOneSlotFact(bool recordNamed)
    {
        var tuple = Parameter("pair");
        var copy = new LocalVariable("v", cell);
        var other = new LocalVariable("other", cell);
        var sibling = new LocalVariable("count", slots.Int);
        var copied = HandBuiltSlots.Declare(copy, Element(tuple, recordNamed));

        Assert.Empty(Analyze(copied, Take(copy, Element(tuple, !recordNamed))));
        Assert.Empty(Analyze(copied, Write(Sibling(tuple), Read(sibling)), Take(copy, Element(tuple, !recordNamed))));
        Assert.Equal("MIST0640", Assert.Single(Analyze(copied, Write(Element(tuple, !recordNamed), Read(other)), Take(copy, Element(tuple, recordNamed)))).Number.Value);
    }

    [Fact]
    public void AnElementReadThroughARefLocalKeepsNoSlotFactAcrossAWriteToTheTupleItNames()
    {
        var tuple = Parameter("pair");
        var alias = new LocalVariable("alias", pair) { IsRef = true };
        var copy = new LocalVariable("v", cell);

        var findings = Analyze(HandBuiltSlots.Declare(alias, Read(tuple)), HandBuiltSlots.Declare(copy, Element(alias, named: false)),
            Write(Element(tuple, named: true), Read(new LocalVariable("other", cell))), Take(copy, Element(alias, named: true)));

        Assert.Equal("MIST0640", Assert.Single(findings).Number.Value);
    }

    private LocalVariable Parameter(string name)
    {
        return new LocalVariable(name, pair) { Parameter = new Parameter(name, pair) };
    }

    private MemberAccessExpression Element(LocalVariable tuple, bool named)
    {
        return Access(tuple, named ? pair.Fields.Single(field => field.Name == "cell") : pair.Underlying.PositionalFields[1]);
    }

    private MemberAccessExpression Sibling(LocalVariable tuple)
    {
        return Access(tuple, pair.Underlying.PositionalFields[0]);
    }

    private MemberAccessExpression Access(LocalVariable tuple, Field field)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), Read(tuple), field.Name, field.Type, member: new FieldResult(field, pair, []));
    }

    private static LocalReferenceExpression Read(LocalVariable local)
    {
        return HandBuiltRefinements.Read(local);
    }

    private static ExpressionStatement Write(Expression target, Expression source)
    {
        return HandBuiltRefinements.Evaluate(HandBuiltRefinements.Assign(target, source));
    }

    private ExpressionStatement Take(LocalVariable receiver, Expression element)
    {
        var size = new SlotCapture("source slot", slots.ZeroOrPositive, slots.Int, Slot(element), ++position);
        var own = new SlotCapture("copied slot", slots.ZeroOrPositive, slots.Int, Slot(Read(receiver)), ++position);
        var callee = new MemberAccessExpression(HandBuiltModel.Node(), Read(receiver), take.Name, take.ReturnType);
        return HandBuiltRefinements.Evaluate(new InvocationExpression(HandBuiltModel.Node(), callee, [slots.Create(size)], take.ReturnType,
            take, [slots.ArrayOf(own.Value)])
        { Captures = [own] });
    }

    private MemberAccessExpression Slot(Expression receiver)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, slot.Name, slots.ZeroOrPositive, member: new TypeResult(slot));
    }

    private IReadOnlyList<Diagnostic> Analyze(params Statement[] statements)
    {
        return slots.Refinements.Built.Analyze(new RefinementAnalyzer(), HandBuiltModel.Block(statements));
    }
}