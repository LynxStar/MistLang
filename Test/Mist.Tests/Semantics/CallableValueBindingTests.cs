using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class CallableValueBindingTests
{
    private readonly BindingFragments f = new();

    private ClassType Integer => f.Built.Type("Int32");

    private FunctionType IntToInt => f.Built.Interner.GetOrCreateFunctionType([Integer], Integer);

    [Theory]
    [InlineData("alias", true)]
    [InlineData("optional alias", true)]
    [InlineData("newtype", true)]
    [InlineData("refinement", true)]
    [InlineData("optional newtype", true)]
    [InlineData("optional", false)]
    [InlineData("newtype of a number", false)]
    [InlineData("union", false)]
    public void AWrappedFunctionIsLeftOpenAndAnythingElseWrappedIsRefused(string wrapping, bool isCallable)
    {
        var type = Wrapped(wrapping);
        _ = f.Local("value", type);
        _ = f.Local("one", Integer);

        var bound = f.BindPostfix("value(one)", f.Binding);

        if(isCallable)
        {
            var call = Assert.IsType<InvocationExpression>(bound);
            Assert.Same(type, call.Type);
            Assert.Null(call.ParameterTypes);
            Assert.Empty(f.Diagnostics.ToImmutableArray());
        }
        else
        {
            Assert.Equal(2, Assert.IsType<ErrorExpression>(bound).Children.Count);
            Assert.Equal("MIST0363", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
        }
    }

    [Theory]
    [InlineData(true, "MIST0362")]
    [InlineData(false, "MIST0363")]
    public void ARefusalOnAReceiverAwaitingAnalysisIsDeferredWithEveryChild(bool isFunction, string number)
    {
        var pending = new MemberAccessExpression(
            HandBuiltModel.Node(), HandBuiltModel.Literal(Integer), "Missing", ErrorType.Instance, isConditional: true);
        var receiver = new MemberAccessExpression(HandBuiltModel.Node(), pending, "Value", isFunction ? IntToInt : Integer);
        var node = Arguments("(1, 2)");

        var error = Assert.IsType<ErrorExpression>(Invoke(node, receiver));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(number, error.DeferredDiagnostic?.Number.Value);
        Assert.Same(node, error.Node);
        Assert.Equal(3, error.Children.Count);
        Assert.Same(receiver, error.Children[0]);
        Assert.Same(receiver, Assert.Single(error.FallbackInputs));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ACallKeepsItsCapturesWhetherOrNotItHasAShape(bool hasShape)
    {
        var receiver = f.Local("value", hasShape ? IntToInt : Wrapped("newtype"));
        SlotCapture[] captures = [new SlotCapture("n", Integer, Integer, HandBuiltModel.Literal(Integer), position: 0)];

        var call = Assert.IsType<InvocationExpression>(Invoke(Arguments("(1)"), receiver, captures));

        Assert.Same(captures, call.Captures);
    }

    [Fact]
    public void AFunctionCallKeepsItsWrittenReferencesAndEmptySpreads()
    {
        _ = f.Local("value", IntToInt);
        _ = f.Local("none", f.Built.Interner.GetOrCreateFunctionType([], new TupleType([])));
        _ = f.Local("one", Integer);

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix("value(none()..., ref one)", f.Binding));

        Assert.Equal([true], call.WrittenRef);
        Assert.Equal(0, Assert.Single(call.EmptySpreads).Before);
        Assert.Same(Integer, Assert.Single(call.ParameterTypes!));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AConditionalCallIsSeenToYieldATaskBeforeItsResultIsLifted(bool isAsync)
    {
        var task = new ClassType("Task<>", "Standard", new Scope(null), null, null);
        var item = new TypeParameter("T", 0, task.Scope, task);
        task.TypeParametersList.Add(item);
        task.MethodsList.Add(new Method("Drop", item, [], DeclarationFragments.Public with { IsIntrinsic = true })
        {
            DeclaringType = task,
            Scope = task.Scope,
        });
        var holder = HandBuiltModel.Class("Holder");
        var pending = f.Built.Interner.GetOrCreateConstructedType(task, [Integer]);
        holder.FieldsList.Add(new Field(
            "Start", f.Built.Interner.GetOrCreateFunctionType([], pending), OwnershipKind.Unrestricted, DeclarationFragments.Public)
        {
            DeclaringType = holder,
        });
        _ = f.Local("maybe", Optional(holder));
        var context = new BindingContext(f.Scope, null) { IsAsyncContext = isAsync };

        var bound = Assert.IsType<InvocationExpression>(f.BindPostfix("maybe?.Start()", context));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Equal(!isAsync, bound.IsImplicit);
        var call = isAsync ? bound : Assert.IsType<InvocationExpression>(Assert.IsType<MemberAccessExpression>(bound.Receiver).Receiver);
        Assert.Same(Optional(pending), call.Type);
        Assert.Same(Optional(isAsync ? pending : Integer), bound.Type);
    }

    [Fact]
    public void AStaticMemberIsAnsweredOnlyByAStaticExtension()
    {
        var holder = HandBuiltModel.Class("Holder");
        holder.FieldsList.Add(new Field("Shared", Integer, OwnershipKind.Unrestricted, DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = holder,
        });
        f.Register(holder);
        var isStatic = Extension("First", holder, isStatic: true);
        _ = Extension("Second", holder, isStatic: false);

        var call = Assert.IsType<InvocationExpression>(f.BindPostfix("Holder.Shared()", f.Binding));

        Assert.Same(isStatic, call.Method);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private Method Extension(string namespaceName, ClassType receiver, bool isStatic)
    {
        var block = new ExtensionBlock("self", namespaceName, new ExtensionScope(null), null) { ResolvedReceiverType = receiver };
        var method = new Method("Shared", Integer, [], DeclarationFragments.Public with { IsStatic = isStatic }) { Scope = new MethodScope(block.Scope) };
        block.MethodsList.Add(method);
        f.Built.Model.GetOrAddNamespace(namespaceName).Extensions[receiver] = [block];
        f.Types.DeclareImport(namespaceName);
        return method;
    }

    private IMistType Wrapped(string wrapping)
    {
        return wrapping switch
        {
            "alias" => Alias(),
            "optional alias" => Optional(Alias()),
            "newtype" => HandBuiltModel.Newtype("Handler", IntToInt),
            "refinement" => HandBuiltModel.Refined(IntToInt, "Checked"),
            "optional newtype" => Optional(HandBuiltModel.Newtype("Handler", IntToInt)),
            "optional" => Optional(Integer),
            "newtype of a number" => HandBuiltModel.Newtype("Age", Integer),
            _ => f.Built.Interner.GetOrCreateUnionType([IntToInt, Integer]),
        };
    }

    private ConstructedType Alias()
    {
        var alias = new TypeAlias("Callback", "Probe", new Scope(null), null, new TypeAliasDeclarationNode());
        var item = new TypeParameter("T", 0, alias.Scope, alias);
        alias.TypeParametersList.Add(item);
        alias.AliasedType = f.Built.Interner.GetOrCreateFunctionType([item], item);
        return f.Built.Interner.GetOrCreateConstructedType(alias, [Integer]);
    }

    private IMistType Optional(IMistType type)
    {
        return f.Built.Interner.GetOrCreateUnionType([type, f.Built.Type("Void")]);
    }

    private Expression Invoke(InvocationSuffixPostfixSuffixNode node, Expression receiver, IReadOnlyList<SlotCapture>? captures = null)
    {
        return PostfixBinder.BindInvocation(node, receiver, node.Arguments, typeArguments: null, f.Binding, f.Builder, captures: captures);
    }

    private static InvocationSuffixPostfixSuffixNode Arguments(string text)
    {
        return Assert.IsType<InvocationSuffixPostfixSuffixNode>(Assert.Single(ParsedSyntax.Postfix($"value{text}").Suffix));
    }
}