using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.ReportFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class RefAliasStoreReportTests
{
    private readonly UsesFragments u = new();

    [Theory]
    [InlineData("qualified", false)]
    [InlineData("qualified", true)]
    [InlineData("chain", false)]
    [InlineData("chain", true)]
    [InlineData("implicit this", false)]
    [InlineData("static", false)]
    public void ARefAliasOfAnOrdinaryFieldReportsTheStoreAtTheValueAndKeepsTheValueLive(string shape, bool coalescing)
    {
        var owner = OwnedSlotFragments.Class("Holder", default);
        IMistType storageType = coalescing ? new UnionType([u.Top, u.F.Model.Type("Void")]) : u.Top;
        var field = new Field(coalescing ? "Optional" : "Value", storageType, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = shape == "static" })
        {
            DeclaringType = owner,
        };
        owner.FieldsList.Add(field);
        var holder = new LocalVariable("holder", owner);
        var initializer = shape is "implicit this" or "static"
            ? (Expression)new FieldReferenceExpression(Node(), field)
            : new MemberAccessExpression(Node(), Ref(holder), field.Name, storageType, member: new FieldResult(field, owner, []));
        var alias = new LocalVariable("alias", storageType) { IsRef = true };
        List<Statement> setup = [new LocalDeclarationStatement(holder, UsesFragments.New(owner, null, [])), new LocalDeclarationStatement(alias, initializer)];

        if(shape == "chain")
        {
            var next = new LocalVariable("next", storageType) { IsRef = true };
            setup.Add(new LocalDeclarationStatement(next, Ref(alias)));
            alias = next;
        }

        StoreThrough(alias, owner, setup, [], coalescing, field, "MIST0486", ["value", field.Name]);
    }

    [Theory]
    [InlineData("local")]
    [InlineData("parameter")]
    [InlineData("element")]
    public void ARefAliasOfOtherOrdinaryStorageReportsTheBoundDestinationType(string shape)
    {
        var array = new ConstructedType(u.F.Model.Type("Array<,>"), [u.Top, new UnknownValueType(u.F.Int32)]);
        var holder = new LocalVariable("storage", shape == "element" ? array : u.Top);
        var parameter = shape == "parameter" ? new Parameter("storage", u.Top) : null;

        if(parameter is not null)
        {
            holder = LendFragments.Parameter(parameter.Name, parameter.Type, parameter.Modifier);
        }

        var alias = new LocalVariable("alias", u.Top) { IsRef = true };
        var root = Ref(holder);
        Expression target = shape == "element" ? new IndexExpression(Node(), root, Literal(u.F.Int32, 0L), u.Top) : root;
        var setup = new List<Statement>();

        if(parameter is null)
        {
            setup.Add(new LocalDeclarationStatement(holder, UsesFragments.New(holder.Type, null, [])));
        }

        setup.Add(new LocalDeclarationStatement(alias, target));

        var storage = shape == "element" ? target : (object?)holder.Parameter ?? holder;
        StoreThrough(alias, u.Gauge, setup, parameter is null ? [] : [holder], false, storage, "MIST0621", ["'value'", "Engine", TypeDisplay.Mist(u.Top)]);
    }

    private void StoreThrough(
        LocalVariable alias, ClassType owner, List<Statement> setup, LocalVariable[] parameters, bool coalescing, object storage, string code, string[] slots)
    {
        var value = new LocalVariable("value", u.F.Engine) { Ownership = OwnershipKind.Owned };
        var source = Ref(value, 37);
        var later = Ref(value, 73);
        var assignment = new AssignmentExpression(Node(), Ref(alias), source, alias.Type, isCoalescing: coalescing);
        var moved = new LocalVariable("moved", u.F.Engine) { Ownership = OwnershipKind.Owned };
        var move = new LocalDeclarationStatement(moved, later);
        var body = Block([.. setup, new LocalDeclarationStatement(value, UsesFragments.New(u.F.Engine, null, [])), new ExpressionStatement(assignment), move]);
        var member = new Method("Store", u.F.Model.Type("Void"), [.. parameters.Select(parameter => parameter.Parameter!)], default) { DeclaringType = owner };
        var checkedBody = new CheckedBody(member, [body], Holder.ReadonlyRef) { Body = body, Parameters = [.. parameters] };
        var findings = BodyCheck.Check(new FlowGraphs(), checkedBody, Signatures.Empty, u.View().Clones);
        var refused = Assert.Single(findings.Rows);

        Assert.Equal(RowReason.Shared, refused.Refusal.Reason);
        var diagnostic = Assert.Single(OwnershipReports.Of(refused.Step, new StepRefusals([], [refused.Refusal]), findings.View, member));
        Assert.Equal(code, diagnostic.Descriptor.Number.Value);
        Assert.Same(source.Node, diagnostic.At);
        Assert.Equal(slots, Args(diagnostic));

        Assert.Same(storage, refused.Refusal.ReportDestination);
        Assert.Empty(findings.Uses);
        var moves = UsesTable.Of(new FlowStep(FlowStepKind.Declare, move, moved), findings.View).SelectMany(call => call.Uses);
        Assert.Contains(moves, use => use.At == later && use.Action == UseAction.Move);
    }
}