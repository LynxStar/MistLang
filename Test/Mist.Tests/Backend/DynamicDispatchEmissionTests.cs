using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class DynamicDispatchEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType box;
    private readonly IMistType held;

    public DynamicDispatchEmissionTests()
    {
        box = HandBuiltModel.Class("Box<>");
        box.TypeParametersList.Add(new TypeParameter("T", 0, box.Scope, box));
        held = slots.Closed(box, UnknownType.Instance);
    }

    [Theory]
    [InlineData(true, "b.Make<int>((System.Func<int>)(() => new int()))")]
    [InlineData(false, "b.Make<int>(() => new int())")]
    public void AHiddenFactoryIsGivenItsDelegateTypeOnlyWhereTheCallIsDispatchedAtRunTime(bool unknown, string expected)
    {
        var made = new TypeParameter("K", 0, new Scope(null), null);
        made.ConstraintsList.Add(new ConstructorConstraint([]));
        var make = new Method("Make", slots.Int, [], default) { DeclaringType = box, Scope = new Scope(null) };
        make.TypeParametersList.Add(made);
        made.DeclaringMethod = make;
        var receiver = HandBuiltRefinements.Local(unknown ? held : slots.Closed(box, slots.Int), "b");

        Assert.Equal(expected, Emit(ValueRouteProbes.Through(receiver, make, [slots.Int], [], [])));
    }

    [Theory]
    [InlineData(true, " : base((object)(k), 3)")]
    [InlineData(false, " : base(k, 3)")]
    public void AConstructorInitializerPassesAnArgumentSpelledDynamicAsAnObject(bool unknown, string expected)
    {
        var type = unknown ? held : slots.Closed(box, slots.Int);
        var parent = HandBuiltModel.Class("Plain");
        var reached = new Constructor("Plain", parent, [new Parameter("k", type), new Parameter("n", slots.Int)], new MemberModifiers()) { DeclaringType = parent };
        parent.ConstructorsList.Add(reached);
        var derived = HandBuiltModel.Class("Derived", parent);
        var given = new Parameter("k", type);
        var source = new Constructor("Derived", derived, [given], new MemberModifiers())
        {
            DeclaringType = derived,
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = reached,
            ChainParameterTypes = [type, slots.Int],
            Body = HandBuiltModel.Block(),
        };
        source.ChainArgumentsList.Add(HandBuiltRefinements.Local(type, "k"));
        source.ChainArgumentsList.Add(HandBuiltModel.Literal(slots.Int, 3L));
        var writer = new CSharpWriter();

        ConstructorEmitter.Emit(source, derived, writer, new DiagnosticBag());

        Assert.Contains(expected, writer.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void EveryArgumentAParamsParameterOfAConstructorInitializerCollectsIsCast()
    {
        var collection = slots.Closed(slots.Array, held, slots.Literal(2));
        var parent = HandBuiltModel.Class("Plain");
        var reached = new Constructor("Plain", parent, [new Parameter("k", collection) { IsFlattened = true }], new MemberModifiers()) { DeclaringType = parent };
        var writer = new CSharpWriter();

        BodyEmitter.EmitArguments([HandBuiltRefinements.Local(held, "a"), HandBuiltRefinements.Local(held, "b")], reached.ParametersList, [collection],
            writer, new DiagnosticBag(), reached, initializes: true);

        Assert.Equal("(object)(a), (object)(b)", writer.ToString());
    }

    [Fact]
    public void AGenericBaseEmittedOnceIsHandedAnArgumentReadFromADynamicValueAsItsNominalClosing()
    {
        var parent = HandBuiltModel.Class("Base<>");
        var item = new TypeParameter("T", 0, parent.Scope, parent);
        parent.TypeParametersList.Add(item);
        var reached = new Constructor("Base", parent, [new Parameter("k", item)], new MemberModifiers()) { DeclaringType = parent };
        parent.ConstructorsList.Add(reached);
        var derived = HandBuiltModel.Class("Derived", slots.Closed(parent, held));
        var source = new Constructor("Derived", derived, [new Parameter("b", held)], new MemberModifiers())
        {
            DeclaringType = derived,
            ChainKind = ConstructorChainKind.Base,
            ChainedConstructor = reached,
            ChainParameterTypes = [held],
            Body = HandBuiltModel.Block(),
        };
        source.ChainArgumentsList.Add(new MemberAccessExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Local(held, "b"), "Inner", HandBuiltModel.Class("Y", slots.Closed(box, UnknownType.Instance))));
        var writer = new CSharpWriter();

        ConstructorEmitter.Emit(source, derived, writer, new DiagnosticBag());

        Assert.Contains(" : base((Probe.Box<object>)(b.Inner))", writer.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("LogicalAnd", true, "x is Probe.Box<int> c && (bool)(b.Count > 5)")]
    [InlineData("LogicalOr", true, "x is Probe.Box<int> c || (bool)(b.Count > 5)")]
    [InlineData("LogicalAnd", false, "x is Probe.Box<int> c && b.Count > 5")]
    public void AnOperandReadFromADynamicValueEntersALogicalChainAsABool(string kind, bool unknown, string expected)
    {
        var truth = slots.Refinements.Bool;
        var closed = slots.Closed(box, slots.Int);
        var test = new IsPatternExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Local(UnknownType.Instance, "x"), new TypeTestPattern(HandBuiltModel.Node(), closed, new LocalVariable("c", closed)), truth);
        var count = new MemberAccessExpression(
            HandBuiltModel.Node(), HandBuiltRefinements.Local(unknown ? held : closed, "b"), "Count", slots.Int);
        var compared = new BinaryExpression(
            HandBuiltModel.Node(), count, BinaryOperatorKind.GreaterThan, HandBuiltModel.Literal(slots.Int, 5L), truth);

        Assert.Equal(expected, Emit(new BinaryExpression(HandBuiltModel.Node(), test, Enum.Parse<BinaryOperatorKind>(kind), compared, truth)));
    }

    [Fact]
    public void AnArgumentOfATypeWithNoCSharpNameIsPassedWithoutComplaint()
    {
        var shape = new AnonymousType(["Name"], [slots.Int]);
        var take = new Method("Take", slots.Int, [new Parameter("given", UnknownType.Instance)], default) { DeclaringType = box, Scope = new Scope(null) };
        var receiver = HandBuiltRefinements.Local(slots.Closed(box, slots.Int), "b");

        Assert.Equal("b.Take(shape)", Emit(ValueRouteProbes.Through(receiver, take, [], [HandBuiltRefinements.Local(shape, "shape")], [])));
    }

    private static string Emit(Expression expression)
    {
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.EmitExpression(expression, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return writer.ToString();
    }
}