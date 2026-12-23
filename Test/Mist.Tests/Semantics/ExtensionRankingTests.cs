using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ExtensionRankingTests
{
    private readonly ExtensionFragments f = new();

    [Theory]
    [InlineData("T", "T", false)]
    [InlineData("T", "U", false)]
    [InlineData("T", "U", true)]
    public void ADerivedGenericReceiverWinsWhateverItsParameterIsCalled(string boxed, string crated, bool derivedFirst)
    {
        var blocks = Declare(derivedFirst, () => f.Open(crated, f.Crate, "crate"), () => f.Open(boxed, f.Box, "box"));

        AssertChosen(blocks[0], f.Of(f.Crate, f.Int));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AClosedReceiverWinsOverTheOpenOneItInstantiates(bool closedFirst)
    {
        var blocks = Declare(closedFirst, () => f.Block("", f.Of(f.Box, f.Int), "int"), () => f.Open("T", f.Box, "open"));

        AssertChosen(blocks[0], f.Of(f.Box, f.Int));
    }

    [Fact]
    public void ARepeatedParameterWinsOverTwoFreeOnes()
    {
        var duo = HandBuiltModel.Class("Duo<,>");
        var (a, b, t) = (Free("A", 0), Free("B", 1), Free("T", 0));
        IMistType pair(IMistType first, IMistType second)
        {
            return f.Binding.Built.Interner.GetOrCreateConstructedType(duo, [first, second]);
        }

        duo.TypeParametersList.AddRange([Free("X", 0), Free("Y", 1)]);
        _ = Named(f.Block("", pair(a, b), "free", a, b));
        var repeated = Named(f.Block("", pair(t, t), "repeated", t));

        AssertChosen(repeated, pair(f.Int, f.Int));
    }

    [Fact]
    public void ABlockWhoseConstraintTheReceiverBreaksBeatsNothing()
    {
        var box = Named(f.Open("T", f.Box, "box"));
        _ = Named(f.Open("U", f.Crate, "crate", new TypeConstraint(HandBuiltModel.Class("Other"))));

        AssertChosen(box, f.Of(f.Crate, f.Int));
    }

    [Theory]
    [InlineData("Int32", "box")]
    [InlineData("String", "crate")]
    public void ALessSpecificOverloadStillAnswersArgumentsTheOtherCannotTake(string argument, string expected)
    {
        _ = f.Method(f.Open("T", f.Box, "box"), "Put", f.Int);
        _ = f.Method(f.Open("U", f.Crate, "crate"), "Put", f.Text);

        Assert.Equal(expected, Called("Put", f.Of(f.Crate, f.Int), f.Binding.Built.Type(argument)));
    }

    [Fact]
    public void TheMoreSpecificReceiverWinsOverACloserArgument()
    {
        _ = f.Method(f.Open("T", f.Box, "box"), "Put", f.Int);
        _ = f.Method(f.Open("U", f.Crate, "crate"), "Put", f.Binding.Built.Type("Int64"));

        Assert.Equal("crate", Called("Put", f.Of(f.Crate, f.Int), f.Int));
    }

    [Theory]
    [InlineData("int[2]", "int[]", "int[]")]
    [InlineData("int[2]", "int[]", "int[]", "unknown")]
    [InlineData("int[2]", "int[]", "unknown", "int[]")]
    [InlineData("int[2]", "int[2]", "int[]", "int[2]")]
    [InlineData("int[2]", "int[2]", "int[2]", "int[]")]
    [InlineData("int[3]", "int[]", "int[2]", "int[]")]
    [InlineData("int[2]", "T[]", "T[]")]
    [InlineData("int[2]", "int[2]", "T[]", "int[2]")]
    [InlineData("int[2]", "int[]?", "int[]?")]
    [InlineData("int[2]?", "int[]?", "int[]?")]
    public void AnArrayReachesABlockThatLeavesItsLengthOpen_AndTheMoreSpecificBlockWins(string receiver, string chosen, params string[] declared)
    {
        var item = Free("T", 0);
        RegisterArray();
        var blocks = declared.ToDictionary(written => written, written => Named(f.Block("", type(written), written, written == "T[]" ? [item] : [])));

        AssertChosen(blocks[chosen], type(receiver));

        IMistType type(string written)
        {
            return written switch
            {
                "unknown" => UnknownType.Instance,
                "T[]" => f.Binding.Builder.Resolver.ConstructArray(item, null),
                "int[]" => f.Binding.Builder.Resolver.ConstructArray(f.Int, null),
                [.. var present, '?'] => f.Binding.Built.Interner.GetOrCreateUnionType([type(present), f.Binding.Built.Type("Void")]),
                _ => f.Binding.Builder.Resolver.ConstructArray(f.Int, written[4] - '0'),
            };
        }
    }

    [Fact]
    public void AnArrayDoesNotReachABlockOfAnotherLengthOrElement()
    {
        RegisterArray();
        var resolver = f.Binding.Builder.Resolver;
        _ = Named(f.Block("", resolver.ConstructArray(f.Int, 3), "three"));
        _ = Named(f.Block("", resolver.ConstructArray(f.Text, null), "text"));
        _ = Named(f.Block("", resolver.ConstructArray(resolver.ConstructArray(f.Int, null), null), "rows"));

        Assert.All([resolver.ConstructArray(f.Int, 2), resolver.ConstructArray(resolver.ConstructArray(f.Int, 2), 2)], receiver => Assert.IsType<NotFoundResult>(
            ExtensionLookup.Find(receiver, "Kind", MemberVisibility.InstanceOnly, f.Binding.Scope, allowProperties: true, f.Binding.Built.Model)));
    }

    private void RegisterArray()
    {
        var array = f.Binding.Built.Type("Array<,>");
        array.TypeParametersList.AddRange([Free("Element", 0), new TypeParameter("Length", 1, array.Scope, array) { IsDependent = true, Domain = f.Binding.Built.Type("Int32") }]);
        f.Binding.Register(array);
    }

    private static TypeParameter Free(string name, int ordinal)
    {
        return new TypeParameter(name, ordinal, new Scope(null), null);
    }

    private ExtensionBlock[] Declare(bool expectedFirst, Func<ExtensionBlock> expected, Func<ExtensionBlock> other)
    {
        if(expectedFirst)
        {
            return [Named(expected()), Named(other())];
        }

        var earlier = Named(other());
        return [Named(expected()), earlier];
    }

    private ExtensionBlock Named(ExtensionBlock block)
    {
        _ = f.Method(block, "Kind");
        return block;
    }

    private void AssertChosen(ExtensionBlock expected, IMistType receiver)
    {
        Assert.Equal(expected.CarrierName, Called("Kind", receiver));
        Assert.Equal(expected.CarrierName, Assert.IsType<ExtensionPropertyAccessExpression>(
            f.Binding.Bind(BindingFragments.Identifier("receiver"), new MemberAccessSuffixPostfixSuffixNode { Name = BindingFragments.Token("Tag") })).CarrierName);

        var methods = Assert.IsType<MethodGroupResult>(ExtensionLookup.Find(
            receiver, "Kind", MemberVisibility.InstanceOnly, f.Binding.Scope, allowProperties: true, f.Binding.Built.Model)).Methods;
        var group = new MethodGroupExpression(HandBuiltModel.Node(), HandBuiltModel.Literal(receiver), "Kind", methods, receiver as ConstructedType);
        var target = f.Binding.Built.Interner.GetOrCreateFunctionType([], f.Text);
        Assert.Equal(expected.CarrierName, Assert.IsType<FunctionReferenceExpression>(
            MethodGroupConversion.Convert(group, target, f.Binding.Built.Interner)).Method.DeclaringBlock!.CarrierName);
    }

    private string Called(string name, IMistType receiver, params IMistType[] arguments)
    {
        _ = f.Binding.Local("receiver", receiver);
        var values = arguments.Select((type, i) =>
        {
            _ = f.Binding.Local($"argument{i}", type);
            return BindingFragments.Expression(BindingFragments.Identifier($"argument{i}"));
        }).ToArray();

        var call = Assert.IsType<InvocationExpression>(f.Binding.Bind(BindingFragments.Identifier("receiver"), new MethodCallSuffixPostfixSuffixNode
        {
            Name = BindingFragments.Token(name),
            Arguments = BindingFragments.Arguments(values),
        }));
        return call.Method!.DeclaringBlock!.CarrierName;
    }
}