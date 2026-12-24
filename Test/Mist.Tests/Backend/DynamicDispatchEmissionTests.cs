using System.Text.RegularExpressions;
using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.Generated;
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
    [InlineData("view", false, false)]
    [InlineData("view", true, false)]
    [InlineData("unknown", false, false)]
    [InlineData("view", false, true)]
    [InlineData("view", true, true)]
    public void ALambdaHandedToAGenericBaseEmittedOnceTakesTheNominalClosingItsDelegateNames(string closing, bool inTuple, bool overloaded)
    {
        var parent = HandBuiltModel.Class("Base<>");
        var item = new TypeParameter("T", 0, parent.Scope, parent);
        parent.TypeParametersList.Add(item);
        var closed = closing == "view" ? held : UnknownType.Instance;
        var taken = new FunctionType([item], slots.Int);
        var given = new FunctionType([closed], slots.Int);
        var reached = new Constructor("Base", parent, [new Parameter("f", inTuple ? new TupleType([taken, slots.Int]) : taken)], new MemberModifiers()) { DeclaringType = parent };
        parent.ConstructorsList.AddRange(overloaded ? [reached, new Constructor("Base", parent, [new Parameter("n", slots.Int)], default) { DeclaringType = parent }] : [reached]);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [new LocalVariable("b", closed)], HandBuiltModel.Literal(slots.Int, 3L), null, false, given);
        var target = new TupleType([given, slots.Int]);
        Expression passed = inTuple ? new TupleLiteralExpression(HandBuiltModel.Node(), [lambda, HandBuiltModel.Literal(slots.Int, 4L)], [null, null], target) : lambda;
        var writer = new CSharpWriter();

        BodyEmitter.EmitArguments([passed], reached.ParametersList, [inTuple ? target : given], writer, new DiagnosticBag(), reached, initializes: true);

        var written = Regex.Replace(writer.ToString(), "__e[0-9]+", "__e");
        var wrapped = closing == "view" ? "(__e) => ((System.Func<dynamic, int>)((dynamic b) => 3))(__e)" : "(object b) => 3";
        var pin = "System.Func<Probe.Box<object>, int>";
        Assert.Equal((inTuple, overloaded) switch
        {
            (false, false) => wrapped,
            (false, true) => $"(({pin})({wrapped}))",
            (true, false) => $"({wrapped}, 4)",
            (true, true) => $"((({pin}, int))({wrapped}, 4))",
        }, written);
    }

    [Theory]
    [InlineData("Put", 1, false, "(object)(k)")]
    [InlineData("Put", 1, true, "(object)(k)")]
    [InlineData("Put", 2, false, "k")]
    [InlineData("Other", 1, false, "k")]
    public void AnExtensionWithAnOverloadBesideItIsHandedAViewAtTheTypeOfItsParameter(string rival, int taken, bool closed, string expected)
    {
        var block = new ExtensionBlock("self", "", new Scope(null), new ExtensionBlockDeclarationNode());
        var put = new Method("Put", slots.Int, [new Parameter("u", UnknownType.Instance)], default) { DeclaringBlock = block };
        block.MethodsList.AddRange([put, new Method(rival, slots.Int, [.. Enumerable.Range(0, taken).Select(i => new Parameter($"y{i}", slots.Int))], default) { DeclaringBlock = block }]);
        var called = closed ? new Method("Put", slots.Int, put.ParametersList, default) { DeclaringBlock = block, SourceDeclaration = put } : put;
        var writer = new CSharpWriter();

        BodyEmitter.EmitArguments([HandBuiltRefinements.Local(held, "k")], called.ParametersList, [UnknownType.Instance], writer, new DiagnosticBag(), called);

        Assert.Equal(expected, writer.ToString());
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