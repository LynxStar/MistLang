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
public sealed class FlagReadEmissionTests
{
    private readonly HandBuiltModel model = new();
    private readonly EnumType access;

    public FlagReadEmissionTests()
    {
        access = HandBuiltModel.Enum("Access", model.Type("Int32"));
        access.IsFlags = true;
        access.Assembly = new MistAssembly("Probe", MistAssemblyKind.Ambient);
    }

    [Fact]
    public void FlagsThatCanBeWrittenTwiceAreComparedWithWhatIsOn()
    {
        AssertEmits("(x & Probe.Access.Read) == Probe.Access.Read", Read(Local("x"), Constant("Read")));
        AssertEmits("(x & m) == m", Read(Local("x"), Local("m")));
        AssertEmits("(x & (Probe.Access.Read | m)) == (Probe.Access.Read | m)", Read(Local("x"), Literal(Constant("Read"), Local("m"))));
        AssertEmits("(Load() & m) == m", Read(Call("Load", access), Local("m")));
    }

    [Fact]
    public void FlagsThatRunSomethingAreWrittenOnceAfterTheReceiver()
    {
        AssertEmits("(~x & Wanted()) == 0", Read(Local("x"), Call("Wanted", access)));
        AssertEmits("(~Load() & (Wanted() | m)) == 0", Read(Call("Load", access), Literal(Call("Wanted", access), Local("m"))));
    }

    [Fact]
    public void AReceiverThatBindsLooserThanTheOperatorIsParenthesized()
    {
        var fallback = new CoalesceExpression(HandBuiltModel.Node(), Local("a"), Local("b"), access);

        AssertEmits("((a ?? b) & m) == m", Read(fallback, Local("m")));
        AssertEmits("(~(a ?? b) & Wanted()) == 0", Read(fallback, Call("Wanted", access)));
    }

    [Fact]
    public void AReadIsAnOperandOfItsOwn()
    {
        var read = Read(Local("x"), Local("m"));

        AssertEmits("!((x & m) == m)", new UnaryExpression(HandBuiltModel.Node(), UnaryOperatorKind.LogicalNot, read, read.Type));
        AssertEmits("on == ((x & m) == m)", new BinaryExpression(HandBuiltModel.Node(),
            new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("on", read.Type)), BinaryOperatorKind.Equal, read, read.Type));
    }

    [Fact]
    public void AReceiverEvaluatedBeforeAHoistedCallIsStoredAheadOfIt()
    {
        var read = Read(Call("Load", access), Call("Wanted", access, Call("Mark", model.Type("Void"))));
        var writer = new CSharpWriter();

        BodyEmitter.ResetTemporaries();
        BodyEmitter.EmitStatement(new LocalDeclarationStatement(new LocalVariable("result", read.Type), read), writer, new DiagnosticBag());

        Assert.Equal("""
            Probe.Access __e1 = Load();
            Mark();
            bool result = (~__e1 & Wanted(Standard.Void.Instance)) == 0;
            """.ReplaceLineEndings("\n"), writer.ToString().Trim().ReplaceLineEndings("\n"));
    }

    private static void AssertEmits(string expected, Expression expression)
    {
        var diagnostics = new DiagnosticBag();

        Assert.Equal(expected, BodyEmitter.Render(expression, diagnostics));
        Assert.Empty(diagnostics.ToImmutableArray());
    }

    private FlagReadExpression Read(Expression receiver, Expression flags)
    {
        return new FlagReadExpression(HandBuiltModel.Node(), receiver, flags, access, model.Type("Boolean"));
    }

    private FlagsLiteralExpression Literal(params Expression[] elements)
    {
        return new FlagsLiteralExpression(HandBuiltModel.Node(), elements, access);
    }

    private MemberAccessExpression Constant(string name)
    {
        var member = new EnumMember(name, false, HandBuiltModel.Literal(model.Type("Int32"), 1L));
        return new MemberAccessExpression(HandBuiltModel.Node(), new TypeReferenceExpression(HandBuiltModel.Node(), access), name, access, member: new EnumMemberResult(member, access));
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