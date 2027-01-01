using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class PackPositionTests
{
    [Theory]
    [InlineData("public TArgs Item;")]
    [InlineData("public TArgs Value { get; }")]
    [InlineData("public void Use(TArgs single) { }")]
    [InlineData("public TArgs Get() { return Get(); }")]
    [InlineData("public Bare(TArgs single) { }")]
    [InlineData("public (TArgs, int) Pair() { return Pair(); }")]
    [InlineData("public void Use(TArgs[] items) { }")]
    [InlineData("public void Use(params TArgs[] items) { }")]
    [InlineData("public void Use(TArgs? maybe) { }")]
    [InlineData("public void Use(TArgs | int either) { }")]
    [InlineData("public void Use(func<TArgs, int> f) { }")]
    [InlineData("public One<TArgs> Held() { return Held(); }")]
    [InlineData("public Tup<TArgs> Held() { return Held(); }")]
    [InlineData("public Two<TArgs, [int]> Held() { return Held(); }")]
    [InlineData("public int Use() { TArgs copy; return 0; }")]
    [InlineData("public void Use() { int Inner(TArgs single) { return 1; } }")]
    [InlineData("public void Use() { var f = (TArgs x) => 1; }")]
    [InlineData("public bool Use(unknown value) { return value is TArgs; }")]
    [InlineData("public bool Use(unknown value) { return value is TArgs { Length: 1 }; }")]
    [InlineData("public void Use() { var made = new TArgs(); }")]
    [InlineData("public void Use() { var made = new TArgs[3]; }")]
    public void APackNamedAloneInAVariadicType_IsRefused(string member)
    {
        var f = Setup();
        BindMember(f.Binding, "Bare", member);

        AssertRefusedOnce(f);
    }

    [Theory]
    [InlineData("ISource<>", "public abstract ISource<params TArgs> { TArgs Get(); }")]
    [InlineData("Bare<>", "public struct Bare<Type[]:TArgs> { public void Use(TArgs single) { } }")]
    [InlineData("Bare<>", "public struct Bare<Type[2]:TArgs> { public void Use(TArgs single) { } }")]
    [InlineData("Bag<>", "public type Bag<params T> = One<T>;")]
    [InlineData("Holder", "public class Holder { public static int Describe<params TArgs>(TArgs single) { return 0; } }")]
    [InlineData("Keyed<,>", "public class Keyed<T, params TArgs> where T : IRank<TArgs> { }")]
    public void APackNamedAloneInAnyDeclarationKind_IsRefused(string name, string declaration)
    {
        var f = Setup();
        switch(name)
        {
            case "ISource<>":
                _ = f.BuildAbstract(name, declaration);
                break;
            case "Bare<>":
                _ = f.Binding.BuildStruct(name, declaration);
                break;
            case "Bag<>":
                BindAlias(f.Binding, name, declaration);
                break;
            default:
                _ = f.Binding.BuildClass(name, declaration);
                break;
        }

        AssertRefusedOnce(f);
    }

    [Theory]
    [InlineData("public TArgs... Item;")]
    [InlineData("public void Use(params TArgs args) { }")]
    [InlineData("public int Width() { return TArgs.Length; }")]
    [InlineData("public Tup<TArgs...> Held() { return Held(); }")]
    [InlineData("public Two<[TArgs...], [int]> Held() { return Held(); }")]
    [InlineData("public void Use(func<TArgs..., int> f) { }")]
    [InlineData("public void Use((int, TArgs...) led) { }")]
    public void APackSpreadOrReadAsAValue_IsNot(string member)
    {
        var f = Setup();
        BindMember(f.Binding, "Fine", member);

        Assert.Empty(f.Binding.Errors());
    }

    [Fact]
    public void APacksOwnConstraint_ReadsItsNameAsTheElement()
    {
        var f = Setup();
        _ = f.Binding.BuildClass("Row<>", "public class Row<params Ts> where Ts : IRank<Ts> { }");

        Assert.Empty(f.Binding.Errors());
    }

    [Fact]
    public void AnIndexedPack_IsNotThisRulesToRefuse()
    {
        var f = Setup();
        _ = f.Binding.BuildStruct("Pair<>", "public struct Pair<Type[2]:TArgs> { public void Use(TArgs[1] second) { } }");

        Assert.DoesNotContain(f.Binding.Errors(), error => error.Number.Value == "MIST0406");
    }

    [Fact]
    public void TheRefusedReference_TakesNoTypeIntoTheModel()
    {
        var f = Setup();
        var bare = f.Binding.BuildClass("Bare<>", "public class Bare<params TArgs> { public TArgs Item; }");

        _ = Assert.IsType<ErrorType>(Assert.Single(bare.FieldsList).Type);
    }

    private static PackFragments Setup()
    {
        var f = new PackFragments();
        var rank = new AbstractType("IRank<>", "Probe", f.Binding.Types, null, null);
        _ = CallFragments.Parameter(rank, "T");
        f.Binding.Register(rank);
        _ = f.Types.Generic("One", "T");
        var tuple = f.Types.Generic("Tup", "T");
        var two = f.Types.Generic("Two", "A", "B");
        TypeResolutionFragments.Pack(tuple.TypeParametersList[0], TypePackKind.Unbracketed, f.PackDomain);
        foreach(var slot in two.TypeParametersList)
        {
            TypeResolutionFragments.Pack(slot, TypePackKind.Bracketed, f.PackDomain);
        }

        return f;
    }

    private static void BindMember(BindingFragments f, string name, string member)
    {
        var type = f.BuildClass($"{name}<>", $"public class {name}<params TArgs> {{ {member} }}");
        foreach(var method in type.MethodsList.Where(method => method.Body is not null))
        {
            BodyBinder.BindDelegate(method, f.Builder);
        }
    }

    private static void AssertRefusedOnce(PackFragments f)
    {
        var error = Assert.Single(f.Binding.Errors());

        Assert.Equal("MIST0406", error.Number.Value);
    }

    private static void BindAlias(BindingFragments f, string name, string declaration)
    {
        var node = ParsedSyntax.Parse(declaration, MistParser.WithPositions.ParseTypeAliasDeclaration);
        var alias = new TypeAlias(name, "Probe", f.Types, null, node);
        f.Register(alias);
        TypeParameterPopulator.Populate(alias, alias.Scope, alias, node.TypeParams, f.Diagnostics, f.Builder.Domains);
        new TypeAliasBuilder(f.Builder, f.Builder.Resolver).Build(alias);
    }
}