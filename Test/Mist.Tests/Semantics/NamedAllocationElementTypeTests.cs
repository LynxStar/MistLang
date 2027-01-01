using Mist.Generated;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class NamedAllocationElementTypeTests
{
    [Theory]
    [InlineData("new")]
    [InlineData("stackalloc")]
    public void AComputedSizeRemainsAnInvocationAndClosesTheLength(string allocationKind)
    {
        var fragments = new AllocationBindingFragments();
        var binding = fragments.Binding;
        var pair = new StructType("Pair<>", "Ns", binding.Types, null, null);
        _ = CallFragments.Parameter(pair, "T");
        _ = binding.Built.Model.RegisterType(pair);
        var shadow = HandBuiltModel.Struct("Pair<>");
        _ = CallFragments.Parameter(shadow, "T");
        binding.Register(shadow);

        var syntax = ParsedSyntax.Parse("type PairAlias<T> = Ns.Pair<T>;", MistParser.WithPositions.ParseTypeAliasDeclaration);
        var alias = new TypeAlias("PairAlias<>", "Probe", binding.Types, null, syntax);
        var parameter = new TypeParameter("T", 0, alias.Scope, alias);
        alias.TypeParametersList.Add(parameter);
        alias.AliasedType = binding.Built.Interner.GetOrCreateConstructedType(pair, [parameter]);
        binding.Register(alias);

        var local = Assert.IsType<LocalDeclarationStatement>(binding.BindStatement($"var actual = {allocationKind} PairAlias<int>[Size()];"));
        Assert.Empty(binding.Errors());
        var allocation = Assert.IsAssignableFrom<Expression>(local.Initializer);
        var size = allocation switch
        {
            ArrayCreationExpression array => array.Size,
            StackallocExpression stack => stack.Size,
            _ => throw new InvalidOperationException($"Unexpected allocation kind {allocation.GetType().Name}."),
        };

        var invocation = Assert.IsType<InvocationExpression>(size);
        Assert.Same(fragments.Size, invocation.Method);
        Assert.Empty(invocation.Arguments);
        Assert.Same(fragments.Integer, invocation.Type);
        var result = Assert.IsType<ConstructedType>(allocation.Type);
        var element = Assert.IsType<ConstructedType>(result.TypeArguments[0]);
        Assert.Same(pair, element.Definition);
        Assert.Same(fragments.Integer, Assert.Single(element.TypeArguments));
        var length = Assert.IsType<CapturedValue>(result.TypeArguments[1]);
        Assert.Same(fragments.Integer, length.Domain);
        Assert.Same(size, length.Capture.Initializer);
    }
}