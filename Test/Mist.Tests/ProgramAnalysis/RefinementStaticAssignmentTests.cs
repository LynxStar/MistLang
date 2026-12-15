using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class RefinementStaticAssignmentTests
{
    [Theory]
    [InlineData("bare", true)]
    [InlineData("qualified", true)]
    [InlineData("other-closing", false)]
    [InlineData("unassigned", false)]
    public void StaticConstructorMustAssignItsOwnStorage(string write, bool assigned)
    {
        var slots = new HandBuiltSlots();
        var ring = HandBuiltSlots.Generic(HandBuiltModel.Struct("Ring<>"), "N", slots.Int);
        var type = slots.Closed(ring, new RefinementArgument(slots.Int, slots.ZeroOrPositive, contract: null));
        var owner = HandBuiltModel.Class("Holder<>");
        _ = HandBuiltSlots.Generic(owner, "M", slots.Int);
        var storage = new Field("Value", type, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        owner.FieldsList.Add(storage);

        var receiving = write == "other-closing" ? slots.Closed(owner, slots.Literal(7)) : slots.Closed(owner, owner.TypeParametersList[0]);
        Expression target = write == "bare"
            ? new FieldReferenceExpression(HandBuiltModel.Node(), storage)
            : new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), receiving), storage.Name,
                type, member: new FieldResult(storage, receiving, []));
        var assignment = new AssignmentExpression(HandBuiltModel.Node(), target, HandBuiltModel.Literal(type), type);
        var body = write == "unassigned" ? HandBuiltModel.Block() : HandBuiltModel.Block(new ExpressionStatement(assignment));
        var constructor = new Constructor(owner.Name, owner, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = owner,
            DeclarationNode = HandBuiltModel.Node(),
            Body = body,
        };
        var analyzer = new DefiniteAssignmentAnalyzer();
        var diagnostics = new DiagnosticBag();
        analyzer.Analyze(slots.Refinements.Built.Context(analyzer, diagnostics, body, owner: owner, member: constructor));

        Assert.Equal(assigned ? [] : ["MIST0223"], diagnostics.ToImmutableArray().Select(diagnostic => diagnostic.Number.Value));
    }
}