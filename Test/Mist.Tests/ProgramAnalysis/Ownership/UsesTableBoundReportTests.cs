using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using static Mist.Tests.Helpers.ReportFragments;

namespace Mist.Tests.ProgramAnalysis.Ownership;

[Trait("Tier", "2")]
public sealed class UsesTableBoundReportTests
{
    private readonly UsesFragments u = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConditionalClrAccessCarriesTheNonVoidReceiverType(bool methodCall)
    {
        var ticket = u.F.Ticket;
        var optional = new UnionType([ticket, u.F.Model.Type("Void")]);
        var receiver = Ref(u.Local("maybeTicket", optional), 17);
        var result = new UnionType([u.F.Int32, u.F.Model.Type("Void")]);
        var foreign = new MemberModifiers { IsClrProjected = true };
        var property = new Property("Foreign", u.F.Int32, foreign) { DeclaringType = ticket };
        var access = new MemberAccessExpression(Node(), receiver, property.Name, result, isConditional: true,
            member: methodCall ? null : new PropertyResult(property, ticket, []))
        {
            BoundReceiverType = ticket,
        };
        var method = u.Method(ticket, property.Name, u.F.Int32, ThisTier.None, foreign);
        Expression operation = methodCall ? new InvocationExpression(Node(), access, [], result, method, []) : access;

        var report = Render(operation, u.View(operation));

        Assert.Equal("MIST0596", report.Descriptor.Number.Value);
        Assert.Same(receiver.Node, report.At);
        Assert.Equal(["Foreign", "'maybeTicket'", "Ticket"], Args(report)[..3]);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PassingAPendingTaskCarriesThePassOperationThroughAnOptionalConversion(bool optional, bool constructorChain)
    {
        var engine = Ref(u.Local("engine", u.F.Engine));
        var poll = u.Static("Poll", u.Pending, UsesFragments.Taking("frozen", u.F.Engine));
        var pending = UsesFragments.Call(poll, null, engine);
        var type = optional ? new UnionType([u.Pending, u.F.Model.Type("Void")]) : u.Pending;
        Expression value = optional ? new ImplicitConversionExpression(Node(), pending, type, []) : pending;
        var keep = u.Static("Keep", u.F.Int32, new Parameter("task", type));

        var body = Block();
        var view = constructorChain ? u.View(value, body) with { Body = body } : u.View(UsesFragments.Call(keep, null, value));

        var report = Render(pending, view);

        Assert.Equal("MIST0601", report.Descriptor.Number.Value);
        Assert.Same(pending.Node, report.At);
        Assert.Equal(["pass", "this task", "engine", "(none)"], Args(report));
    }

    [Fact]
    public void AConvertedClrArgumentCarriesTheTypeOfItsExplicitNarrowing()
    {
        var ticket = u.F.Ticket;
        var optional = new UnionType([ticket, u.F.Model.Type("Void")]);
        var receiver = Ref(u.Local("maybeTicket", optional), 17);
        var narrowed = new CastExpression(Node(21), receiver, ticket, [], ticket);
        var argument = new ImplicitConversionExpression(Node(22), narrowed, u.Top, []);
        var import = u.Method(null, "Import", u.F.Int32, ThisTier.None, new MemberModifiers { IsClrProjected = true }, new Parameter("record", u.Top));
        var call = UsesFragments.Call(import, null, argument);

        var report = Render(call, u.View(call));

        Assert.Equal("MIST0598", report.Descriptor.Number.Value);
        Assert.Same(argument.Node, report.At);
        Assert.Equal(["'maybeTicket'", "linear", "Ticket", "record", "Import"], Args(report));
    }

    [Fact]
    public void AnAnonymousObjectStoreReportsTheTypeOfTheObject()
    {
        var value = Ref(u.Local("engine", u.F.Engine));
        var type = new AnonymousType(["Engine"], [u.F.Engine]);
        var creation = new AnonymousObjectExpression(Node(), [value], type);

        var report = Render(creation, u.View(creation));

        Assert.Equal("MIST0621", report.Descriptor.Number.Value);
        Assert.Same(value.Node, report.At);
        Assert.Equal(["'engine'", "Engine", TypeDisplay.Mist(type)], Args(report));
    }

    private static Finding Render(Expression operation, BodyView view)
    {
        var step = new FlowStep(FlowStepKind.Evaluate, operation);
        var row = Assert.Single(UsesTable.Of(step, view).SelectMany(call => call.Refused));

        return Assert.Single(OwnershipReports.Of(step, new StepRefusals([], [row]), view));
    }
}