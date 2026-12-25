using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class FlagsLiteralEmissionTests
{
    private readonly HandBuiltModel model = new();
    private readonly EnumType access;

    public FlagsLiteralEmissionTests()
    {
        access = HandBuiltModel.Enum("Access", model.Type("Int32"));
        access.IsFlags = true;
        access.Assembly = new MistAssembly("Probe", MistAssemblyKind.Ambient);
    }

    [Fact]
    public void NothingOnIsTheZeroOfTheEnum()
    {
        AssertEmits("(Probe.Access)0", Literal());
    }

    [Theory]
    [InlineData("(a)", "a")]
    [InlineData("(a | b)", "a", "b")]
    [InlineData("(b | a | b)", "b", "a", "b")]
    public void ElementsAreCombinedInTheOrderTheyAreWritten(string expected, params string[] elements)
    {
        AssertEmits(expected, Literal([.. elements.Select(Local)]));
    }

    [Fact]
    public void ANestedLiteralIsAnOperandOfItsOwn()
    {
        AssertEmits("(a | (b | c) | (Probe.Access)0)", Literal(Local("a"), Literal(Local("b"), Local("c")), Literal()));
    }

    [Fact]
    public void AnElementThatBindsLooserThanTheOperatorIsParenthesized()
    {
        var fallback = new CoalesceExpression(HandBuiltModel.Node(), Local("a"), Local("b"), access);

        AssertEmits("((a ?? b) | c)", Literal(fallback, Local("c")));
    }

    [Fact]
    public void AnAwaitedElementStaysBetweenItsNeighbours()
    {
        AssertEmits("(First() | await Second() | Third())", Literal(Call("First", access), Await("Second"), Call("Third", access)));
    }

    [Fact]
    public void AnElementEvaluatedBeforeAHoistedCallIsStoredAheadOfIt()
    {
        var unit = model.Type("Void");
        var literal = Literal(Call("First", access), Call("Second", access, Call("Mark", unit)), Call("Third", access));
        var writer = new CSharpWriter();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitStatement(new LocalDeclarationStatement(new LocalVariable("result", access), literal), writer, new DiagnosticBag());

        Assert.Equal("""
            Probe.Access __e1 = First();
            Mark();
            Probe.Access result = (__e1 | Second(Standard.Void.Instance) | Third());
            """.ReplaceLineEndings("\n"), writer.ToString().Trim().ReplaceLineEndings("\n"));
    }

    [Fact]
    public void AComparisonKeepsTheLiteralWhole()
    {
        var comparison = new BinaryExpression(HandBuiltModel.Node(), Local("a"), BinaryOperatorKind.Equal, Literal(Local("b"), Local("c")), model.Type("Boolean"));

        AssertEmits("a == (b | c)", comparison);
    }

    private static void AssertEmits(string expected, Expression expression)
    {
        var diagnostics = new DiagnosticBag();

        Assert.Equal(expected, BodyEmitter.Render(expression, diagnostics));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private FlagsLiteralExpression Literal(params Expression[] elements)
    {
        return new FlagsLiteralExpression(HandBuiltModel.Node(), elements, access);
    }

    private InvocationExpression Await(string name)
    {
        var task = new ClassType("Task<>", "Standard", new Scope(null), null, null);
        var parameter = new TypeParameter("T", 0, task.Scope, task);
        task.TypeParametersList.Add(parameter);
        var started = Call(name, new ConstructedType(task, [access]));
        var drop = new Method("Drop", parameter, [], new MemberModifiers { IsIntrinsic = true }) { DeclaringType = task };
        return new InvocationExpression(HandBuiltModel.Node(), new MemberAccessExpression(HandBuiltModel.Node(), started, drop.Name, access), [], access, drop, []);
    }

    private static InvocationExpression Call(string name, IMistType result, params Expression[] arguments)
    {
        var parameters = arguments.Select((argument, i) => new Parameter($"p{i}", argument.Type)).ToList();
        var method = new Method(name, result, parameters, new MemberModifiers { IsStatic = true });
        return new InvocationExpression(HandBuiltModel.Node(), new MethodReferenceExpression(HandBuiltModel.Node(), method), arguments, result, method, [.. arguments.Select(argument => argument.Type)]);
    }

    private LocalReferenceExpression Local(string name)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable(name, access));
    }
}