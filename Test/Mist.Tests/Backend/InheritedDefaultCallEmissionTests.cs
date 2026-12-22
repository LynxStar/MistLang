using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend;

[Trait("Tier", "1")]
public sealed class InheritedDefaultCallEmissionTests
{
    private static readonly MemberModifiers Public = new() { Accessibility = Accessibility.Public };

    private readonly HandBuiltModel model = new();
    private readonly AbstractType sink = new("Sink<>", "Probe", parentScope: null, declaringType: null, declarationNode: null)
    {
        Assembly = new("Probe", MistAssemblyKind.Self),
    };

    private readonly Method selected;
    private readonly ClassType restating = HandBuiltModel.Class("Base");
    private readonly ClassType middle;
    private readonly ClassType derived;

    public InheritedDefaultCallEmissionTests()
    {
        var element = new TypeParameter("E", 0, sink.Scope, sink);
        sink.TypeParametersList.Add(element);
        selected = Observe(sink, element, HandBuiltModel.Block());
        restating.BaseAbstractTypes.Add(new ConstructedType(sink, [model.Type("Int32")]));
        middle = HandBuiltModel.Class("Middle", restating);
        derived = HandBuiltModel.Class("Derived", middle);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ACallToAnInheritedDefaultNamesTheRestatingClassPastASameNamedMember(bool declaredBetween)
    {
        _ = Observe(declaredBetween ? middle : derived, model.Type("Int64"));

        Assert.Equal("((Base)value).Observe(5)", Call(selected, "Int32"));
    }

    [Fact]
    public void ACallToTheSameNamedMemberKeepsItsReceiver()
    {
        var own = Observe(derived, model.Type("Int64"));

        Assert.Equal("value.Observe(5L)", Call(own, "Int64"));
    }

    [Fact]
    public void AnInheritedDefaultNothingHidesKeepsItsReceiver()
    {
        Assert.Equal("value.Observe(5)", Call(selected, "Int32"));
    }

    [Fact]
    public void AMemberThatFillsTheSlotLeavesNoRestatementToName()
    {
        _ = Observe(derived, model.Type("Int32"));

        Assert.Null(HiddenBaseCall.ReceiverType(derived, selected));
        Assert.Null(HiddenBaseCall.ReceiverType(restating, selected));
    }

    [Fact]
    public void AGenericRestatingClassIsClosedAsTheReceiverReachesIt()
    {
        var ancestor = HandBuiltModel.Class("Origin<>");
        var item = new TypeParameter("T", 0, ancestor.Scope, ancestor);
        ancestor.TypeParametersList.Add(item);
        ancestor.BaseAbstractTypes.Add(new ConstructedType(sink, [item]));
        var receiver = HandBuiltModel.Class("Leaf<>");
        var passed = new TypeParameter("U", 0, receiver.Scope, receiver);
        receiver.TypeParametersList.Add(passed);
        receiver.BaseType = new ConstructedType(ancestor, [passed]);
        _ = Observe(receiver, model.Type("Object"));

        var named = HiddenBaseCall.ReceiverType(new ConstructedType(receiver, [model.Type("Int32")]), selected);

        Assert.Equal("Probe.Origin<int>", TypeNameEmitter.Emit(named!));
    }

    private string Call(Method method, string parameter)
    {
        var receiver = new LocalReferenceExpression(HandBuiltModel.Node(), new LocalVariable("value", derived));
        var access = new MemberAccessExpression(HandBuiltModel.Node(), receiver, "Observe", method.ReturnType);

        return BodyEmitter.Render(new InvocationExpression(HandBuiltModel.Node(), access,
            [HandBuiltModel.Literal(model.Type(parameter), 5L)], method.ReturnType, method, [model.Type(parameter)]), new DiagnosticBag());
    }

    private Method Observe(MemberType owner, IMistType item, Block? body = null)
    {
        var method = new Method("Observe", model.Type("Int32"), [new Parameter("item", item)], Public) { DeclaringType = owner, Body = body };
        owner.MethodsList.Add(method);
        return method;
    }
}