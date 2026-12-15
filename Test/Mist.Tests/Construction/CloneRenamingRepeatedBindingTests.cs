using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Tests.Construction;

[Trait("Tier", "1")]
public sealed class CloneRenamingRepeatedBindingTests
{
    [Fact]
    public void EqualArgumentsSelectTheCloneWithTheirSharedArgument()
    {
        var scope = RepeatedPair();
        var integer = Plain("Int32");

        var renamed = Assert.IsType<ConstructedType>(CloneRenaming.Rename(scope, scope.Source, [integer, integer], new TypeInterner()));

        Assert.Same(scope.Clone, renamed.Definition);
        Assert.Same(integer, Assert.Single(renamed.TypeArguments));
    }

    [Fact]
    public void DifferentArgumentsCannotSelectTheClone()
    {
        var scope = RepeatedPair();
        var integer = Plain("Int32");
        var text = Plain("String");

        Assert.Null(CloneRenaming.Rename(scope, scope.Source, [integer, text], new TypeInterner()));
    }

    [Theory]
    [InlineData("count", "label")]
    [InlineData("number", "text")]
    [InlineData(null, null)]
    public void EqualTupleShapesInsideGenericArgumentsSelectTheClone(string? firstName, string? secondName)
    {
        var scope = RepeatedPair();
        var box = Generic("Box<>", "U");
        var tuple = new TupleType([Plain("Int32"), Plain("String")]);
        var first = new ConstructedType(box, [new NamedTupleType(tuple, ["count", "label"])]);
        var second = new ConstructedType(box, [firstName is null ? tuple : new NamedTupleType(tuple, [firstName, secondName])]);

        var renamed = Assert.IsType<ConstructedType>(CloneRenaming.Rename(scope, scope.Source, [first, second], new TypeInterner()));

        Assert.Same(scope.Clone, renamed.Definition);
        Assert.Same(first, Assert.Single(renamed.TypeArguments));
    }

    [Fact]
    public void DifferentLabelsInsideNestedTuplesSelectTheClone()
    {
        var scope = RepeatedPair();
        var integer = Plain("Int32");
        var tuple = new TupleType([integer, Plain("String")]);
        var first = new TupleType([integer, new NamedTupleType(tuple, ["count", "label"])]);
        var second = new TupleType([integer, new NamedTupleType(tuple, ["number", "text"])]);

        var renamed = Assert.IsType<ConstructedType>(CloneRenaming.Rename(scope, scope.Source, [first, second], new TypeInterner()));

        Assert.Same(scope.Clone, renamed.Definition);
        Assert.Same(first, Assert.Single(renamed.TypeArguments));
    }

    [Fact]
    public void DifferentTupleElementTypesInsideGenericArgumentsCannotSelectTheClone()
    {
        var scope = RepeatedPair();
        var box = Generic("Box<>", "U");
        var integer = Plain("Int32");
        var first = new ConstructedType(box, [new NamedTupleType(new TupleType([integer, Plain("String")]), ["count", "label"])]);
        var second = new ConstructedType(box, [new NamedTupleType(new TupleType([integer, integer]), ["count", "label"])]);

        Assert.Null(CloneRenaming.Rename(scope, scope.Source, [first, second], new TypeInterner()));
    }

