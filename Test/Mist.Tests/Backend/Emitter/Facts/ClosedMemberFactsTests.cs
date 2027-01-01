using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Backend.Emitter.Facts;

[Trait("Tier", "1")]
public sealed class ClosedMemberFactsTests
{
    [Fact]
    public void AnUncalledLocalNestedInAnotherFunctionStillGetsItsOwnWaitReading()
    {
        var owner = HandBuiltModel.Class("Owner");
        var outer = new WaitMember(new Method("Run", owner, [], default), owner, TypeSubstitution.Empty);
        var inner = new Method("Inner", owner, [], new MemberModifiers { IsAsync = true });
        var type = new FunctionType([], owner);
        var nested = new LoweredBlock("nested");
        var body = new LoweredBlock("body");
        nested.Statements.Add(new Evaluate(inner, new MakeFunction(inner, new LoweredFunction(inner, [], new LoweredBlock(inner), owner, []), type)));
        body.Statements.Add(new Evaluate(nested, new MakeFunction(nested, new LoweredFunction(nested, [], nested, owner, []), type)));

        var roots = WaitFacts.Roots(outer, body);

        Assert.Contains(outer with { Declaration = inner }, roots);
    }

    [Fact]
    public void AClosedContractCannotExposeAnInternalArgument()
    {
        var contract = new AbstractType("Copy<>", "Test", null, null, null);
        var hidden = HandBuiltModel.Class("Hidden");
        hidden.Modifiers = new MemberModifiers { Accessibility = Accessibility.Internal };

        Assert.Equal(Accessibility.Internal, ProgramFacts.TypeAccess(new ConstructedType(contract, [hidden])));
        Assert.Equal(Accessibility.Public, ProgramFacts.TypeAccess(new ConstructedType(contract, [HandBuiltModel.Class("Visible")])));
    }

    [Fact]
    public void ANativeDefaultBelongsToItsClosedInterfaceEvenOnAConcreteReceiver()
    {
        var contract = new AbstractType("Default<>", "Test", null, null, null) { Assembly = MistAssembly.Ambient };
        var element = HandBuiltModel.Class("Element");
        var slot = new Method("Read", element, [], default) { DeclaringType = contract, HasNativeBody = true };
        var closing = new ConstructedType(contract, [element]);
        var selected = new MethodKey(slot, HandBuiltModel.Class("Reader"), []) { Contract = closing };

        var resolved = ProgramFacts.Resolve(selected, null);

        Assert.Same(closing, resolved.Owner);
        Assert.Null(resolved.Contract);
    }
}