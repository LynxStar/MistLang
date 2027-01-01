using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ExtensionLessSpecificOverloadTests
{
    private readonly ExtensionFragments extensions = new();

    public ExtensionLessSpecificOverloadTests()
    {
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        var puppy = HandBuiltModel.Class("Puppy", dog);
        var animalBlock = extensions.Block("", animal, "AnimalExtensions");
        var dogBlock = extensions.Block("", dog, "DogExtensions");
        var puppyBlock = extensions.Block("", puppy, "PuppyExtensions");
        var built = extensions.Binding.Built;
        var interner = built.Interner;
        var integer = extensions.Int;
        var text = extensions.Text;
        var intToInt = interner.GetOrCreateFunctionType([integer], integer);

        _ = extensions.Method(animalBlock, "Put", integer);
        _ = extensions.Method(animalBlock, "Put", integer, integer);
        _ = extensions.Method(animalBlock, "Same", integer);
        _ = extensions.Method(animalBlock, "Map", intToInt);
        _ = extensions.Method(animalBlock, "Twice", intToInt);
        _ = extensions.Method(animalBlock, "Wide", built.Type("Int64"));
        _ = ExtensionFragments.DeclareMethod(animalBlock, "Lend", text, CallFragments.Ref("n", integer));

        _ = extensions.Method(dogBlock, "Put", text);
        _ = extensions.Method(dogBlock, "Same", integer);
        _ = extensions.Method(dogBlock, "Map", interner.GetOrCreateFunctionType([integer], text));
        _ = extensions.Method(dogBlock, "Twice", interner.GetOrCreateFunctionType([text], text));
        _ = extensions.Method(dogBlock, "Wide", built.Type("Double"));
        _ = extensions.Method(dogBlock, "Lend", integer);

        _ = extensions.Method(puppyBlock, "Put", built.Type("Boolean"));
        _ = extensions.Method(extensions.Open("T", extensions.Box, "BoxExtensions"), "Put", integer);
        _ = extensions.Method(extensions.Open("T", extensions.Crate, "CrateExtensions"), "Put", text);

        _ = extensions.Binding.Local("dog", dog);
        _ = extensions.Binding.Local("puppy", puppy);
        _ = extensions.Binding.Local("crate", extensions.Of(extensions.Crate, integer));
        _ = extensions.Binding.Local("n", integer);
    }

    [Theory]
    [InlineData("crate.Put(3)", "Box")]
    [InlineData("crate.Put(\"s\")", "Crate")]
    [InlineData("dog.Put(3)", "Animal")]
    [InlineData("dog.Put(3, 4)", "Animal")]
    [InlineData("dog.Put(\"s\")", "Dog")]
    [InlineData("puppy.Put(3)", "Animal")]
    [InlineData("puppy.Put(\"s\")", "Dog")]
    [InlineData("puppy.Put(true)", "Puppy")]
    [InlineData("dog.Same(3)", "Dog")]
    [InlineData("dog.Wide(3)", "Dog")]
    [InlineData("dog.Map(x => x)", "Animal")]
    [InlineData("dog.Map(x => \"s\")", "Dog")]
    [InlineData("dog.Twice(x => 2 * x)", "Animal")]
    [InlineData("dog.Twice(x => { return 2 * x; })", "Animal")]
    [InlineData("dog.Twice(x => x)", "Dog")]
    [InlineData("dog.Lend(ref n)", "Animal")]
    [InlineData("dog.Lend(n)", "Dog")]
    public void ALessSpecificBlockAnswersOnlyWhatNoMoreSpecificOneTakes(string call, string receiver)
    {
        var invocation = Assert.IsType<InvocationExpression>(extensions.Binding.BindPostfix(call));

        Assert.StartsWith(receiver, invocation.Method!.ReceiverBlock!.ResolvedReceiverType!.Name, StringComparison.Ordinal);
    }

    [Fact]
    public void AMethodGroupReachesTheLessSpecificBlockItsFunctionTypeNames()
    {
        var reference = Assert.IsType<LocalDeclarationStatement>(extensions.Binding.BindStatement("func<int, string> chosen = dog.Put;"))
            .Initializer;
        var function = Assert.IsType<FunctionReferenceExpression>(reference);

        Assert.Equal("Animal", function.Method.ReceiverBlock!.ResolvedReceiverType!.Name);
    }

    [Fact]
    public void ACallNoBlockAnswersKeepsTheMostSpecificBlock()
    {
        var invocation = Assert.IsType<InvocationExpression>(extensions.Binding.BindPostfix("dog.Put(true)"));

        Assert.Equal("Dog", invocation.Method!.ReceiverBlock!.ResolvedReceiverType!.Name);
    }
}