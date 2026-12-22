using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

/// <summary>
/// A derived struct converts to an abstract its base implements (specs/struct-inheritance 1.2, 3.4 and 6.4), so the C#
/// struct lists that interface itself: C# structs inherit none.
/// </summary>
[Trait("Tier", "2")]
public sealed class AbsorbedAbstractsTests
{
    private readonly HandBuiltModel model = new();

    [Fact]
    public void ADerivedStruct_AnswersItsOwnAbstractsThenEachAncestors_AndASharedOneOnce()
    {
        var (first, second, own) = (Abstract("IFirst"), Abstract("ISecond"), Abstract("IOwn"));
        var root = Struct("Root", null, first, second);
        var middle = Struct("Middle", root, second);
        var leaf = Struct("Leaf", middle, own, first);

        Assert.Equal(["Probe.IOwn", "Probe.IFirst", "Probe.ISecond"], Names(AbsorbedAbstracts.Declared(leaf)));
    }

    [Fact]
    public void AnAbstractOfAGenericAncestor_IsClosedByEveryBaseClauseOnTheWay()
    {
        var hold = Abstract("IHold<>");
        hold.TypeParametersList.Add(new TypeParameter("T", 0, hold.Scope, hold));
        var root = Generic("Root<>");
        root.BaseAbstractTypes.Add(new ConstructedType(hold, [root.TypeParametersList[0]]));
        var middle = Generic("Middle<>");
        middle.BaseType = new ConstructedType(root, [middle.TypeParametersList[0]]);
        var leaf = Struct("Leaf", new ConstructedType(middle, [model.Type("Int32")]));

        var reached = Assert.IsType<ConstructedType>(Assert.Single(SlotLift.Reached(leaf)));

        Assert.Same(hold, reached.Definition);
        Assert.Same(model.Type("Int32"), Assert.Single(reached.TypeArguments));
    }

    [Fact]
    public void AWithBlockOnTheBase_ReachesTheDerivedStruct()
    {
        var shown = Abstract("IShow");
        var root = Struct("Root");
        var conformance = new ConformanceDeclaration(root, shown, "Probe", [], [], HandBuiltModel.Node());
        root.ConformancesList.Add(conformance);
        var leaf = Struct("Leaf", root);

        Assert.Same(conformance, Assert.Single(AbsorbedAbstracts.Conformances(leaf)));
        Assert.Same(shown, Assert.Single(SlotLift.Reached(leaf)));
    }

    [Fact]
    public void TheCopyAnAncestorPromisesOfItself_IsNotPromisedByTheDerivedStruct()
    {
        var (clone, shown) = (Abstract("ICopy"), Abstract("IShow"));
        var root = Struct("Root", null, clone, shown);
        root.DerivedCloneConformance = clone;

        Assert.Equal(["Probe.IShow"], Names(AbsorbedAbstracts.Declared(Struct("Leaf", root))));
        Assert.Equal(["Probe.ICopy", "Probe.IShow"], Names(AbsorbedAbstracts.Declared(root)));
    }

    [Fact]
    public void ADerivedClass_AnswersOnlyItsOwnAbstracts()
    {
        var root = HandBuiltModel.Class("Root");
        root.BaseAbstractTypes.Add(Abstract("IFirst"));
        var leaf = HandBuiltModel.Class("Leaf", root);

        Assert.Empty(AbsorbedAbstracts.Declared(leaf));
        Assert.Empty(SlotLift.Reached(leaf));
    }

    [Fact]
    public void TheEmittedDerivedStruct_ListsTheBasesInterfaceAndCarriesTheMemberThatFillsIt()
    {
        var hold = Abstract("IHold");
        hold.MethodsList.Add(new Method("Held", model.Type("Int32"), [], DeclarationFragments.Public) { DeclaringType = hold });
        var root = Struct("Root", null, hold);
        root.MethodsList.Add(new Method("Held", model.Type("Int32"), [], DeclarationFragments.Public)
        {
            DeclaringType = root,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(model.Type("Int32"), 4L), model.Type("Int32"))),
        });
        var leaf = Struct("Leaf", root);
        var (writer, diagnostics, anyEmitted) = (new CSharpWriter(), new DiagnosticBag(), false);

        TypeEmitter.Emit(leaf, ConstraintClosureMap.Build(model.Model, diagnostics), model.Model.VariadicUses,
            writer, diagnostics, ref anyEmitted);

        Assert.Empty(diagnostics.ToImmutableArray());
        Assert.Contains("struct Leaf : IHold", writer.ToString(), StringComparison.Ordinal);
        Assert.Contains("public readonly int Held()", writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void ADefaultOfTheBasesAbstract_IsRestatedOnTheDerivedStruct()
    {
        var shown = Abstract("IShow");
        var label = new Method("Label", model.Type("Int32"), [], DeclarationFragments.Public)
        {
            DeclaringType = shown,
            Body = HandBuiltModel.Block(new ReturnStatement(HandBuiltModel.Literal(model.Type("Int32"), 4L), model.Type("Int32"))),
        };
        shown.MethodsList.Add(label);

        Assert.Same(label, Assert.Single(DefaultMemberDuplication.For(Struct("Leaf", Struct("Root", null, shown)), [])).Method);
    }

    private static IEnumerable<string> Names(IEnumerable<IMistType> types)
    {
        return types.Select(type => type.FullyQualifiedName);
    }

    private static AbstractType Abstract(string name)
    {
        return new AbstractType(name, "Probe", new Scope(null), null, null) { Modifiers = DeclarationFragments.Public };
    }

    private static StructType Struct(string name, MistType? baseType = null, params MistType[] abstracts)
    {
        var type = HandBuiltModel.Struct(name);
        type.BaseType = baseType;
        type.BaseAbstractTypes.AddRange(abstracts);
        return type;
    }

    private static StructType Generic(string name)
    {
        var type = new StructType(name, "Probe", new Scope(null), null, null);
        type.TypeParametersList.Add(new TypeParameter("T", 0, type.Scope, type));
        return type;
    }
}