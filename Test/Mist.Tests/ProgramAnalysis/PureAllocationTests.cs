using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PureAllocationTests
{
    private const string Writes = "MIST0137";

    private readonly HandBuiltModel model = new();
    private readonly ClassType box = HandBuiltModel.Class("Box");
    private readonly ClassType integer;
    private readonly Field level;

    public PureAllocationTests()
    {
        integer = model.Type("Int32");
        integer.Modifiers = new MemberModifiers { IsReadonly = true, IsIntrinsic = true };
        level = new Field("Level", integer, OwnershipKind.Unrestricted, default) { DeclaringType = box };
        box.FieldsList.Add(level);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConstructorCanKeepASelfLinkButCannotPublishIt(bool published)
    {
        var self = new Field("Self", box, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = published }) { DeclaringType = box };
        box.FieldsList.Add(self);
        var constructor = new Constructor(box.Name, box, [], default)
        {
            DeclaringType = box,
            Body = HandBuiltModel.Block(Assign(new FieldReferenceExpression(HandBuiltModel.Node(), self), new ThisExpression(HandBuiltModel.Node(), box))),
        };
        box.ConstructorsList.Add(constructor);
        var local = new LocalVariable("box", box);
        var allocation = new NewExpression(HandBuiltModel.Node(), box, [], constructor, [], []);
        var read = Read(new LocalReferenceExpression(HandBuiltModel.Node(), local));
        var body = HandBuiltModel.Block(new LocalDeclarationStatement(local, allocation), Assign(read, HandBuiltModel.Literal(integer, 2L)));
        var caller = new Method("Build", integer, [], new MemberModifiers { IsPure = true, IsStatic = true }) { DeclaringType = box, Body = body };
        var findings = model.Analyze(new PurityAnalyzer(), body, [box], box, caller);

        if(published)
        {
            Assert.Contains(findings, finding => finding.Number.Value == "MIST0139");
            Assert.Contains(findings, finding => finding.Number.Value == Writes);
        }
        else
        {
            Assert.Empty(findings);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AllocationUsesOnlyThePublishedReceiverContract(bool retainsReceiver)
    {
        var constructor = new Constructor(box.Name, box, [], default)
        {
            DeclaringType = box,
            Body = HandBuiltModel.Block(),
        };
        var allocation = new NewExpression(HandBuiltModel.Node(), box, [], constructor, [], []);
        var body = HandBuiltModel.Block(new ExpressionStatement(allocation));
        var origins = new Origins(new FlowGraphs(), body, null, ScopeKind.Pure, keepsReceiver: member => ReferenceEquals(member, constructor) && retainsReceiver);

        Assert.Equal(retainsReceiver ? Origin.Own : Origin.External, origins.Of(allocation));
    }

    [Theory]
    [InlineData("parameter")]
    [InlineData("static")]
    [InlineData("instance")]
    public void APureBodyCannotChangeAnExternalBox(string source)
    {
        var argument = new Parameter("input", box);
        var field = new Field("Held", box, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = source == "static" }) { DeclaringType = box };
        box.FieldsList.Add(field);
        Expression receiver = source == "parameter"
            ? new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("input", box) { Parameter = argument })
            : new FieldReferenceExpression(HandBuiltModel.Node(), field);
        var body = HandBuiltModel.Block(Assign(Read(receiver), HandBuiltModel.Literal(integer, 2L)));
        var caller = new Method("Mutate", integer, [argument], new MemberModifiers { IsPure = true }) { DeclaringType = box, Body = body };
        var findings = model.Analyze(new PurityAnalyzer(), body, [box], box, caller);

        Assert.Contains(findings, finding => finding.Number.Value == Writes);
    }

    private MemberAccessExpression Read(Expression receiver)
    {
        return new MemberAccessExpression(HandBuiltModel.Node(), receiver, level.Name, integer, member: new FieldResult(level, box, []));
    }

    private static ExpressionStatement Assign(Expression target, Expression value)
    {
        return new ExpressionStatement(new AssignmentExpression(HandBuiltModel.Node(), target, value, target.Type));
    }
}