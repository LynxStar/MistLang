using Mist.Generated;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;
using static Mist.Tests.Helpers.HandBuiltModel;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class ConditionalCallBindingTests
{
    private readonly BindingFragments f = new();
    private readonly ClassType box = Class("Box");
    private readonly IMistType integer;
    private readonly IMistType task;

    public ConditionalCallBindingTests()
    {
        integer = f.Built.Type("Int32");
        var definition = f.Built.Type("Task<>");
        var parameter = new TypeParameter("T", 0, definition.Scope, definition);
        definition.TypeParametersList.Add(parameter);
        definition.MethodsList.Add(new Method("Drop", parameter, [], new MemberModifiers { IsIntrinsic = true, Accessibility = Accessibility.Public }) { DeclaringType = definition });
        f.Register(definition);
        task = f.Built.Interner.GetOrCreateConstructedType(definition, [integer]);
        _ = BindingFragments.Member(box, "Later", task);
        foreach(var (name, returned) in new[] { ("Count", integer), ("Start", task) })
        {
            box.FieldsList.Add(new Field(name, new FunctionType([], returned), OwnershipKind.Unrestricted, DeclarationFragments.Public) { DeclaringType = box });
        }

        _ = f.Local("maybe", Optional(box));
    }

    [Fact]
    public void ASyncContext_AwaitsATaskCalledThroughAConditionalAccess()
    {
        var bound = Call("Later");

        Assert.Same(Optional(integer), bound.Type);
        var dropped = Assert.IsType<InvocationExpression>(TaskResult.Dropped(bound));
        Assert.Same(Optional(task), dropped.Type);
        Assert.True(Assert.IsType<MemberAccessExpression>(Assert.IsType<InvocationExpression>(bound).Receiver).IsConditional);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnAsyncContextOrAPositionWantingTheTask_KeepsTheConditionalTask(bool asyncContext)
    {
        f.Binding.IsAsyncContext = asyncContext;
        f.Binding.TargetType = asyncContext ? null : Optional(task);

        var bound = Call("Later");

        Assert.Same(Optional(task), bound.Type);
        Assert.Null(TaskResult.Dropped(bound));
    }

    [Fact]
    public void AWrittenDropOfAConditionalTask_ReplacesTheInsertedOne()
    {
        var bound = f.Bind(BindingFragments.Identifier("maybe"), Suffix("Later"), Suffix("Drop"));

        Assert.Same(Optional(integer), bound.Type);
        Assert.Same(Optional(task), TaskResult.Dropped(bound)?.Type);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("Count", false)]
    [InlineData("Start", true)]
    public void AFunctionFieldCalledThroughAConditionalAccess_YieldsItsOptionalResult(string field, bool awaited)
    {
        var bound = Call(field);

        Assert.Same(Optional(integer), bound.Type);
        Assert.Equal(awaited, TaskResult.Dropped(bound) is not null);
        var call = Assert.IsType<InvocationExpression>(TaskResult.Dropped(bound) ?? bound);
        Assert.Null(call.Method);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private Expression Call(string name)
    {
        return f.Bind(BindingFragments.Identifier("maybe"), Suffix(name));
    }

    private static OptionalMethodCallSuffixPostfixSuffixNode Suffix(string name)
    {
        var suffix = BindingFragments.At<OptionalMethodCallSuffixPostfixSuffixNode>();
        suffix.Name = BindingFragments.Token(name);
        return suffix;
    }

    private IMistType Optional(IMistType type)
    {
        return f.Built.Interner.GetOrCreateUnionType([type, f.Built.Type("Void")]);
    }
}