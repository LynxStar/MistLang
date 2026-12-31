using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class ExtensionLookupTests
{
    private readonly BindingFragments binding = new();

    public ExtensionLookupTests()
    {
        var animal = HandBuiltModel.Class("Animal");
        var dog = HandBuiltModel.Class("Dog", animal);
        var built = binding.Built;
        var integer = built.Type("Int32");
        var text = built.Type("String");
        _ = BindingFragments.Member(animal, "Own", text);
        var onAnimal = ExtensionFragments.DeclareBlock(binding, "", animal, "Extensions_Program_0");
        _ = ExtensionFragments.DeclareMethod(onAnimal, "Named", text);
        _ = ExtensionFragments.DeclareMethod(onAnimal, "OnlyAnimal", text);
        _ = ExtensionFragments.DeclareMethod(onAnimal, "Own", integer);
        onAnimal.PropertiesList.Add(new Property("Tall", built.Type("Boolean"), DeclarationFragments.Public)
        {
            DeclaringBlock = onAnimal,
            Getter = new PropertyAccessor(),
        });
        var onDog = ExtensionFragments.DeclareBlock(binding, "", dog, "Extensions_Program_1");
        _ = ExtensionFragments.DeclareMethod(onDog, "Named", integer);
        var universal = ExtensionFragments.DeclareBlock(binding, "", UnknownType.Instance, "Extensions_Program_2");
        _ = ExtensionFragments.DeclareMethod(universal, "Universal", integer);

        var duo = HandBuiltModel.Class("Duo<,>");
        _ = DeclarationFragments.Parameter(duo, duo.Scope, "A");
        _ = DeclarationFragments.Parameter(duo, duo.Scope, "B");
        var t = new TypeParameter("T", 0, new Scope(null), null);
        var repeated = built.Interner.GetOrCreateConstructedType(duo, [t, t]);
        var onEqualDuo = ExtensionFragments.DeclareBlock(binding, "", repeated, "Extensions_Program_3", t);
        _ = ExtensionFragments.DeclareMethod(onEqualDuo, "Same", integer);

        _ = binding.Local("dog", dog);
        _ = binding.Local("maybe", built.Interner.GetOrCreateUnionType([dog, built.Type("Void")]));
        _ = binding.Local("equal", built.Interner.GetOrCreateConstructedType(duo, [integer, integer]));
        _ = binding.Local("unequal", built.Interner.GetOrCreateConstructedType(duo, [integer, built.Type("Int64")]));
    }

    private string ReturnTypeOf(string call)
    {
        var invocation = Assert.IsType<InvocationExpression>(binding.BindPostfix(call));
        Assert.NotNull(invocation.Method);
        return invocation.Method.ReturnType.Name;
    }

    [Fact]
    public void AnExtensionMemberIsFoundWhenTheTypeHasNone()
    {
        Assert.Equal("String", ReturnTypeOf("dog.OnlyAnimal()"));
    }

    /// <summary>
    /// Own members win, and nothing states that rule: extension lookup runs on the MISS path, so a
    /// name the type answers never reaches it. Pinned because moving the hook earlier would silently
    /// change which method a call means.
    /// </summary>
    [Fact]
    public void AnOwnMemberBeatsAnExtensionOfTheSameName()
    {
        // The two Own members differ only in return type, which is what makes the choice visible.
        Assert.Equal("String", ReturnTypeOf("dog.Own()"));
    }

    [Fact]
    public void AUniversalMemberSurvivesAMoreSpecificBlock()
    {
        Assert.Equal("Int32", ReturnTypeOf("dog.Universal()"));
    }

    [Fact]
    public void TheMoreSpecificReceiverWins()
    {
        // Both blocks declare Named; only the return type says which one was taken.
        Assert.Equal("Int32", ReturnTypeOf("dog.Named()"));
    }

    [Fact]
    public void AnExtensionPropertyBecomesACarrierCall()
    {
        var access = Assert.IsType<ExtensionPropertyAccessExpression>(binding.BindPostfix("dog.Tall"));

        Assert.Equal("Tall", access.Property.Name);
        Assert.Equal("Boolean", access.Type.Name);
        Assert.EndsWith("Extensions_Program_0", access.CarrierName, StringComparison.Ordinal);
    }

    [Fact]
    public void AGenericReceiverRepeatingAParameterMatchesOnlyWhereItsArgumentsAgree()
    {
        Assert.Equal("Int32", ReturnTypeOf("equal.Same()"));

        _ = binding.BindPostfix("unequal.Same()");

        Assert.NotEmpty(binding.Errors("MIST0301"));
    }

    [Fact]
    public void AnExtensionMemberIsFoundThroughOptionalChaining()
    {
        _ = binding.BindPostfix("maybe?.OnlyAnimal()");
        Assert.Empty(binding.Errors());

        _ = binding.BindPostfix("maybe?.NoSuchMember()");
        Assert.NotEmpty(binding.Errors("MIST0301"));
    }

    [Fact]
    public void AnUnknownMemberIsStillUnresolved()
    {
        _ = binding.BindPostfix("dog.NoSuchMember()");

        Assert.NotEmpty(binding.Errors("MIST0301"));
    }
}