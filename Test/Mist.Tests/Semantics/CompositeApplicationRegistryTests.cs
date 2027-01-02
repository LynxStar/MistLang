using System.Reflection;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class CompositeApplicationRegistryTests
{
    private readonly HandBuiltModel model = new();
    private readonly TypeParameter t = new("T", 0, new Scope(null), null);
    private readonly TypeParameter u = new("U", 1, new Scope(null), null);
    private readonly ClassType first = HandBuiltModel.Class("First");
    private readonly ClassType second = HandBuiltModel.Class("Second");
    private readonly Scope scope = new(null);
    private readonly CompositeApplicationRegistry registry = new();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AWrittenCompositeKeepsWhatItWasGivenAndEveryRepeat(bool fromLiteral)
    {
        var node = HandBuiltModel.Node(37);
        IMistType[] parts = [t, first];

        registry.Record(CompositeKind.Tuple, parts, node, scope, fromLiteral);
        registry.Record(CompositeKind.Tuple, parts, node, scope, fromLiteral);

        Assert.Equal(2, registry.Applications.Count);
        Assert.NotSame(registry.Applications[0], registry.Applications[1]);
        Assert.All(registry.Applications, application =>
        {
            Assert.Equal((CompositeKind.Tuple, false, fromLiteral), (application.Kind, application.ThroughAlias, application.FromLiteral));
            Assert.Same(parts, application.Parts);
            Assert.Same(node, application.Node);
            Assert.Same(scope, application.BoundIn);
        });
    }

    [Fact]
    public void AClosingIsRecordedWhereTheAliasIsUsedAndNotAsALiteral()
    {
        var node = HandBuiltModel.Node(37);

        registry.RecordClosing(model.Interner.GetOrCreateTupleType([t, second]), [t], [first], node, scope);

        var application = Assert.Single(registry.Applications);
        Assert.Equal((true, false), (application.ThroughAlias, application.FromLiteral));
        Assert.Same(node, application.Node);
        Assert.Same(scope, application.BoundIn);
    }

    [Fact]
    public void AnEnclosingCompositeComesBeforeTheOnesInsideItAndARepeatedPartStays()
    {
        var inner = model.Interner.GetOrCreateConstructedType(model.Type("Map<,>"), [u, u]);
        var open = new TupleType([t, inner, t, inner]);

        registry.RecordClosing(open, [t, u], [first, second], HandBuiltModel.Node(37), null);

        AssertClosed(
            (CompositeKind.Tuple, [first, first]),
            (CompositeKind.TypeArgument, [second, second]),
            (CompositeKind.TypeArgument, [second, second]));
    }

    [Fact]
    public void AnArrayLengthIsNoPartOfItThoughACompositeInsideTheLengthIsReached()
    {
        var array = model.Type("Array<,>");
        var inside = model.Interner.GetOrCreateTupleType([u, second]);

        registry.RecordClosing(model.Interner.GetOrCreateConstructedType(array, [first, u]), [t, u], [first, second], HandBuiltModel.Node(37), null);
        Assert.Empty(registry.Applications);

        registry.RecordClosing(model.Interner.GetOrCreateConstructedType(array, [t, inside]), [t, u], [first, second], HandBuiltModel.Node(41), null);
        AssertClosed((CompositeKind.Array, [first]), (CompositeKind.Tuple, [second]));
    }

    [Fact]
    public void ABareParameterAndANestedTypesEnclosingArgumentsRecordNothing()
    {
        var enclosing = new ConstructedType(model.Type("List<>"), [t]);

        registry.RecordClosing(t, [t], [first], HandBuiltModel.Node(37), null);
        registry.RecordClosing(new ConstructedType(second, [], enclosing), [t], [first], HandBuiltModel.Node(37), null);

        Assert.Empty(registry.Applications);
    }

    [Fact]
    public void AnAbsorbedTrialFollowsItsParentAndNeitherSeesTheOthersLaterRecords()
    {
        var trial = new CompositeApplicationRegistry();
        var view = registry.Applications;
        record(registry, 1);
        record(trial, 2);
        trial.RecordClosing(model.Interner.GetOrCreateUnionType([t, second]), [t], [first], HandBuiltModel.Node(3), null);
        _ = Assert.Single(view);
        var tried = trial.Applications.ToList();

        registry.Absorb(trial);
        record(registry, 4);
        record(trial, 5);

        Assert.Equal(4, view.Count);
        Assert.Equal(tried, view.Skip(1).Take(2));
        Assert.Equal(3, trial.Applications.Count);
        Assert.DoesNotContain(trial.Applications[2], view);

        void record(CompositeApplicationRegistry into, int position)
        {
            into.Record(CompositeKind.Union, [first, second], HandBuiltModel.Node(position));
        }
    }

    [Fact]
    public void TheSelectedTargetHoldsTheRules()
    {
        var target = GetType().Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.All(
            [typeof(CompositeApplicationLog), typeof(CompositeApplication), typeof(OptionalApplicationLog), typeof(OptionalApplication)],
            type => Assert.Equal(target, type.Assembly.GetName().Name));
    }

    private void AssertClosed(params (CompositeKind Kind, IMistType[] Parts)[] expected)
    {
        Assert.Equal(expected.Select(each => each.Kind), registry.Applications.Select(application => application.Kind));
        Assert.All(expected, (each, i) => Assert.Equal<IMistType>(each.Parts, registry.Applications[i].Parts));
    }
}