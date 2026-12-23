using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

// abstract ISource { type Item; Item Echo(Item p0) { } }   class Wrd : ISource { type Item = string; }
[Trait("Tier", "2")]
public sealed class DefaultSlotBindingTests
{
    private readonly BindingFragments f = new();
    private readonly AbstractType source = new("ISource", "Probe", new Scope(null), null, null);
    private readonly TypeSlot item;
    private readonly Method echo;

    public DefaultSlotBindingTests()
    {
        item = new TypeSlot("Item", 0, source.Scope, source);
        source.TypeSlotsList.Add(item);
        echo = new Method("Echo", item, [new Parameter("p0", item)], DeclarationFragments.Public)
        {
            DeclaringType = source,
            Scope = source.Scope,
            Body = HandBuiltModel.Block(),
        };
        source.MethodsList.Add(echo);
    }

    [Theory]
    [InlineData("class")]
    [InlineData("struct")]
    [InlineData("derived")]
    [InlineData("generic")]
    [InlineData("constrained")]
    [InlineData("refined")]
    public void ADefaultCalledOnAConcreteTypeIsReadUnderTheTypeThatFillsTheSlot(string form)
    {
        var call = Assert.IsType<InvocationExpression>(PostfixBinder.BindPostfix(Call("source"), Naming(Receiver(form)), f.Builder));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(f.Built.Type("String"), call.Type);
        Assert.Same(f.Built.Type("String"), Assert.Single(call.ParameterTypes!));
    }

    [Fact]
    public void ADefaultCalledByItsNameInAConformerIsReadUnderTheTypeThatFillsTheSlot()
    {
        var conformer = Conformer(HandBuiltModel.Class("Wrd"), f.Built.Type("String"));
        var binding = new BindingContext(new BodyScope(conformer.Scope), null);
        var node = new PostfixNode { Target = BindingFragments.Identifier("Echo"), Suffix = [Invocation()] };

        var call = Assert.IsType<InvocationExpression>(PostfixBinder.BindPostfix(node, Naming(null, binding), f.Builder));

        Assert.Same(f.Built.Type("String"), call.Type);
    }

    [Fact]
    public void ADefaultCalledOnTheAbstractIsStillReadInItsSlot()
    {
        var group = new MethodGroupExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(source), "Echo", [echo], null);

        Assert.Same(item, Resolved(group));
    }

    private IMistType Resolved(MethodGroupExpression group)
    {
        return TypeSubstitution.Empty.WithAssociatedTypes(group.SourceReceiver, echo, f.Built.Interner).Apply(echo.ReturnType, f.Built.Interner);
    }

    private IMistType Receiver(string form)
    {
        var text = f.Built.Type("String");
        switch(form)
        {
            case "struct":
                return Conformer(HandBuiltModel.Struct("Wrd"), text);
            case "derived":
                return HandBuiltModel.Class("Low", Conformer(HandBuiltModel.Class("Wrd"), text));
            case "generic":
                var generic = HandBuiltModel.Class("Wrd<>");
                var own = new TypeParameter("T", 0, generic.Scope, generic);
                generic.TypeParametersList.Add(own);
                return f.Built.Interner.GetOrCreateConstructedType(Conformer(generic, own), [text]);
            case "constrained":
                var parameter = new TypeParameter("U", 0, new Scope(null), null);
                parameter.ConstraintsList.Add(new TypeConstraint(Conformer(HandBuiltModel.Class("Wrd"), text)));
                return parameter;
            case "refined":
                return HandBuiltModel.Refined(Conformer(HandBuiltModel.Class("Wrd"), text));
            default:
                return Conformer(HandBuiltModel.Class("Wrd"), text);
        }
    }

    private T Conformer<T>(T conformer, IMistType filler)
        where T : ConcreteType
    {
        conformer.BaseAbstractTypes.Add(source);
        conformer.NestedTypes.Add(new TypeAlias("Item", "Probe", conformer.Scope, conformer, null!) { AliasedType = filler });
        return conformer;
    }

    private BindingContext Naming(IMistType? receiver, BindingContext? within = null)
    {
        var binding = within ?? f.Binding;
        binding.Scope.DeclareLocal(new LocalVariable("text", f.Built.Type("String")), HandBuiltModel.Node(), f.Diagnostics);
        if(receiver is not null)
        {
            binding.Scope.DeclareLocal(new LocalVariable("source", receiver), HandBuiltModel.Node(), f.Diagnostics);
        }

        return binding;
    }

    private static PostfixNode Call(string receiver)
    {
        return new PostfixNode
        {
            Target = BindingFragments.Identifier(receiver),
            Suffix = [new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("Echo") }, Invocation()],
        };
    }

    private static InvocationSuffixPostfixSuffixNode Invocation()
    {
        return new InvocationSuffixPostfixSuffixNode
        {
            Arguments = BindingFragments.Arguments(BindingFragments.Expression(BindingFragments.Identifier("text"))),
        };
    }
}