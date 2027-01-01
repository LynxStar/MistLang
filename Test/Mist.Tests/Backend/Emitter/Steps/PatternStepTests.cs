using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Steps;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;
using Conversion = Mist.Backends.CSharpTranspiler.Emitter.Data.Convert;

namespace Mist.Tests.Backend.Emitter.Steps;

[Trait("Tier", "2")]
public sealed class PatternStepTests
{
    private readonly LifetimeFragments f = new();

    private List<LoweredStatement> Match(Parameter input, Pattern pattern)
    {
        var condition = new IsPatternExpression(Node(), LifetimeFragments.Ref(input), pattern, f.Boolean);
        var method = f.Function("Match", Block(new IfStatement(condition, Block(), null)), input);
        return BodyLowering.Lower(TestRequests.Create(method, method.Body!, TypeSubstitution.Empty, LifetimePlan.Empty,
            new([]), f.Boolean, f.Int32)).Block.Statements;
    }

    [Fact]
    public void AnErasedTupleIsCheckedBeforeItsLengthAndItemsAreRead()
    {
        var input = new Parameter("opaque", UnknownType.Instance);
        var any = new CatchAllPattern(Node(), UnknownType.Instance, null);
        var pattern = new TuplePattern(Node(), [any, any], UnknownType.Instance, new TupleType([f.Int32, f.Int32]), null);

        var steps = Match(input, pattern);

        Assert.Contains(steps, step => step is Declare { Initial: Test { Kind: TestKind.IsTuple } });
        var shape = steps.OfType<Branch>().First().Then.Statements;
        Assert.Contains(shape, step => step is Declare { Initial: Conversion { Kind: ConvertKind.TupleLength } });
        var items = shape.OfType<Branch>().First().Then.Statements;
        Assert.Equal([0, 1], items.OfType<Declare>().Select(item => item.Initial).OfType<Conversion>()
            .Where(item => item.Kind == ConvertKind.TupleItem).Select(item => item.Position));
    }

    [Fact]
    public void RegexSeesTheStringExtractedAfterTheTypeGuard()
    {
        var text = f.Model.Type("String");
        var input = new Parameter("opaque", UnknownType.Instance);
        var regex = new RegexPattern(Node(), text, "[a-z]+");
        var pattern = new TypeTestPattern(Node(), text, null, refinement: regex);

        var steps = Match(input, pattern);

        var body = steps.OfType<Branch>().First().Then.Statements;
        var opened = Assert.Single(body.OfType<Declare>(), step => step.Initial is Conversion { Kind: ConvertKind.Take });
        Assert.Contains(body, step => step is Declare { Initial: Test { Kind: TestKind.Regex, Pattern: "[a-z]+", Value: LocalValue held } }
            && opened.Local == held.Local);
    }
}