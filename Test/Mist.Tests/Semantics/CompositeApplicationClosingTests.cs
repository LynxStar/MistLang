using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class CompositeApplicationClosingTests
{
    private readonly HandBuiltModel model = new();
    private readonly TypeParameter t = new("T", 0, new Scope(null), null);
    private readonly TypeParameter u = new("U", 1, new Scope(null), null);
    private readonly ClassType first = HandBuiltModel.Class("First");
    private readonly ClassType second = HandBuiltModel.Class("Second");
    private readonly CompositeApplicationRegistry registry = new();

    [Fact]
    public void AnArrayRecordsOnlyItsElementWhereAnotherConstructionRecordsEveryArgument()
    {
        var array = model.Interner.GetOrCreateConstructedType(model.Type("Array<,>"), [t, u]);
        var map = model.Interner.GetOrCreateConstructedType(model.Type("Map<,>"), [t, u]);

        registry.RecordClosing(array, [t, u], [first, second], HandBuiltModel.Node(37), null);
        registry.RecordClosing(map, [t, u], [first, second], HandBuiltModel.Node(41), null);

        Assert.Collection(
            registry.Applications,
            element =>
            {
                Assert.Equal(CompositeKind.Array, element.Kind);
                Assert.Equal<IMistType>([first], element.Parts);
            },
            arguments =>
            {
                Assert.Equal(CompositeKind.TypeArgument, arguments.Kind);
                Assert.Equal<IMistType>([first, second], arguments.Parts);
            });
    }

    [Fact]
    public void AFunctionTypeRecordsNothingOfItsOwn()
    {
        var open = model.Interner.GetOrCreateFunctionType([t], u);

        registry.RecordClosing(open, [t, u], [first, second], HandBuiltModel.Node(37), null);

        Assert.Empty(registry.Applications);
    }

    [Fact]
    public void AFunctionTypeHandsItsParametersAndItsResultToTheCompositesInsideThem()
    {
        var text = model.Type("String");
        var open = model.Interner.GetOrCreateFunctionType(
            [model.Interner.GetOrCreateUnionType([t, text])], model.Interner.GetOrCreateTupleType([u, text]));

        registry.RecordClosing(open, [t, u], [first, second], HandBuiltModel.Node(37), null);

        Assert.Equal(
            [(CompositeKind.Union, first), (CompositeKind.Tuple, second)],
            registry.Applications.Select(application => (application.Kind, Assert.Single(application.Parts))));
    }

    [Theory]
    [InlineData("union", "Tuple")]
    [InlineData("tuple", "TypeArgument")]
    [InlineData("generic", "Union")]
    public void AClosedParameterInsideAnotherCompositeIsRecordedWithTheInnerOne(string outer, string kind)
    {
        var text = model.Type("String");
        var open = outer switch
        {
            "union" => model.Interner.GetOrCreateUnionType([model.Interner.GetOrCreateTupleType([t, text]), text]),
            "tuple" => model.Interner.GetOrCreateTupleType([model.Interner.GetOrCreateConstructedType(model.Type("List<>"), [t]), text]),
            _ => model.Interner.GetOrCreateConstructedType(model.Type("List<>"), [model.Interner.GetOrCreateUnionType([t, text])]),
        };

        registry.RecordClosing(open, [t], [first], HandBuiltModel.Node(37), null);

        var application = Assert.Single(registry.Applications);
        Assert.Equal(kind, application.Kind.ToString());
        Assert.Equal<IMistType>([first], application.Parts);
        Assert.True(application.ThroughAlias);
    }
}