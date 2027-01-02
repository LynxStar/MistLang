using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TypeAliasResolutionTests
{
    [Fact]
    public void AnAliasTypedLocal_IsTheUnderlyingTypeItself()
    {
        var f = new TypeResolutionFragments();
        _ = f.RegisterAlias("UserId", "public type UserId = int;");
        _ = f.ResolveAliasesOnDemand();

        Assert.Same(f.Binding.Built.Type("Int32"), f.Resolve("UserId"));
        Assert.Equal("Standard.Int32", f.Resolve("UserId").FullyQualifiedName);
    }

    [Fact]
    public void AnAliasArgument_SelectsTheUnderlyingOverload()
    {
        var f = new TypeResolutionFragments();
        var integer = f.Binding.Built.Type("Int32");
        var text = f.Binding.Built.Type("String");
        var userId = f.RegisterAlias("UserId", "public type UserId = int;");
        userId.AliasedType = integer;
        _ = f.Declare("UserId id = 42;");
        var sink = HandBuiltModel.Class("Sink");
        f.Binding.Register(sink);
        var expected = AddOverload(sink, "Take", integer, integer);
        _ = AddOverload(sink, "Take", integer, text);

        var call = Assert.IsType<InvocationExpression>(f.Declare("var chosen = Sink.Take(id);").Initializer);

        Assert.Same(expected, call.Method);
    }

    [Fact]
    public void AnAliasChain_BottomsOutRegardlessOfDeclarationOrder()
    {
        var f = new TypeResolutionFragments();
        var chained = f.RegisterAlias("Chained", "public type Chained = Middle;");
        var middle = f.RegisterAlias("Middle", "public type Middle = int;");

        f.ResolveAliasesOnDemand().Build(chained);

        Assert.Same(f.Binding.Built.Type("Int32"), chained.AliasedType);
        Assert.Same(chained.AliasedType, middle.AliasedType);
    }

    [Fact]
    public void AnAliasCycle_ReportsExactlyOnce()
    {
        var f = new TypeResolutionFragments();
        var cycle = f.RegisterAlias("CycleA", "type CycleA = CycleB;");
        _ = f.RegisterAlias("CycleB", "type CycleB = CycleA;");

        f.ResolveAliasesOnDemand().Build(cycle);

        var error = Assert.Single(f.Binding.Diagnostics.ToImmutableArray(), d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("MIST0300", error.Number.Value);
    }

    [Fact]
    public void ASelfCycle_ReportsExactlyOnce()
    {
        var f = new TypeResolutionFragments();
        var cycle = f.RegisterAlias("SelfLoop", "type SelfLoop = SelfLoop;");

        f.ResolveAliasesOnDemand().Build(cycle);

        var error = Assert.Single(f.Binding.Diagnostics.ToImmutableArray(), d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("MIST0300", error.Number.Value);
    }

    [Theory]
    [InlineData("type Loop = GenericBox<Loop>;")]
    [InlineData("type Loop = Loop | int;")]
    [InlineData("type Loop = Loop > 1;")]
    [InlineData("type Loop = GenericBox<Inner>;")]
    public void ACyclicAliasIsTheErrorTypeAndIsReportedAtItsDeclaration(string declaration)
    {
        var f = new TypeResolutionFragments();
        _ = Box(f);
        var loop = f.RegisterAlias("Loop", declaration);
        var inner = f.RegisterAlias("Inner", "type Inner = Loop;");

        f.ResolveAliasesOnDemand().Build(loop);

        var error = Assert.Single(f.Binding.Diagnostics.ToImmutableArray());
        Assert.Equal("MIST0300", error.Number.Value);
        Assert.Equal(new SlotValue[] { new NameValue("Loop") }, error.Arguments);
        Assert.Equal(DiagnosticHelper.ResolveLocation(loop.DeclarationNode).Location, error.Location);
        Assert.Same(ErrorType.Instance, loop.AliasedType);
        Assert.True(loop.IsFailed);
        Assert.Equal(declaration.Contains("Inner"), inner.IsFailed);
    }

    [Theory]
    [InlineData("type Broken = Missing;")]
    [InlineData("type Broken = int | Missing;")]
    public void AnUnresolvedTargetFailsTheAliasAndEveryAliasOfIt(string declaration)
    {
        var f = new TypeResolutionFragments();
        var outer = f.RegisterAlias("Outer", "type Outer = Broken;");
        var broken = f.RegisterAlias("Broken", declaration);

        f.ResolveAliasesOnDemand().Build(outer);

        _ = Assert.Single(f.Binding.Diagnostics.ToImmutableArray());
        Assert.True(broken.IsFailed);
        Assert.True(outer.IsFailed);
    }

    [Fact]
    public void AnAliasWhoseResolutionThrewIsNotACycleWhenBuiltAgain()
    {
        var f = new TypeResolutionFragments();
        var outer = f.RegisterAlias("Outer", "type Outer = Middle;");
        _ = f.RegisterAlias("Middle", "type Middle = int;");
        var builder = f.ResolveAliasesOnDemand();
        var target = f.Resolver.AliasTarget;
        f.Resolver.AliasTarget = _ => throw new InvalidOperationException();
        _ = Assert.Throws<InvalidOperationException>(() => builder.Build(outer));
        f.Resolver.AliasTarget = target;

        builder.Build(outer);

        Assert.Empty(f.Binding.Diagnostics.ToImmutableArray());
        Assert.Same(f.Binding.Built.Type("Int32"), outer.AliasedType);
    }

    [Fact]
    public void AGenericAliasReference_IsTheSameConstructedTypeAsTheTarget()
    {
        var f = new TypeResolutionFragments();
        _ = Box(f);
        _ = f.RegisterAlias("Box<>", "public type Box<T> = GenericBox<T>;", "T");
        _ = f.ResolveAliasesOnDemand();

        Assert.Same(f.Resolve("GenericBox<string>"), f.Resolve("Box<string>"));
    }

    [Fact]
    public void AClosedGenericAlias_IsConstructible()
    {
        var f = new TypeResolutionFragments();
        var constructor = Box(f);
        _ = f.RegisterAlias("IntBox", "public type IntBox = GenericBox<int>;");
        _ = f.ResolveAliasesOnDemand();

        var creation = Assert.IsType<NewExpression>(f.Declare("var boxed = new IntBox(42);").Initializer);

        Assert.Same(constructor, creation.Constructor);
        Assert.Equal("Probe.GenericBox<Int32>", creation.Type.FullyQualifiedName);
    }

    [Fact]
    public void AGenericAlias_IsConstructibleWithTypeArguments()
    {
        var f = new TypeResolutionFragments();
        var constructor = Box(f);
        _ = f.RegisterAlias("Box<>", "public type Box<T> = GenericBox<T>;", "T");
        _ = f.ResolveAliasesOnDemand();

        var creation = Assert.IsType<NewExpression>(f.Declare("""var boxed = new Box<string>("m");""").Initializer);

        Assert.Same(constructor, creation.Constructor);
        Assert.Equal("Probe.GenericBox<String>", creation.Type.FullyQualifiedName);
    }

    internal static Method AddOverload(MemberType owner, string name, IMistType returns, IMistType parameter)
    {
        var method = new Method(name, returns, [new Parameter("value", parameter)], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = owner,
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private static Constructor Box(TypeResolutionFragments f)
    {
        var box = f.Generic("GenericBox", "T");
        var constructor = new Constructor("GenericBox", box, [new Parameter("v", box.TypeParametersList[0])], DeclarationFragments.Public)
        {
            DeclaringType = box,
        };
        box.ConstructorsList.Add(constructor);
        return constructor;
    }
}