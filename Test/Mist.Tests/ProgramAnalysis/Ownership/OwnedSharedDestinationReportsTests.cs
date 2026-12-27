using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.StatementUsesFragments;
using static Mist.Tests.Helpers.UsesFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class OwnedSharedDestinationReportsTests
{
    [Fact]
    public void ReturningThisThroughAnAbstractTypeIsRefusedAtTheReceiver()
    {
        var u = new UsesFragments();
        var engine = u.F.Engine;
        var contract = new AbstractType("IEngine", "Probe", new Scope(null), null, null);
        engine.BaseAbstractTypes.Add(contract);
        var self = new ThisExpression(Node(), engine);
        var shared = new ImplicitConversionExpression(Node(), self, contract, []);
        var body = Block(new ReturnStatement(shared, contract));
        var method = new Method("Self", contract, [], default) { DeclaringType = engine };
        var view = u.View(body);
        var found = BodyCheck.Check(new FlowGraphs(), new CheckedBody(method, [body], Holder.ReadonlyRef) { Body = body }, view.Signatures, view.Clones);

        Assert.Empty(found.Uses);
        var (step, refusal) = Assert.Single(found.Rows);
        var diagnostic = Assert.Single(OwnershipReports.Of(step, new StepRefusals([], [refusal]), found.View));

        Assert.Equal("MIST0621", diagnostic.Descriptor.Number.Value);
        Assert.Same(self.Node, diagnostic.At);
        Assert.Equal(["'this'", "Engine", "IEngine"], ReportFragments.Args(diagnostic));
    }

    [Theory]
    [InlineData("object parameter", "Object")]
    [InlineData("interface parameter", "IEngine")]
    [InlineData("open parameter", "T")]
    [InlineData("object local", "Object")]
    [InlineData("object return", "Object")]
    [InlineData("collection Add", "Object")]
    public void RefusingASharedDestinationLeavesTheOwnedSourceAvailable(string form, string destination)
    {
        var u = new UsesFragments();
        var ordinary = u.Top;
        var engine = u.F.Engine;
        var contract = new AbstractType("IEngine", "Probe", new Scope(null), null, null);
        engine.BaseAbstractTypes.Add(contract);
        var open = new TypeParameter("T", 0, new Scope(null), null);
        var boolean = u.F.Model.Type("Boolean");
        var flag = new Parameter("early", boolean);
        var local = new LocalVariable("value", engine) { Ownership = OwnershipKind.Owned };
        var moved = new LocalVariable("moved", engine) { Ownership = OwnershipKind.Owned };
        var read = new LocalReferenceExpression(Node(37), local);
        var move = new LocalReferenceExpression(Node(73), local);
        var store = new LocalVariable("shared", ordinary);
        var returns = new ReturnStatement(read, ordinary);
        var keep = u.Static("Keep", u.F.Int32, new Parameter("item", form == "interface parameter" ? contract : form == "open parameter" ? open : ordinary));
        var argument = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), keep, []), [read], u.F.Int32, keep, [form == "open parameter" ? engine : keep.ParametersList[0].Type]);
        var collection = Class("Collection");
        var add = u.Method(collection, "Add", u.F.Int32, ThisTier.None, default, new Parameter("item", ordinary));
        var entry = new ObjectInitializerAssignment(Node(), null, read, null, add);
        var early = new IfStatement(Ref(new LocalVariable("early", boolean) { Parameter = flag }), Block(returns), null);
        Statement refused = form switch
        {
            "object local" => Declare(store, read),
            "object return" => early,
            "collection Add" => Run(New(collection, null, [], entry)),
            _ => Run(argument),
        };
        var body = Block(Declare(local, New(engine, null, [])), refused, Declare(moved, move));
        var method = new Method("Use", form == "object return" ? ordinary : u.F.Model.Type("Void"), [flag], new MemberModifiers { IsStatic = true }) { Body = body };

        var diagnostic = Assert.Single(u.F.Model.Analyze(new OwnershipCheckAnalyzer(), body, [engine, collection, contract], member: method));

        Assert.Equal("MIST0621", diagnostic.Number.Value);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(37, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
        Assert.Contains($"to '{destination}':", diagnostic.Message, StringComparison.Ordinal);

        if(form == "object return")
        {
            var step = new FlowStep(FlowStepKind.Evaluate, returns);
            var calls = UsesTable.Of(step, u.View(body));
            Assert.DoesNotContain(calls.SelectMany(call => call.Uses), use => use.Action == UseAction.Move);
        }
    }
}