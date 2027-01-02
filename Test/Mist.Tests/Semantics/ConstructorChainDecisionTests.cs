using System.Reflection;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "1")]
public sealed class ConstructorChainDecisionTests
{
    private readonly ClassType first = HandBuiltModel.Class("First");
    private readonly ClassType second = HandBuiltModel.Class("Second");
    private readonly ClassType clock = HandBuiltModel.Class("Clock");

    [Fact]
    public void TheSelectedAssemblySuppliesTheBodyBindersRouting()
    {
        var target = typeof(ConstructorChainDecisionTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramModelTarget").Value;

        Assert.All(
            [typeof(ConstructorChainBinding), typeof(IChainSteps), typeof(ChainResult)],
            type => Assert.Equal(target, type.Assembly.GetName().Name));
        Assert.Contains(
            typeof(ConstructorChains).GetNestedTypes(BindingFlags.NonPublic), type => type.GetInterfaces().Contains(typeof(IChainSteps)));
    }

    [Fact]
    public void OnlyABaseChainLeavesTheDeclaringType()
    {
        var closed = new ConstructedType(first, [second]);
        var derived = HandBuiltModel.Class("Derived", closed);

        Assert.Same(closed, ConstructorChainBinding.Target(Chain(ConstructorChainKind.Base), derived));
        Assert.Same(derived, ConstructorChainBinding.Target(Chain(ConstructorChainKind.This), derived));
        Assert.Null(ConstructorChainBinding.Target(Chain(ConstructorChainKind.Base), first));
        Assert.Null(ConstructorChainBinding.Target(Chain(ConstructorChainKind.Base), closed));
        Assert.Null(ConstructorChainBinding.Target(Chain(ConstructorChainKind.This), null));
    }

    [Fact]
    public void AMissingTargetStillBindsTheWrittenArguments()
    {
        var steps = new Recorder(null, false);
        var chain = Chain(ConstructorChainKind.Base);

        var result = ConstructorChainBinding.Bind(chain, first, steps);

        Assert.Equal(["untyped"], steps.Log);
        Assert.Same(chain.Arguments, steps.Written);
        Assert.Null(result.Selected);
        Assert.Null(result.ParameterTypes);
        Assert.Null(result.ContextTypes);
    }

    [Theory]
    [InlineData(false, new[] { "convert", "own" })]
    [InlineData(true, new[] { "failure" })]
    public void ASelectionClosesItsParametersThenSettlesThenClosesItsContexts(bool fails, string[] settlement)
    {
        var selected = new Constructor("First", first, [new Parameter("a", first), new Parameter("b", second)], DeclarationFragments.Public);
        selected.ContextBindingsList.Add(new ContextBinding(clock, "clock"));
        var steps = new Recorder(selected, fails);
        var chain = Chain(ConstructorChainKind.This);

        var result = ConstructorChainBinding.Bind(chain, first, steps);

        Assert.Equal(["select First", "close First", "close Second", .. settlement, "close Clock"], steps.Log);
        Assert.Same(chain.Arguments, steps.Written);
        Assert.Same(selected, result.Selected);
        Assert.Equal<IMistType>([steps.Closed[0], steps.Closed[1]], result.ParameterTypes!);
        Assert.Equal<IMistType>([steps.Closed[2]], result.ContextTypes!);
    }

    [Fact]
    public void ATargetWithoutASelectionHasNoParameterTypesAndNoContexts()
    {
        var steps = new Recorder(null, false);

        var result = ConstructorChainBinding.Bind(Chain(ConstructorChainKind.This), first, steps);

        Assert.Equal(["select First", "convert", "own"], steps.Log);
        Assert.Null(result.Selected);
        Assert.Null(result.ParameterTypes);
        Assert.Empty(result.ContextTypes!);
    }

    private static WrittenChain Chain(ConstructorChainKind kind)
    {
        return new WrittenChain(kind, null, new ArgumentListNode());
    }

    private sealed class Recorder(IConstructor? selected, bool fails) : IChainSteps
    {
        public List<string> Log { get; } = [];

        public List<IMistType> Closed { get; } = [];

        public ArgumentListNode? Written { get; private set; }

        public IConstructor? Selected => selected;

        public bool HasFailure => fails;

        public void BindUntyped(ArgumentListNode? arguments)
        {
            Written = arguments;
            Log.Add("untyped");
        }

        public void Select(IMistType target, ArgumentListNode? arguments)
        {
            Written = arguments;
            Log.Add($"select {target.Name}");
        }

        public IMistType Close(IMistType type)
        {
            Log.Add($"close {type.Name}");
            Closed.Add(HandBuiltModel.Class("Closed"));
            return Closed[^1];
        }

        public void KeepFailure()
        {
            Log.Add("failure");
        }

        public void Convert()
        {
            Log.Add("convert");
        }

        public void SettleOwnership()
        {
            Log.Add("own");
        }
    }
}