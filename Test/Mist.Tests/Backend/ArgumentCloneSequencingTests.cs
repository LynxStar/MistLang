using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend;

[Trait("Tier", "2")]
public sealed class ArgumentCloneSequencingTests
{
    private readonly ClassType owner = Class("Program");
    private readonly ClassType box = OwnedClass("Box");
    private readonly StructType number = new("Int32", "Standard", null, null, null);

    [Fact]
    public void ThePlanEvaluatesWrittenCallsBeforeTheInsertedClone()
    {
        var read = Call("Read", number);
        var source = Call("FindBox", box);
        var clone = new CloneExpression(Node(), source);
        var bump = Call("Bump", number);
        var keep = Call("Keep", number, read, clone, bump);

        using var plan = UnitHoisting.Plan(keep);

        Assert.Collection(plan.Steps,
            step => Assert.Same(read, step.Expression),
            step => Assert.Same(source, step.Expression),
            step => Assert.Same(bump, step.Expression));
    }

    [Fact]
    public void ThePlanLeavesAnUnobservedCloneInItsArgument()
    {
        var clone = new CloneExpression(Node(), LocalBox());
        var keep = Call("Keep", number, Call("Read", number), clone, Literal(number, 1L));

        using var plan = UnitHoisting.Plan(keep);

        Assert.True(plan.IsEmpty);
    }

    [Fact]
    public void TheEmitterReadsTheCloneSourceAfterTheWrittenCalls()
    {
        var snapshot = new LocalReferenceExpression(Node(), new LocalVariable("snapshot", number));
        var keep = Call("Keep", number, snapshot, Call("First", number),
            new CloneExpression(Node(), LocalBox()), Call("Second", number));
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitStatement(new ExpressionStatement(keep), writer, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Equal("""
            int __e1 = snapshot;
            int __e2 = First();
            int __e3 = Second();
            Keep(__e1, __e2, source.Clone(), __e3);
            """, writer.ToString().ReplaceLineEndings("\n").TrimEnd());
    }

    [Fact]
    public void AnInitializerRunsTheWrittenCallsAfterConstruction()
    {
        var keep = Call("Keep", number, new CloneExpression(Node(), LocalBox()), Call("Bump", number));
        var entry = new ObjectInitializerAssignment(Node(), "Value", keep, number);
        var sink = Class("Sink");
        var creation = new NewExpression(Node(), sink, [], null, [entry], null);
        var writer = new CSharpWriter();
        var diagnostics = new DiagnosticBag();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitStatement(new LocalDeclarationStatement(new LocalVariable("sink", sink), creation), writer, diagnostics);

        Assert.Empty(diagnostics.Admitted);
        Assert.Equal("Sink sink = new Sink() { Value = (((int)(Bump())) switch { var __e1 => Keep(source.Clone(), __e1) }) };",
            writer.ToString().TrimEnd());
    }

    private LocalReferenceExpression LocalBox()
    {
        return new LocalReferenceExpression(Node(), new LocalVariable("source", box));
    }

    private InvocationExpression Call(string name, IMistType result, params Expression[] arguments)
    {
        var types = arguments.Select(argument => argument.Type).ToArray();
        var parameters = types.Select((type, index) => new Parameter($"arg{index}", type)).ToList();
        var method = new Method(name, result, parameters, new MemberModifiers { IsStatic = true }) { DeclaringType = owner };
        return new InvocationExpression(Node(), new MethodReferenceExpression(Node(), method), arguments, result, method, types);
    }
}