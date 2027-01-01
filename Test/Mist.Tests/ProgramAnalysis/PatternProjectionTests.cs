using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class PatternProjectionTests
{
    [Fact]
    public void TupleKeepsStorageAndWrittenOperandsAtTheirOwnPositions()
    {
        var node = HandBuiltModel.Node();
        var point = HandBuiltModel.Struct("Point");
        var box = HandBuiltModel.Class("Box");
        var pair = new TupleType([point, box]);
        var first = new LocalReferenceExpression(node, new LocalVariable("point", point));
        var second = new LocalReferenceExpression(node, new LocalVariable("box", box));
        var literal = new TupleLiteralExpression(node, [first, second], [null, null], pair);
        var selected = new CoalesceExpression(node, new LocalReferenceExpression(node, new LocalVariable("pair", pair)), literal, pair);
        var pattern = new TuplePattern(node, [new CatchAllPattern(node, point, null), new CatchAllPattern(node, box, null)], pair, null, null);

        var positions = Steps(pattern, selected).OfType<PatternStep.Position>().ToList();

        Assert.True(positions[0].InValueStorage);
        Assert.True(positions[0].PartOfHolder);
        Assert.Same(first, positions[0].Written);
        Assert.Null(positions[0].StoredReference);
        Assert.False(positions[1].InValueStorage);
        Assert.False(positions[1].PartOfHolder);
        Assert.Same(second, positions[1].StoredReference);
    }

    [Fact]
    public void FailedMemberKeepsItsChildAndTheChildsOwnSiteWithoutCallingTheGetter()
    {
        var node = HandBuiltModel.Node();
        var box = HandBuiltModel.Class("Box");
        var property = new Property("P", box, default) { Getter = new PropertyAccessor() };
        var list = new ListPattern(HandBuiltModel.Node(8), [], box);
        var failed = new PropertySubpattern(node, property.Name, list, box, new PropertyResult(property, box, [])) { IsMemberFailed = true };
        var pattern = new PropertyPattern(node, box, [failed]);
        var source = new LocalReferenceExpression(node, new LocalVariable("box", box));

        var accesses = Steps(pattern, source).Select(step => step.Access).OfType<PatternAccess>().ToList();

        Assert.Same(node, accesses[0].At);
        Assert.Empty(accesses[0].Members);
        Assert.Same(list.Node, accesses[1].At);
        Assert.Null(PatternReads.ReceiverOf(failed, list, source));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyReadersOfRefinementsVisitTheirPartsBeforeOtherMembers(bool includeRefinements)
    {
        var node = HandBuiltModel.Node();
        var box = HandBuiltModel.Class("Box");
        var refinement = new ListPattern(HandBuiltModel.Node(2), [], box);
        var test = new TypeTestPattern(node, box, null, refinement: refinement);
        var field = new Field("Next", box, default, default);
        var part = new PropertySubpattern(HandBuiltModel.Node(4), field.Name, new CatchAllPattern(node, box, null), box, new FieldResult(field, box, []));
        var pattern = new PropertyPattern(node, box, [part], typeTest: test);
        var source = new LocalReferenceExpression(node, new LocalVariable("box", box));

        var steps = Steps(pattern, source, includeRefinements);
        var sites = steps.Select(step => step.Access).OfType<PatternAccess>().Select(read => read.At);

        Assert.Equal(includeRefinements ? [refinement.Node, part.Node] : [part.Node], sites);
        Assert.Same(box, Assert.Single(steps.OfType<PatternStep.Test>()).Input);
    }

    private static List<PatternStep> Steps(Pattern pattern, Expression source, bool includeRefinements = true)
    {
        var steps = new List<PatternStep>();
        PatternReads.Project(pattern, source, steps, static (path, step) =>
        {
            path.Add(step);
            return path;
        }, includeRefinements);
        return steps;
    }
}