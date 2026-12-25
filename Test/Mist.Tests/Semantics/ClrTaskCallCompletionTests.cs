using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ClrTaskCallCompletionTests
{
    private readonly BindingFragments f = new();
    private readonly IMistType voidType;

    public ClrTaskCallCompletionTests()
    {
        voidType = f.Built.Type("Void");
    }

    [Theory]
    [InlineData("Task", "method")]
    [InlineData("Task", "delegate")]
    [InlineData("ValueTask", "method")]
    [InlineData("ValueTask", "delegate")]
    public void ASyncCallTypedAsTheTaskAliasIsDroppedOnceAndYieldsVoid(string name, string callable)
    {
        var (projected, drop) = Projected(name);

        var completed = Assert.IsType<InvocationExpression>(Call(callable, projected));

        Assert.Same(drop, completed.Method);
        Assert.True(completed.IsImplicit);
        Assert.Same(voidType, completed.Type);
        var started = Assert.IsType<InvocationExpression>(TaskResult.Dropped(completed));
        Assert.Same(projected, started.Type);
        Assert.Null(TaskResult.Dropped(started));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("method", "async-context")]
    [InlineData("method", "wants-alias")]
    [InlineData("method", "wants-construction")]
    [InlineData("delegate", "async-context")]
    [InlineData("delegate", "wants-alias")]
    [InlineData("delegate", "wants-construction")]
    public void AnAsyncContextOrAPositionWantingTheTaskKeepsIt(string callable, string position)
    {
        var (projected, _) = Projected("Task");
        f.Binding.IsAsyncContext = position == "async-context";
        f.Binding.TargetType = position switch
        {
            "wants-alias" => projected,
            "wants-construction" => projected.AliasedType,
            _ => null,
        };

        var started = Assert.IsType<InvocationExpression>(Call(callable, projected));

        Assert.Same(projected, started.Type);
        Assert.Null(TaskResult.Dropped(started));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("method")]
    [InlineData("delegate")]
    public void AConditionalCallTypedAsTheTaskAliasIsDroppedWhenPresent(string callable)
    {
        var (projected, drop) = Projected("Task");

        var completed = Assert.IsType<InvocationExpression>(Call(callable, projected, isConditional: true));

        Assert.Same(drop, completed.Method);
        Assert.True(Assert.IsType<MemberAccessExpression>(completed.Receiver).IsConditional);
        var started = Assert.IsType<InvocationExpression>(TaskResult.Dropped(completed));
        Assert.Same(projected, OptionalUnion.InnerType(started.Type));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private (TypeAlias Alias, Method Drop) Projected(string name)
    {
        var task = f.Built.Type($"{name}<>");
        var result = new TypeParameter("T", 0, task.Scope, task);
        task.TypeParametersList.Add(result);
        var drop = new Method("Drop", result, [], DeclarationFragments.Public with { IsIntrinsic = true }) { DeclaringType = task, Scope = task.Scope };
        task.MethodsList.Add(drop);
        var alias = new TypeAlias(name, "Standard", new Scope(null), null, DeclarationFragments.At<TypeAliasDeclarationNode>())
        {
            AliasedType = f.Built.Interner.GetOrCreateConstructedType(task, [voidType]),
        };
        return (alias, drop);
    }

    private Expression Call(string callable, IMistType returned, bool isConditional = false)
    {
        var source = HandBuiltModel.Class("Source");
        if(callable == "method")
        {
            _ = BindingFragments.Member(source, "Start", returned);
        }
        else
        {
            var definition = HandBuiltModel.Class("Starter", new ClassType("MulticastDelegate", "System", null, null, null));
            _ = BindingFragments.Member(definition, "Invoke", returned);
            source.FieldsList.Add(new Field("Start", definition, OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = source });
        }

        if(isConditional)
        {
            _ = f.Local("source", f.Built.Interner.GetOrCreateUnionType([source, voidType]));
            var optional = BindingFragments.At<OptionalMethodCallSuffixPostfixSuffixNode>();
            optional.Name = BindingFragments.Token("Start");
            return f.Bind(BindingFragments.Identifier("source"), optional);
        }

        _ = f.Local("source", source);
        var call = BindingFragments.At<MethodCallSuffixPostfixSuffixNode>();
        call.Name = BindingFragments.Token("Start");
        return f.Bind(BindingFragments.Identifier("source"), call);
    }
}