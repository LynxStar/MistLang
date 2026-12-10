using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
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

    [Fact]
    public void StructurallyEqualNonidenticalConstructionsSelectTheClone()
    {
        var scope = RepeatedPair();
        var interner = new TypeInterner();
        var box = Generic("Box<>", "U");
        var tuple = interner.GetOrCreateTupleType([Plain("Int32"), Plain("String")]);
        var first = interner.GetOrCreateConstructedType(box, [new NamedTupleType(tuple, ["count", "label"])]);
        var second = interner.GetOrCreateConstructedType(box, [new NamedTupleType(tuple, ["count", "label"])]);

        Assert.NotSame(first, second);
        var renamed = Assert.IsType<ConstructedType>(CloneRenaming.Rename(scope, scope.Source, [first, second], interner));

        Assert.Same(scope.Clone, renamed.Definition);
        Assert.Same(first, Assert.Single(renamed.TypeArguments));
    }

    [Fact]
    public void DifferentNestedArgumentsCannotSelectTheClone()
    {
        var scope = RepeatedPair();
        var interner = new TypeInterner();
        var box = Generic("Box<>", "U");
        var first = interner.GetOrCreateConstructedType(box, [interner.GetOrCreateConstructedType(box, [Plain("Int32")])]);
        var second = interner.GetOrCreateConstructedType(box, [interner.GetOrCreateConstructedType(box, [Plain("String")])]);

        Assert.Null(CloneRenaming.Rename(scope, scope.Source, [first, second], interner));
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