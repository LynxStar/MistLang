using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using Mist.Tests.ProgramAnalysis;
using static Mist.Tests.Helpers.LifetimeFragments;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class SuspendedLocationEmissionTests
{
    private readonly LifetimeFragments f = new();

    [Theory]
    [InlineData("assignment", "x = 7")]
    [InlineData("compound", "x += 7")]
    [InlineData("coalesce", "maybe ?? 7")]
    public void AValueArgumentIsEvaluatedBeforeTheAwaitAndLentAfterIt(string shape, string value)
    {
        var x = f.Local("x", f.Int32);
        var seven = HandBuiltModel.Literal(f.Int32, 7L);
        var node = HandBuiltModel.Node();
        Expression argument = shape switch
        {
            "assignment" => Assign(x, seven),
            "compound" => new CompoundAssignmentExpression(node, Ref(x), BinaryOperatorKind.Add, seven, f.Int32, null, IncrementForm.None),
            "coalesce" => new CoalesceExpression(node, Ref(f.Local("maybe", f.Optional(f.Int32))), seven, f.Int32),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        Assert.Equal($"int __e1 = {value};\nint __e2 = await pending;\nref __e1, __e2", Emit(argument));
    }

    [Fact]
    public void AnAssignmentSavesTheArrayAndIndexOnceThenLendsTheUpdatedElement()
    {
        var element = Element();
        var node = HandBuiltModel.Node();
        var update = new AssignmentExpression(node, element, new NewExpression(node, element.Type, [], null, [], []), element.Type);

        var emitted = Emit(update);

        Assert.Equal(2, emitted.Split("Sink.Risky()").Length);
        Assert.Contains("__e1 = items;\n__e2 = Sink.Risky();\n_ = __e1[__e2] = new Gauge();\nint __e3 = await pending;\nref __e1[__e2], __e3", emitted);
    }

    [Fact]
    public void OnlyAnAbsentPayloadEvaluatesTheFallbackIndex()
    {
        var element = Element();
        var maybe = Ref(f.Local("maybe", f.Optional(element.Type)));
        var argument = new CoalesceExpression(HandBuiltModel.Node(), maybe, element, element.Type);

        var emitted = Emit(argument);

        Assert.Contains("__e1 = maybe is not null;\nif (!__e1)\n{\n    __e2 = items;\n    __e3 = Sink.Risky();\n}", emitted);
        Assert.EndsWith("int __e4 = await pending;\nref (__e1 ? ref MistOwnership.PresentPayload(ref maybe)[0] : ref __e2[__e3]), __e4", emitted);
    }

    [Fact]
    public void AnAwaitedUnitSeparatesSwitchSelectionFromTheReferenceToTheChosenArm()
    {
        var node = HandBuiltModel.Node();
        var element = Element();
        var argument = new SwitchExpression(node, f.Condition(),
        [
            new SwitchArm(node, new ComparisonPattern(node, f.Boolean, ComparisonKind.Equal, HandBuiltModel.Literal(f.Boolean, true)), null, element),
            new SwitchArm(node, new CatchAllPattern(node, f.Boolean, null), null, Ref(f.Local("other", element.Type))),
        ], element.Type);

        var emitted = Emit(argument, unit: true);

        Assert.Matches(@"(?s)switch \(flag\).*case true:.*__e1 = 0;.*__e3 = Sink.Risky\(\);.*case var _:.*__e1 = 1;", emitted);
        Assert.EndsWith("await pending;\nref (__e1 == 0 ? ref __e2[__e3] : ref other), Standard.Void.Instance", emitted);
    }

    [Fact]
    public void AConditionalCallPreparesItsArgumentsOnlyForAPresentReceiver()
    {
        var node = HandBuiltModel.Node();
        var first = LendingConventionTests.Declared(LendingConventionTests.Type("owned type parameter"), "borrowed");
        var method = new Method("Show", f.Void, [first, new Parameter("second", f.Int32)], default) { DeclaringType = f.Box };
        var receiver = Ref(f.Local("box", f.Optional(f.Box)));
        var access = new MemberAccessExpression(node, receiver, method.Name, f.Void, isConditional: true);
        var update = Assign(f.Local("x", f.Int32), f.Call(f.Risky));
        var call = new InvocationExpression(node, access, [update, Drop(f.Local("pending", f.Task))], f.Void, method, [f.Int32, f.Int32]);
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();

        BodyEmitter.EmitSequenced(call, null, writer, new DiagnosticBag());

        Assert.Matches(@"(?s)if \(__e1 is not null\)\s+\{\s+int __e2 = x = Sink.Risky\(\);\s+int __e3 = await pending;\s+__e1\?\.Show\(ref __e2, __e3\);", writer.ToString());
    }

    private IndexExpression Element()
    {
        var type = LendingConventionTests.Type("owned struct");
        var items = Ref(f.Local("items", SizedSequenceTypes.ArrayOf(type, null)));
        return new IndexExpression(HandBuiltModel.Node(), items, f.Call(f.Risky), type);
    }

    private string Emit(Expression argument, bool unit = false)
    {
        var first = LendingConventionTests.Declared(LendingConventionTests.Type("owned type parameter"), "borrowed");
        var second = new Parameter("second", unit ? new StructType("Void", "Standard", null, null, null) { Assembly = f.Model.Model.AddStandardAssembly() } : f.Int32);
        Parameter[] parameters = [first, second];
        Expression[] arguments = [argument, Drop(f.Local("pending", f.ValueTaskOf(second.Type)))];
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();
        BodyEmitter.ResetTemporaries();

        using var plan = BodyEmitter.EmitHoisted(UnitHoisting.Plan(arguments, parameters), writer, diagnostics);
        BodyEmitter.EmitArguments(arguments, parameters, [argument.Type, second.Type], writer, diagnostics);
        return writer.ToString().ReplaceLineEndings("\n");
    }
}