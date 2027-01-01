using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class UnionTypeResolutionTests
{
    [Fact]
    public void SpellingOrder_DoesNotAffectUnionIdentity()
    {
        var f = new TypeResolutionFragments();
        var union = f.Resolve("int | string");

        Assert.Same(union, f.Resolve("string | int"));
        Assert.Equal("Standard.Int32 | Standard.String", union.FullyQualifiedName);
    }

    [Fact]
    public void ANestedUnion_FlattensIntoItsConstituents()
    {
        var f = new TypeResolutionFragments();
        var union = Assert.IsAssignableFrom<IUnionType>(f.Resolve("(int | string) | bool"));

        Assert.Equal(3, union.Constituents.Count);
        Assert.Equal("Standard.Boolean | Standard.Int32 | Standard.String", union.FullyQualifiedName);
    }

    /// <summary>
    /// Every overload test here supplies TWO candidates: with one, OverloadResolution returns
    /// it without running applicability, and the conversion under test would be invisible.
    /// </summary>
    [Fact]
    public void AConstituentArgument_MakesTheUnionOverloadApplicable()
    {
        var f = new TypeResolutionFragments();
        var interner = f.Binding.Built.Interner;
        var integer = f.Binding.Built.Type("Int32");
        var text = f.Binding.Built.Type("String");
        var union = interner.GetOrCreateUnionType([integer, text]);
        var other = HandBuiltModel.Class("Pick");
        AssertWinner(f, "Take", "42", union, other);
    }

    [Fact]
    public void AnExactOverload_BeatsTheUnionOverload()
    {
        var f = new TypeResolutionFragments();
        var interner = f.Binding.Built.Interner;
        var integer = f.Binding.Built.Type("Int32");
        var text = f.Binding.Built.Type("String");
        var union = interner.GetOrCreateUnionType([integer, text]);
        AssertWinner(f, "Exact", "42", integer, union);
    }

    [Fact]
    public void NumericWidening_ReachesIntoTheConstituentTest()
    {
        var f = new TypeResolutionFragments();
        var interner = f.Binding.Built.Interner;
        var integer = f.Binding.Built.Type("Int32");
        var text = f.Binding.Built.Type("String");
        var union = interner.GetOrCreateUnionType([integer, text]);
        var other = HandBuiltModel.Class("Pick");
        _ = f.Binding.Local("small", f.Binding.Built.Type("Byte"));
        AssertWinner(f, "Take", "small", union, other);
    }

    [Fact]
    public void AUnion_WidensIntoAUnionCoveringItsConstituents()
    {
        var f = new TypeResolutionFragments();
        var interner = f.Binding.Built.Interner;
        var integer = f.Binding.Built.Type("Int32");
        var text = f.Binding.Built.Type("String");
        var union = interner.GetOrCreateUnionType([integer, text]);
        var other = HandBuiltModel.Class("Pick");
        _ = f.Binding.Local("u", union);
        AssertWinner(f, "Wide", "u", interner.GetOrCreateUnionType([integer, text, f.Binding.Built.Type("Boolean")]), other);
    }

    [Fact]
    public void Var_InfersTheUnionReturnType()
    {
        var f = new TypeResolutionFragments();
        var integer = f.Binding.Built.Type("Int32");
        var boolean = f.Binding.Built.Type("Boolean");
        var result = f.Binding.Built.Interner.GetOrCreateUnionType([integer, f.Binding.Built.Type("String")]);
        var pick = HandBuiltModel.Class("Pick");
        f.Binding.Register(pick);
        _ = TypeAliasResolutionTests.AddOverload(pick, "Choose", result, boolean);

        var local = f.Declare("var inferred = Pick.Choose(true);").Local;
        var union = Assert.IsAssignableFrom<IUnionType>(local.Type);

        Assert.Equal("Standard.Int32 | Standard.String", union.FullyQualifiedName);
    }

    [Fact]
    public void TheOptionalSuffix_DesugarsToTheUnionWithVoid()
    {
        var f = new TypeResolutionFragments();

        Assert.Equal("Standard.Int32 | Standard.Void", f.Resolve("int?").FullyQualifiedName);
    }

    [Fact]
    public void TheGenericSpelling_IsTheSameTypeAsTheSuffix()
    {
        var f = new TypeResolutionFragments();
        _ = MaybeAlias(f);

        Assert.Same(f.Resolve("int?"), f.Resolve("Maybe<int>"));
    }

    [Fact]
    public void AnOptionalArgument_SelectsTheGenericAliasOverload()
    {
        var f = new TypeResolutionFragments();
        var interner = f.Binding.Built.Interner;
        var integer = f.Binding.Built.Type("Int32");
        var other = HandBuiltModel.Class("Pick");
        _ = MaybeAlias(f);
        _ = f.Binding.Local("x", interner.GetOrCreateUnionType([integer, f.Binding.Built.Type("Void")]));
        AssertWinner(f, "Opt", "x", f.Resolve("Maybe<int>"), other);
    }

    private static TypeAlias MaybeAlias(TypeResolutionFragments f)
    {
        var alias = f.RegisterAlias("Maybe<>", "public type Maybe<T> = T | void;", "T");
        alias.AliasedType = f.Binding.Built.Interner.GetOrCreateUnionType([alias.TypeParametersList[0], f.Binding.Built.Type("Void")]);
        return alias;
    }

    private static void AssertWinner(TypeResolutionFragments f, string name, string argument, IMistType expectedType, IMistType alternativeType)
    {
        var sink = HandBuiltModel.Class("Sink");
        f.Binding.Register(sink);
        var result = f.Binding.Built.Type("Int32");
        var expected = TypeAliasResolutionTests.AddOverload(sink, name, result, expectedType);
        _ = TypeAliasResolutionTests.AddOverload(sink, name, result, alternativeType);

        var call = Assert.IsType<InvocationExpression>(PostfixBinder.BindPostfix(
            ParsedSyntax.Postfix($"Sink.{name}({argument})"), f.Binding.Binding, f.Binding.Builder));

        Assert.Same(expected, call.Method);
    }
}