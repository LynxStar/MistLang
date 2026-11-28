using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.OwnedSlotFragments;

namespace Mist.Tests.ProgramAnalysis;

/// <summary>
/// ownership-v3 Requirement 11.1 over hand-built bodies: the index of a .NET indexer is an argument to a .NET parameter,
/// in a get and in a set, so an owned value used as one is moved there, while a Mist indexer's index is not a call argument.
/// </summary>
[Trait("Tier", "2")]
public sealed class DotNetIndexArgumentTests
{
    private readonly OwnedSlotFragments f = new();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASetThroughADotNetIndexerEvaluatesTheIndexerAfterItsValue(bool projected)
    {
        var (index, value) = (Index(projected, f.Engine), Ref(Local("n", f.Int32)));
        var assignment = Assign(index, value);

        var evaluated = FlowGraphBuilder.Build(HandBuiltModel.Block(Run(assignment))).Blocks
            .SelectMany(block => block.Steps).Where(step => step.Kind == FlowStepKind.Evaluate).Select(step => step.Node).ToList();

        var at = evaluated.FindIndex(node => ReferenceEquals(node, index));
        Assert.Equal(projected, at >= 0);
        if(projected)
        {
            Assert.True(at > evaluated.FindIndex(node => ReferenceEquals(node, value)) && at < evaluated.FindIndex(node => ReferenceEquals(node, assignment)));
        }
    }

    [Theory]
    [InlineData("get", true)]
    [InlineData("set", true)]
    [InlineData("copyable index", false)]
    public void AnOwnedValueUsedAsADotNetIndexIsMoved(string use, bool moved)
    {
        var index = Index(projected: true, use == "copyable index" ? f.Int32 : f.Engine);
        var e = (LocalReferenceExpression)index.Index;
        var read = Local("v", f.Int32);
        var body = HandBuiltModel.Block(
            Declare(e.Local, use == "copyable index" ? Ref(Local("k", f.Int32)) : New(f.Engine)),
            use == "get" ? Declare(read, index) : Run(Assign(index, Ref(Local("n", f.Int32)))),
            Run(use == "copyable index" ? Ref(e.Local) : CallOn(Ref(e.Local), f.Rev)));

        Assert.Equal(moved, f.Model.Analyze(new OwnershipAnalyzer(), body).Any(found => found.Number.Value == "MIST0227"));
    }

    private IndexExpression Index(bool projected, IMistType key)
    {
        var table = HandBuiltModel.Class("Hashtable");
        var indexer = new Indexer(f.Int32, [new Parameter("key", HandBuiltModel.Class("Object"))], new MemberModifiers { IsClrProjected = projected })
        {
            DeclaringType = table,
            Getter = new PropertyAccessor(),
            Setter = new PropertyAccessor(),
        };
        var owner = key == f.Int32 ? OwnershipKind.Unrestricted : OwnershipKind.Owned;
        return new IndexExpression(HandBuiltModel.Node(), Ref(Local("h", table)), Ref(Local("e", key, owner)), f.Int32) { Indexer = indexer };
    }
}