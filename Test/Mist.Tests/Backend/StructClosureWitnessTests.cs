using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Backend.ValueRouteProbes;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class StructClosureWitnessTests
{
    private const string Copy = "var __closing_Tǀcaptured = this.__closing_T;";

    private readonly HandBuiltSlots slots = new();

    [Theory]
    [InlineData("lambda", 1)]
    [InlineData("nested lambda", 1)]
    [InlineData("local function", 1)]
    [InlineData("switch arm", 1)]
    [InlineData("no closure", 0)]
    public void AStructsClosureTestsItsTypeParameterAgainstACopyOfTheWitness(string shape, int copies)
    {
        var lines = Emitted(HandBuiltModel.Struct("Tester<>"), shape);

        var test = Assert.Single(lines, line => line.Contains(".Is(", StringComparison.Ordinal));
        Assert.Contains(copies == 0 ? "__closing_T.Is(" : "__closing_Tǀcaptured.Is(", test, StringComparison.Ordinal);
        Assert.Equal(copies, lines.Count(line => line == Copy));
        Assert.True(lines.IndexOf(Copy) < lines.IndexOf(test), string.Join("\n", lines));
    }

    [Fact]
    public void AClasssClosureReadsTheWitnessThroughItsReceiver()
    {
        var lines = Emitted(HandBuiltModel.Class("Tester<>"), "lambda");

        Assert.Contains(lines, line => line.Contains("__closing_T.Is(", StringComparison.Ordinal));
        Assert.DoesNotContain(Copy, lines);
    }

    [Fact]
    public void ADefaultRestatedIntoAStructTestsItsParameterAgainstACopyOfTheStructsWitness()
    {
        var checker = new AbstractType("IChecker<>", "Probe", new Scope(null), null, null) { Modifiers = new MemberModifiers { Accessibility = Accessibility.Public } };
        var u = Checked(checker, "U", "lambda");
        var tester = HandBuiltModel.Struct("Tester<>");
        var t = new TypeParameter("T", 0, tester.Scope, tester);
        tester.TypeParametersList.Add(t);
        tester.BaseAbstractTypes.Add(slots.Closed(checker, t));

        var lines = Written(tester, t, u);

        var copy = lines.FindIndex(line => line.StartsWith("var __closing_T", StringComparison.Ordinal) && line.EndsWith("captured = this.__closing_T;", StringComparison.Ordinal));
        var test = lines.FindIndex(line => line.Contains("captured.Is(", StringComparison.Ordinal));
        Assert.InRange(copy, 0, test - 1);
        Assert.DoesNotContain(lines, line => line.Contains("__closing_T.Is(", StringComparison.Ordinal) || line.Contains("__closing_U.Is(", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AWitnessBuiltFromAStructsOwnHoldsItOutsideTheTest(bool structure)
    {
        ConcreteType tester = structure ? HandBuiltModel.Struct("Tester<>") : HandBuiltModel.Class("Tester<>");
        var t = new TypeParameter("T", 0, tester.Scope, tester);
        tester.TypeParametersList.Add(t);
        var pair = Generic("Pair<>");
        using var routes = SlotRoutes.Enter([]);
        using var witnesses = ClosingWitnesses.Enter([t, pair.TypeParametersList[0]]);

        var witness = BodyEmitter.Witness(slots.Closed(pair, t), new DiagnosticBag());

        Assert.Equal(structure, witness.StartsWith("(__closing_T switch { var __closing_Tǀheld => new ", StringComparison.Ordinal));
        Assert.Contains(structure ? "Same([..__closing_Tǀheld.Values])" : "Same([..__closing_T.Values])", witness, StringComparison.Ordinal);
    }

    private List<string> Emitted(ConcreteType type, string shape)
    {
        return Written(type, Checked(type, "T", shape));
    }

    private TypeParameter Checked(MemberType type, string name, string shape)
    {
        var t = new TypeParameter(name, 0, type.Scope, type);
        type.TypeParametersList.Add(t);
        type.MethodsList.Add(new Method("Run", slots.Int, [new Parameter("x", UnknownType.Instance)], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = type,
            Scope = type.Scope,
            Body = HandBuiltModel.Block(Tests(shape, t)),
        });
        return t;
    }

    private List<string> Written(ConcreteType type, params TypeParameter[] witnessed)
    {
        _ = Ring(slots, out var capacity);
        using var routes = SlotRoutes.Enter([capacity]);
        using var witnesses = ClosingWitnesses.Enter(witnessed);

        var diagnostics = new DiagnosticBag();
        var model = slots.Refinements.Built.Model;
        var writer = new CSharpWriter();
        BodyEmitter.ResetTemporaries();
        TypeEmitter.EmitTypeBody(type, ConstraintClosureMap.Build(model, diagnostics), model.VariadicUses, writer, diagnostics);
        Assert.Empty(diagnostics.ToImmutableArray());
        return [.. writer.ToString().Split('\n').Select(line => line.Trim())];
    }

    private Statement Tests(string shape, TypeParameter t)
    {
        var x = HandBuiltRefinements.Local(UnknownType.Instance, "x");
        var test = Is(slots, x, Tested(t, null));

        return shape switch
        {
            "lambda" => Declared(Lambda(test)),
            "nested lambda" => Declared(Lambda(Lambda(test))),
            "switch arm" => Declared(Lambda(Switch(slots, x, Tested(t, "match")))),
            "local function" => new LocalFunctionStatement(
                new Method("Local", test.Type, [], new MemberModifiers()) { Body = HandBuiltModel.Block(new ReturnStatement(test, test.Type)) }, []),
            _ => new LocalDeclarationStatement(new LocalVariable("tested", test.Type), test),
        };
    }

    private static LocalDeclarationStatement Declared(LambdaExpression lambda)
    {
        return new LocalDeclarationStatement(new LocalVariable("test", lambda.Type), lambda);
    }

    private static LambdaExpression Lambda(Expression body)
    {
        return new LambdaExpression(HandBuiltModel.Node(), [], body, null, isStatic: false, new FunctionType([], body.Type));
    }
}