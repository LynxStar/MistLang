using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ArgumentBoundSlotCallEmissionTests
{
    private readonly HandBuiltSlots slots = new();
    private readonly ClassType ring;
    private readonly TypeParameter capacity;
    private readonly TypeParameter n;
    private readonly IMistType nothing;

    public ArgumentBoundSlotCallEmissionTests()
    {
        ring = Ring(slots, out capacity);
        n = slots.Dependent("N");
        nothing = slots.Refinements.Built.Type("Void");
    }

    [Theory]
    [InlineData("creation", "new global::Probe.Ring(m)")]
    [InlineData("call result", "Make()")]
    [InlineData("element read", "rings[Pick()]")]
    [InlineData("member read", "GetBox().Held")]
    public void AStatementBindsTheArgumentInALocalBeforeTheCall(string kind, string carrier)
    {
        using var routes = SlotRoutes.Enter([capacity, n]);

        foreach(var result in new[] { nothing, slots.Int })
        {
            var call = Two(kind, result);

            Assert.Equal($"int __e1 = First();\nglobal::Probe.Ring __e2 = {carrier};\nTwo(__e2.__Capacity, __e1, __e2, x, Last());",
                Statement(new ExpressionStatement(call)));
        }
    }

    [Theory]
    [InlineData("creation", "new global::Probe.Ring(m)")]
    [InlineData("call result", "Make()")]
    [InlineData("element read", "rings[Pick()]")]
    [InlineData("member read", "GetBox().Held")]
    public void AValueBindsTheArgumentInASwitchAroundTheCall(string kind, string carrier)
    {
        using var routes = SlotRoutes.Enter([capacity, n]);
        var call = Two(kind, slots.Int);

        Assert.Equal($"int result = (((int)(First())) switch {{ var __e1 => (((global::Probe.Ring)({carrier})) switch"
            + " { var __e2 => Two(__e2.__Capacity, __e1, __e2, x, Last()) }) });",
            Statement(new LocalDeclarationStatement(new LocalVariable("result", slots.Int), call)));
    }

    [Theory]
    [InlineData("creation", "new global::Probe.Ring(m)")]
    [InlineData("call result", "Make()")]
    [InlineData("element read", "rings[Pick()]")]
    [InlineData("member read", "GetBox().Held")]
    public void AnAwaitedCallBindsTheArgumentBeforeTheAwait(string kind, string carrier)
    {
        var model = slots.Refinements.Built;
        using var routes = SlotRoutes.Enter([capacity, n]);
        var discarded = Two(kind, slots.Int);
        var valued = Two(kind, slots.Int);
        model.Model.TaskDrops.RecordDrop(discarded.Method!);
        model.Model.TaskDrops.RecordDrop(valued.Method!);
        using var promotion = AsyncPromotion.Enter(model.Model);

        var bound = $"(((int)(First())) switch {{ var __e1 => (((global::Probe.Ring)({carrier})) switch"
            + " { var __e2 => Two(__e2.__Capacity, __e1, __e2, x, Last()) }) })";
        Assert.Equal($"int __e1 = First();\nglobal::Probe.Ring __e2 = {carrier};\nawait Two(__e2.__Capacity, __e1, __e2, x, Last());",
            Statement(new ExpressionStatement(discarded)));
        Assert.Equal($"int result = await {bound};", Statement(new LocalDeclarationStatement(new LocalVariable("result", slots.Int), valued)));
    }

    [Theory]
    [InlineData("creation", "new global::Probe.Ring(m)")]
    [InlineData("call result", "Make()")]
    [InlineData("element read", "rings[Pick()]")]
    [InlineData("member read", "GetBox().Held")]
    public void ALambdaBodyBindsTheArgumentAsItsPositionAllows(string kind, string carrier)
    {
        using var routes = SlotRoutes.Enter([capacity, n]);
        var unit = Two(kind, nothing);
        var valued = Two(kind, slots.Int);

        Assert.Equal($"() =>\n{{\nint __e1 = First();\nglobal::Probe.Ring __e2 = {carrier};\nTwo(__e2.__Capacity, __e1, __e2, x, Last());\n}}",
            Render(new LambdaExpression(HandBuiltModel.Node(), [], unit, null, false, new FunctionType([], nothing))));
        Assert.Equal($"() => (((int)(First())) switch {{ var __e1 => (((global::Probe.Ring)({carrier})) switch"
            + " { var __e2 => Two(__e2.__Capacity, __e1, __e2, x, Last()) }) })",
            Render(new LambdaExpression(HandBuiltModel.Node(), [], valued, null, false, new FunctionType([], slots.Int))));
    }

    [Theory]
    [InlineData("creation", "new global::Probe.Ring(m)")]
    [InlineData("call result", "Make()")]
    [InlineData("element read", "rings[Pick()]")]
    [InlineData("member read", "GetBox().Held")]
    public void AConditionalCallBindsTheArgumentOnlyWhereTheReceiverIsPresent(string kind, string carrier)
    {
        using var routes = SlotRoutes.Enter([capacity, n]);
        var model = slots.Refinements.Built;
        var optional = model.Interner.GetOrCreateUnionType([slots.Int, nothing]);

        foreach(var result in new[] { nothing, slots.Int })
        {
            Assert.Equal($"if (user is {{ }} __e1)\n{{\nvar __e2 = __e1;\nint __e3 = First();\nglobal::Probe.Ring __e4 = {carrier};\n"
                + "__e2.Two(__e4.__Capacity, __e3, __e4, x, Last());\n}",
                Statement(new ExpressionStatement(Two(kind, result, conditional: true))));
        }

        Assert.Equal($"int? result = (user is {{ }} __e1 ? (__e1 switch {{ var __e2 => (((int)(First())) switch {{ var __e3 =>"
            + $" (((global::Probe.Ring)({carrier})) switch {{ var __e4 => __e2.Two(__e4.__Capacity, __e3, __e4, x, Last()) }}) }}) }}) : default(int?));",
            Statement(new LocalDeclarationStatement(new LocalVariable("result", optional), Two(kind, slots.Int, conditional: true))));
    }

    private InvocationExpression Two(string kind, IMistType result, bool conditional = false)
    {
        var model = slots.Refinements.Built;
        var node = HandBuiltModel.Node();
        var capture = slots.Capture(new LocalVariable("m", slots.Int));
        var unknown = new UnknownValueType(slots.Int);
        var closing = slots.Closed(ring, unknown);
        Expression carrier;
        switch(kind)
        {
            case "creation":
                carrier = new NewExpression(node, slots.Closed(ring, capture.Value), [], null, [], null) { Captures = [capture] };
                break;
            case "call result":
                carrier = Invoke(Static("Make", closing));
                break;
            case "element read":
                carrier = new IndexExpression(node, HandBuiltRefinements.Local(slots.Closed(slots.Array, closing, UnknownType.Instance), "rings"),
                    Invoke(Static("Pick", slots.Int)), closing);
                break;
            default:
                var box = HandBuiltModel.Class("Box");
                var held = new Field("Held", closing, default, default) { DeclaringType = box };
                carrier = new MemberAccessExpression(node, Invoke(Static("GetBox", box)), held.Name, closing, member: new FieldResult(held, box, []));
                break;
        }

        var read = carrier is NewExpression
            ? null
            : Capture(slots, new MemberAccessExpression(node, carrier, capacity.Name, slots.Int, member: new TypeResult(capacity)), "a.Capacity");
        var slot = (read ?? capture).Value;
        IReadOnlyList<SlotCapture> owned = read is null ? [] : [read];
        var user = HandBuiltModel.Class("User");
        var parameters = new List<Parameter>
        {
            new("first", slots.Int), new("a", slots.Closed(ring, n)), new("b", slots.Closed(ring, n)), new("last", slots.Int),
        };
        var method = new Method("Two", result, parameters, new MemberModifiers { IsStatic = !conditional })
        {
            Scope = new Scope(null),
            DeclaringType = conditional ? user : null,
        };
        method.TypeParametersList.Add(n);
        n.DeclaringMethod = method;
        var arguments = new[]
        {
            Invoke(Static("First", slots.Int)), carrier, HandBuiltRefinements.Local(carrier.Type, "x"), Invoke(Static("Last", slots.Int)),
        };
        var types = arguments.Select(argument => argument.Type).ToList();

        if(!conditional)
        {
            return new InvocationExpression(node, new MethodReferenceExpression(node, method, [slot]), arguments, result, method, types) { Captures = owned };
        }

        var optional = model.Interner.GetOrCreateUnionType([result, nothing]);
        var receiver = HandBuiltRefinements.Local(model.Interner.GetOrCreateUnionType([user, nothing]), "user");
        var access = new MemberAccessExpression(node, receiver, method.Name, optional, [slot], isConditional: true, member: new MethodGroupResult([method]));
        return new InvocationExpression(node, access, arguments, optional, method, types) { Captures = owned };
    }

    private static InvocationExpression Invoke(Method method)
    {
        return Call(method, [], [], []);
    }

    private static string Render(Expression expression)
    {
        BodyEmitter.ResetTemporaries();
        var diagnostics = new DiagnosticBag();
        var text = BodyEmitter.Render(expression, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return Normalize(text);
    }

    private static string Statement(Statement statement)
    {
        BodyEmitter.ResetTemporaries();
        var diagnostics = new DiagnosticBag();
        var writer = new CSharpWriter();
        BodyEmitter.EmitStatement(statement, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return Normalize(writer.ToString());
    }

    private static string Normalize(string text)
    {
        return string.Join("\n", text.ReplaceLineEndings("\n").Trim().Split('\n').Select(line => line.Trim()));
    }
}