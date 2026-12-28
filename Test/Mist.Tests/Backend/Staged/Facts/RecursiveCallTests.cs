using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Staged.Facts;

public sealed class RecursiveCallTests
{
    [Fact]
    [Trait("Tier", "1")]
    public void ARefinementOfTheSameArgumentDoesNotRequestAnotherWaitReading()
    {
        var host = Class("Program");
        var method = new Method("Again", host, [], new MemberModifiers { IsStatic = true }) { DeclaringType = host };
        method.TypeParametersList.Add(new TypeParameter("T", 0, host.Scope, null) { DeclaringMethod = method });
        var owner = WaitMember.Of(method, TypeSubstitution.ForMethod(method, [host]));
        var repeated = WaitMember.Of(method, TypeSubstitution.ForMethod(method, [Refined(host)]));
        var different = WaitMember.Of(method, TypeSubstitution.ForMethod(method, [Refined(Class("Other"))]));

        Assert.True(RecursiveCalls.SharesBody(owner, repeated));
        Assert.False(RecursiveCalls.SharesBody(owner, different));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData(false)]
    [InlineData(true)]
    public void AScalarRecursionCanShareItsRepeatedWrapperUnlessTheBodyObservesTheArgument(bool observes)
    {
        var model = new HandBuiltModel();
        var integer = model.Type("Int32");
        var text = model.Type("String");
        var host = Class("Program");
        var wrapper = Class("Wrap<>");
        _ = DeclarationFragments.Parameter(wrapper, wrapper.Scope, "U");
        var input = new Parameter("n", integer);
        var body = Block();
        var method = new Method("Count", integer, [input], new MemberModifiers { IsStatic = true })
        {
            Body = body,
            DeclaringType = host,
        };
        var parameter = new TypeParameter("T", 0, host.Scope, null) { DeclaringMethod = method };
        method.TypeParametersList.Add(parameter);
        var union = new UnionType([parameter, text]);
        var local = new LocalVariable("value", union);
        var reference = new MethodReferenceExpression(Node(), method, [new ConstructedType(wrapper, [parameter])]);
        var call = new InvocationExpression(Node(), reference, [LifetimeFragments.Ref(input)], integer, method, [integer]);
        body.Statements =
        [
            new LocalDeclarationStatement(local, Literal(text, "ok")),
            new IfStatement(Literal(model.Type("Boolean"), false), Block(new ReturnStatement(Literal(integer, 0L), integer)), null),
            new ReturnStatement(call, integer),
        ];
        if(observes)
        {
            var type = model.Type("Type");
            body.Statements = [new LocalDeclarationStatement(new LocalVariable("seen", type), new TypeLiteralExpression(Node(), parameter, type)), .. body.Statements];
        }

        var current = new ConstructedType(wrapper, [integer]);
        var next = new ConstructedType(wrapper, [current]);
        var closing = TypeSubstitution.ForMethod(method, [current]);
        var target = new MethodKey(method, host, [next]);
        var owner = WaitMember.Of(method, closing);
        var called = WaitMember.Of(method, TypeSubstitution.ForMethod(method, [Refined(next)]));

        Assert.Same(observes ? next : current, Assert.Single(RecursiveCalls.Share(method, closing, target).Arguments));
        Assert.Equal(!observes, RecursiveCalls.SharesBody(owner, called));
    }
}