    [Fact]
    public void DifferentNestedArgumentsCannotSelectTheClone()
    {
        var scope = RepeatedPair();
        var box = Generic("Box<>", "U");
        var first = new ConstructedType(box, [new ConstructedType(box, [Plain("Int32")])]);
        var second = new ConstructedType(box, [new ConstructedType(box, [Plain("String")])]);

        Assert.Null(CloneRenaming.Rename(scope, scope.Source, [first, second], new TypeInterner()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DifferentTupleLabelsInFunctionSignaturesSelectTheClone(bool tupleInResult)
    {
        var scope = RepeatedPair();
        var box = Generic("Box<>", "U");
        var integer = Plain("Int32");
        var tuple = new TupleType([integer, Plain("String")]);
        var counted = new NamedTupleType(tuple, ["count", "label"]);
        var numbered = new NamedTupleType(tuple, ["number", "text"]);
        var firstFunction = tupleInResult ? new FunctionType([], counted) : new FunctionType([counted], integer);
        var secondFunction = tupleInResult ? new FunctionType([], numbered) : new FunctionType([numbered], integer);
        var first = new ConstructedType(box, [firstFunction]);
        var second = new ConstructedType(box, [secondFunction]);

        var renamed = Assert.IsType<ConstructedType>(CloneRenaming.Rename(scope, scope.Source, [first, second], new TypeInterner()));

        Assert.Same(scope.Clone, renamed.Definition);
        Assert.Same(first, Assert.Single(renamed.TypeArguments));
    }

    [Fact]
    public void DifferentFunctionPurityCannotSelectTheClone()
    {
        var scope = RepeatedPair();
        var result = new TupleType([Plain("Int32"), Plain("String")]);
        var first = new FunctionType([], result, isPure: true);
        var second = new FunctionType([], result);

        Assert.Null(CloneRenaming.Rename(scope, scope.Source, [first, second], new TypeInterner()));
    }

    [Fact]
    public void DifferentEnclosingArgumentsInsideTuplesCannotSelectTheClone()
    {
        var scope = RepeatedPair();
        var outer = Generic("Outer<>", "T");
        var inner = new ClassType("Inner", "Probe", outer.Scope, outer, null);
        var text = Plain("String");
        var first = new ConstructedType(inner, [], new ConstructedType(outer, [Plain("Int32")]));
        var second = new ConstructedType(inner, [], new ConstructedType(outer, [text]));

        Assert.Null(CloneRenaming.Rename(
            scope, scope.Source, [new TupleType([first, text]), new TupleType([second, text])], new TypeInterner()));
    }

    [Fact]
    public void DifferentTupleLabelsInEnclosingArgumentsSelectTheClone()
    {
        var scope = RepeatedPair();
        var outer = Generic("Outer<>", "T");
        var inner = new ClassType("Inner", "Probe", outer.Scope, outer, null);
        var tuple = new TupleType([Plain("Int32"), Plain("String")]);
        var firstOuter = new ConstructedType(outer, [new NamedTupleType(tuple, ["count", "label"])]);
        var secondOuter = new ConstructedType(outer, [new NamedTupleType(tuple, ["number", "text"])]);
        var first = new ConstructedType(inner, [], firstOuter);
        var second = new ConstructedType(inner, [], secondOuter);

        var renamed = Assert.IsType<ConstructedType>(CloneRenaming.Rename(scope, scope.Source, [first, second], new TypeInterner()));

        Assert.Same(scope.Clone, renamed.Definition);
        Assert.Same(first, Assert.Single(renamed.TypeArguments));
    }

    [Fact]
    public void TupleLabelsThatChangeTheUnionSortOrderStillSelectTheClone()
    {
        var scope = RepeatedPair();
        var integer = Plain("Int32");
        var counts = new TupleType([integer, integer]);
        var labels = new TupleType([integer, Plain("String")]);
        var first = new UnionType([
            new NamedTupleType(counts, ["a", null]), new NamedTupleType(labels, ["z", null])]);
        var second = new UnionType([
            new NamedTupleType(labels, ["a", null]), new NamedTupleType(counts, ["z", null])]);

        var renamed = Assert.IsType<ConstructedType>(CloneRenaming.Rename(scope, scope.Source, [first, second], new TypeInterner()));

        Assert.Same(scope.Clone, renamed.Definition);
        Assert.Same(first, Assert.Single(renamed.TypeArguments));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnionOfTheSameTupleShapeMatchesTheSingleTuple(bool unionFirst)
    {
        var scope = RepeatedPair();
        var tuple = new TupleType([Plain("Int32"), Plain("String")]);
        var union = new UnionType([
            new NamedTupleType(tuple, ["count", "label"]), new NamedTupleType(tuple, ["number", "text"])]);

        var renamed = Assert.IsType<ConstructedType>(CloneRenaming.Rename(
            scope, scope.Source, unionFirst ? [union, tuple] : [tuple, union], new TypeInterner()));

        Assert.Same(scope.Clone, renamed.Definition);
        Assert.Same(tuple, Assert.Single(renamed.TypeArguments));
    }

    [Fact]
    public void TwoUnionsOfTheSameTupleShapeBindTheSingleTuple()
    {
        var scope = RepeatedPair();
        var tuple = new TupleType([Plain("Int32"), Plain("String")]);
        var first = new UnionType([
            new NamedTupleType(tuple, ["count", "label"]), new NamedTupleType(tuple, ["number", "text"])]);
        var second = new UnionType([
            new NamedTupleType(tuple, ["index", "name"]), new NamedTupleType(tuple, ["offset", "description"])]);

        var renamed = Assert.IsType<ConstructedType>(CloneRenaming.Rename(scope, scope.Source, [first, second], new TypeInterner()));

        Assert.Same(scope.Clone, renamed.Definition);
        Assert.Same(tuple, Assert.Single(renamed.TypeArguments));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnionOfTheSameTupleShapeInsideGenericArgumentsBindsTheSingleTuple(bool unionFirst)
    {
        var scope = RepeatedPair();
        var box = Generic("Box<>", "U");
        var tuple = new TupleType([Plain("Int32"), Plain("String")]);
        var union = new UnionType([
            new NamedTupleType(tuple, ["count", "label"]), new NamedTupleType(tuple, ["number", "text"])]);
        var interner = new TypeInterner();
        var withUnion = interner.GetOrCreateConstructedType(box, [union]);
        var withTuple = interner.GetOrCreateConstructedType(box, [tuple]);

        var renamed = Assert.IsType<ConstructedType>(CloneRenaming.Rename(
            scope, scope.Source, unionFirst ? [withUnion, withTuple] : [withTuple, withUnion], interner));

        Assert.Same(scope.Clone, renamed.Definition);
        Assert.Same(withTuple, Assert.Single(renamed.TypeArguments));
    }

    [Fact]
    public void RepeatedTupleShapeIsDeduplicatedWhenTheUnionKeepsAnotherMember()
    {
        var scope = RepeatedPair();
        var tuple = new TupleType([Plain("Int32"), Plain("String")]);
        var boolean = Plain("Boolean");
        var union = new UnionType([
            new NamedTupleType(tuple, ["count", "label"]), new NamedTupleType(tuple, ["number", "text"]), boolean]);
        var interner = new TypeInterner();
        var control = interner.GetOrCreateUnionType([tuple, boolean]);

        var renamed = Assert.IsType<ConstructedType>(CloneRenaming.Rename(scope, scope.Source, [union, control], interner));

        Assert.Same(scope.Clone, renamed.Definition);
        Assert.Same(control, Assert.Single(renamed.TypeArguments));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnionOfDifferentTupleShapesCannotMatchASingleTuple(bool unionFirst)
    {
        var scope = RepeatedPair();
        var integer = Plain("Int32");
        var tuple = new TupleType([integer, Plain("String")]);
        var otherTuple = new TupleType([integer, integer]);
        var union = new UnionType([
            new NamedTupleType(tuple, ["count", "label"]), new NamedTupleType(otherTuple, ["number", "text"])]);

        Assert.Null(CloneRenaming.Rename(
            scope, scope.Source, unionFirst ? [union, tuple] : [tuple, union], new TypeInterner()));
    }

    [Fact]
    public void DifferentTupleLabelsInVariadicArgumentsSelectTheClone()
    {
        var scope = RepeatedPair();
        var packDomain = Plain("Type[]");
        var pack = Plain("Pack<>");
        pack.TypeParametersList.Add(new TypeParameter("TArgs", 0, pack.Scope, pack)
        {
            Domain = packDomain,
            IsDependent = true,
            PackKind = TypePackKind.Unbracketed,
        });

        var tuple = new TupleType([Plain("Int32"), Plain("String")]);
        var counts = new TypePackValue([new NamedTupleType(tuple, ["count", "label"])]);
        var numbers = new TypePackValue([new NamedTupleType(tuple, ["number", "text"])]);
        var first = new ConstructedType(pack, [new LiftedType(packDomain, counts)]);
        var second = new ConstructedType(pack, [new LiftedType(packDomain, numbers)]);

        var renamed = Assert.IsType<ConstructedType>(CloneRenaming.Rename(scope, scope.Source, [first, second], new TypeInterner()));

        Assert.Same(scope.Clone, renamed.Definition);
        Assert.Same(first, Assert.Single(renamed.TypeArguments));
    }

    private static CloneScope RepeatedPair()
    {
        var source = Generic("Pair<,>", "A", "B");
        var scope = new CloneScope(source.Scope.Parent, source, new Scope(null));
        var clone = new ClassType("Repeated<>", "Probe", scope, null, null);
        var parameter = new TypeParameter("T", 0, clone.Scope, clone);
        clone.TypeParametersList.Add(parameter);
        scope.Clone = clone;
        scope.Arguments = [parameter, parameter];

        return scope;
    }

    private static ClassType Generic(string name, params string[] parameters)
    {
        var type = Plain(name);

        foreach(var parameter in parameters)
        {
            type.TypeParametersList.Add(new TypeParameter(parameter, type.TypeParametersList.Count, type.Scope, type));
        }

        return type;
    }

    private static ClassType Plain(string name)
    {
        return new ClassType(name, "Probe", new Scope(null), null, null);
    }
}