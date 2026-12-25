using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class HiddenIndexerDecisionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly HandBuiltModel built = new();
    private readonly AbstractType parent = Abstract("IParent");
    private readonly AbstractType middle = Abstract("IMiddle");
    private readonly AbstractType child = Abstract("IChild");

    public HiddenIndexerDecisionTests()
    {
        middle.BaseAbstractTypes.Add(parent);
        child.BaseAbstractTypes.Add(middle);
    }

    [Theory]
    [InlineData("Int64", true)]
    [InlineData("Byte", true)]
    [InlineData("String", false)]
    [InlineData("", false)]
    public void AParentsIndexerIsReachedOnTheParentOnlyWhereANearerOneCouldTakeTheIndex(string nearer, bool hidden)
    {
        var selected = Indexer(parent, "Int32");
        if(nearer.Length > 0)
        {
            _ = Indexer(child, nearer);
        }

        Assert.Same(hidden ? parent : null, HiddenSlot.Closing(Read(selected, child), enclosing: null));
        Assert.Same(hidden ? parent : null, HiddenSlot.Closing(Read(selected, Bounded(child)), enclosing: null));
    }

    [Theory]
    [InlineData("Int64", true)]
    [InlineData("Byte", false)]
    public void AnIndexKnownOnlyAtRunTimeIsTakenOnlyWhereItsTypeWidens(string nearer, bool hidden)
    {
        var selected = Indexer(parent, "Int32");
        _ = Indexer(child, nearer);
        var at = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("at", built.Type("Int32")));
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", Bounded(child)));

        Assert.Same(hidden ? parent : null, HiddenSlot.Closing(new IndexExpression(HandBuiltModel.Node(), receiver, at, selected.Type) { Indexer = selected }, enclosing: null));
    }

    [Theory]
    [InlineData(false, "Int64", true)]
    [InlineData(false, "String", false)]
    [InlineData(true, "Int64", true)]
    public void ACopyReachesTheClosingWhereItsArgumentDeclaresAnotherIndexerThatCouldTakeTheIndex(bool structure, string rival, bool hidden)
    {
        var selected = Indexer(parent, "Int32");
        ConcreteType argument = structure ? HandBuiltModel.Struct("Value") : HandBuiltModel.Class("Value");
        argument.BaseAbstractTypes.Add(child);
        _ = Indexer(argument, "Int32");
        _ = Indexer(argument, rival);
        var item = Bounded(child);
        using var copy = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters([item], [argument]));

        Assert.Same(hidden ? parent : null, HiddenSlot.Closing(Read(selected, item), enclosing: null));
    }

    [Fact]
    public void AnIndexerOfAnUnrelatedAbstractHidesNothing()
    {
        var selected = Indexer(parent, "Int32");
        var other = Abstract("IOther");
        _ = Indexer(other, "Int64");
        var both = Abstract("IBoth");
        both.BaseAbstractTypes.AddRange([parent, other]);

        Assert.Null(HiddenSlot.Closing(Read(selected, both), enclosing: null));
    }

    [Fact]
    public void ANearerIndexerThatIsItselfSelectedNeedsNoCast()
    {
        _ = Indexer(parent, "Int32");
        var selected = Indexer(child, "Int64");

        Assert.Null(HiddenSlot.Closing(Read(selected, child), enclosing: null));
    }

    [Fact]
    public void AStructRestatingADefaultReachesItsOwnIndexer()
    {
        var selected = Indexer(parent, "Int32");
        _ = Indexer(child, "Int64");
        var read = Read(selected, new ThisExpression(HandBuiltModel.Node(), child));

        Assert.Same(parent, HiddenSlot.Closing(read, HandBuiltModel.Class("Held")));
        Assert.Null(HiddenSlot.Closing(read, HandBuiltModel.Struct("Value")));
    }

    [Fact]
    public void AGenericParentIsReachedAtTheClosingTheReceiverGivesIt()
    {
        var generic = Abstract("IGeneric<>");
        var parameter = new TypeParameter("T", 0, generic.Scope, generic);
        generic.TypeParametersList.Add(parameter);
        var selected = new Indexer(parameter, [new Parameter("at", parameter)], Public) { DeclaringType = generic };
        generic.IndexersList.Add(selected);
        var closing = new ConstructedType(generic, [built.Type("Int32")]);
        var derived = Abstract("IDerived");
        derived.BaseAbstractTypes.Add(closing);
        _ = Indexer(derived, "Int64");

        Assert.Equal(closing.FullyQualifiedName, HiddenSlot.Closing(Read(selected, derived), enclosing: null)?.FullyQualifiedName);
    }

    [Theory]
    [InlineData(Accessibility.Public, true)]
    [InlineData(Accessibility.Protected, false)]
    public void AClassReachesAPublicIndexerItsOwnHidesOnTheBase(Accessibility accessibility, bool cast)
    {
        var baseType = HandBuiltModel.Class("Base");
        var derived = HandBuiltModel.Class("Derived", baseType);
        var selected = Indexer(baseType, "Int32", accessibility);
        _ = Indexer(derived, "Int64");

        Assert.Same(cast ? baseType : null, HiddenSlot.Closing(Read(selected, derived), enclosing: null));
    }

    private static AbstractType Abstract(string name)
    {
        return new AbstractType(name, "Probe", new Scope(null), null, null);
    }

    private static TypeParameter Bounded(AbstractType bound)
    {
        var parameter = new TypeParameter("T", 0, new Scope(null), declaringType: null);
        parameter.ConstraintsList.Add(new TypeConstraint(bound));
        return parameter;
    }

    private Indexer Indexer(MemberType owner, string index, Accessibility accessibility = Accessibility.Public)
    {
        var indexer = new Indexer(built.Type("Int32"), [new Parameter("at", built.Type(index))], Public with { Accessibility = accessibility }) { DeclaringType = owner };
        owner.IndexersList.Add(indexer);
        return indexer;
    }

    private IndexExpression Read(Indexer selected, IMistType receiver)
    {
        return Read(selected, new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("held", receiver)));
    }

    private IndexExpression Read(Indexer selected, Expression receiver)
    {
        return new IndexExpression(HandBuiltModel.Node(), receiver, HandBuiltModel.Literal(built.Type("Int32"), 1L), selected.Type) { Indexer = selected };
    }
}