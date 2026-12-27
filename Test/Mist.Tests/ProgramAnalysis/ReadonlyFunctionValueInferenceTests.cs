using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class ReadonlyFunctionValueInferenceTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void AnUnknownFunctionTargetNeedsThePureTypePromise(bool pure, bool expectedReadonly)
    {
        var integer = new HandBuiltModel().Type("Int32");
        var function = new FunctionType([], integer, isPure: pure);
        var parameter = new Parameter("callback", function);
        var callback = new LocalVariable(parameter.Name, parameter.Type) { Parameter = parameter };
        var caller = new Method("Run", integer, [parameter], default)
        {
            DeclaringType = HandBuiltModel.Class("Runner"),
            Body = HandBuiltModel.Block(Invoke(callback, function)),
        };

        Assert.Equal(expectedReadonly, new ReadonlyInference(new FlowGraphs()).IsReadonly(caller));
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void CallingAKnownPlainLambdaIncludesItsScopeExitEffect(bool declaresTicket, bool invokesCallback, bool expectedReadonly)
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var function = new FunctionType([], integer);
        var ticket = HandBuiltModel.Class("Ticket");
        ticket.Modifiers = new MemberModifiers { Discipline = SubstructuralDiscipline.Linear };
        var closed = new Field("closed", integer, OwnershipKind.Unrestricted, new MemberModifiers { IsStatic = true })
        {
            DeclaringType = ticket,
            Initializer = HandBuiltModel.Literal(integer, 0L),
        };
        ticket.FieldsList.Add(closed);
        var write = new AssignmentExpression(HandBuiltModel.Node(), new FieldReferenceExpression(HandBuiltModel.Node(), closed),
            HandBuiltModel.Literal(integer, 1L), integer);
        ticket.MethodsList.Add(new Method("Drop", model.Type("Void"), [], new MemberModifiers { Accessibility = Accessibility.Public })
        {
            DeclaringType = ticket,
            Body = HandBuiltModel.Block(new ExpressionStatement(write)),
        });

        var read = new ReturnStatement(new FieldReferenceExpression(HandBuiltModel.Node(), closed), integer);
        var declaration = new LocalDeclarationStatement(new LocalVariable("ticket", ticket),
            new NewExpression(HandBuiltModel.Node(), ticket, [], null, [], []));
        var lambdaBody = declaresTicket ? HandBuiltModel.Block(declaration, read) : HandBuiltModel.Block(read);
        var lambda = new LambdaExpression(HandBuiltModel.Node(), [], null, lambdaBody, false, function);
        var callback = new LocalVariable("callback", function);
        var caller = new Method("Run", integer, [], new MemberModifiers { IsStatic = true })
        {
            DeclaringType = ticket,
            Body = HandBuiltModel.Block(
                new LocalDeclarationStatement(callback, lambda),
                invokesCallback ? Invoke(callback, function) : new ReturnStatement(HandBuiltModel.Literal(integer, 0L), integer)),
        };

        var signatures = ConstructorSignatures.Publish(new FlowGraphs(), [ticket], []);

        Assert.Equal(expectedReadonly, new ReadonlyInference(new FlowGraphs(), constructors: signatures).IsReadonly(caller));
    }

    private static ReturnStatement Invoke(LocalVariable callback, FunctionType type)
    {
        var call = new InvocationExpression(HandBuiltModel.Node(), Reference(callback), [], type.ReturnType, method: null, type.ParameterTypes);
        return new ReturnStatement(call, type.ReturnType);
    }

    private static LocalReferenceExpression Reference(LocalVariable local)
    {
        return new LocalReferenceExpression(HandBuiltModel.Node(), local);
    }
}