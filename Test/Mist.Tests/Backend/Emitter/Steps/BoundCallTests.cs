using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Steps;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Backend.Emitter.Steps;

[Trait("Tier", "2")]
public sealed class BoundCallTests
{
    [Fact]
    public void ACallableArgumentKeepsItsBoundOverloadBesideANamedDelegate()
    {
        var model = new HandBuiltModel();
        var owner = Class("Program");
        var integer = model.Type("Int32");
        var truth = model.Type("Boolean");
        var function = new FunctionType([integer], truth);
        var modifiers = new MemberModifiers { IsStatic = true };
        var predicate = Class("Predicate", new ClassType("MulticastDelegate", "System", null, null, null));
        _ = DeclarationFragments.Method(predicate, "Invoke", truth, integer);
        var other = new Method("Choose", integer, [new Parameter("test", predicate)], modifiers) { DeclaringType = owner };
        var selected = new Method(other.Name, integer, [new Parameter("test", function)], modifiers) { DeclaringType = owner };
        owner.MethodsList.AddRange([other, selected]);
        var input = new Parameter("input", function);
        var call = new InvocationExpression(Node(), new MethodReferenceExpression(Node(), selected), [LifetimeFragments.Ref(input)], integer, selected, [function]);
        var body = Block(new ReturnStatement(call, integer));
        var caller = new Method("Run", integer, [input], modifiers) { DeclaringType = owner, Body = body };
        var request = TestRequests.Create(caller, body, TypeSubstitution.Empty, LifetimePlan.Empty, new([]), truth, integer);

        var lowered = BodyLowering.Lower(request);

        var invocation = Assert.Single(lowered.Block.Statements.OfType<Declare>().Select(step => step.Initial).OfType<Call>());
        Assert.Same(selected, invocation.Target.Declaration);
        Assert.Same(function, Assert.Single(invocation.Arguments).Slot);
    }
}