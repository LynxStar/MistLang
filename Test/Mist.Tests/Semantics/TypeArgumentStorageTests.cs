using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TypeArgumentStorageTests
{
    private const string Borrowed = "MIST0682 Write a borrowed, frozen or readonly ref argument in an Array element position or a declared @discipline slot.";

    private const string Owned = "MIST0685 Cannot project @discipline here: an owned argument must supply an owning element to a projected slot or array.";

    private readonly BindingFragments f = new();

    private readonly Dictionary<string, ClassType> definitions = new(StringComparer.Ordinal);

    public TypeArgumentStorageTests()
    {
        f.Register(HandBuiltModel.Class("Plain"));
        f.Register(HandBuiltModel.OwnedClass("Owner"));
        f.Register(new TypeParameter("View", 0, f.Types, null) { ProjectedOwnership = OwnershipKind.Borrowed });
        Declare("Array<,>", f.Built.Type("Array<,>"), new Slot(), new Slot { IsDependent = true });
        Declare("Held<>", HandBuiltModel.Class("Held<>"), new Slot { Projected = OwnershipKind.Owned });
        Declare("Box<>", HandBuiltModel.Class("Box<>"), new Slot());
    }

    [Theory]
    [InlineData("Array<borrowed Plain, 3>", "borrowed (Plain)")]
    [InlineData("Array<readonly ref Plain, 3>", "readonly ref (Plain)")]
    [InlineData("Array<owned Owner, 3>", "Owner")]
    [InlineData("Array<View?, 3>", "Void | borrowed (View)")]
    [InlineData("Array<Plain | frozen Owner, 3>", "Plain | frozen (Owner)")]
    [InlineData("Held<owned Owner>", "owned (Owner)")]
    [InlineData("Held<readonly ref Plain>", "readonly ref (Plain)")]
    [InlineData("Held<View?>", "Void | borrowed (View)")]
    [InlineData("Box<Plain?>", "Plain | Void")]
    public void AQualifiedArgumentIsOneInternedTypeWhereItCanBeStored(string written, string expected)
    {
        var argument = First(written);

        Assert.Equal(expected, argument.Name);
        Assert.Same(argument, First(written));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("Box<borrowed Plain>", Borrowed, 5)]
    [InlineData("Box<owned Owner>", Borrowed, 5)]
    [InlineData("Box<View>", Borrowed, 5)]
    [InlineData("Box<View?>", Borrowed, 5)]
    [InlineData("Array<owned Plain, 3>", Owned, 7)]
    [InlineData("Held<Plain | owned View>", Owned, 14)]
    public void AQualifiedArgumentIsRefusedAtItsOwnTextWhereItCannotBeStored(string written, string expected, int column)
    {
        var resolution = f.Builder.Resolver.ResolveWithFailure(ParsedSyntax.Parse(written, MistParser.WithPositions.ParseTypeReference), f.Types);

        Assert.True(resolution.IsFailed);
        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal(expected, $"{diagnostic.Number.Value} {diagnostic.Message}");
        Assert.Equal(column, diagnostic.Position().Start.Column);
    }

    [Fact]
    public void AProjectedStructCompletesItsBaseAndThenItsFields()
    {
        var late = HandBuiltModel.Struct("Late");
        var parent = HandBuiltModel.Struct("Parent");
        var root = new StructType("Root", "Probe", f.Types, null, null) { BaseType = parent };
        AddField(root, f.Built.Type("Int32"));
        f.Register(root);
        var completed = new List<string>();
        f.Builder.Resolver.CompleteProjectionStorage = type =>
        {
            completed.Add(type.Name);
            if(type == root)
            {
                AddField(root, late);
            }
        };

        _ = First("Held<Root>");
        _ = First("Box<Root>");

        Assert.Equal(["Root", "Parent", "Int32", "Late"], completed);
    }

    [Theory]
    [InlineData("[]", 0)]
    [InlineData("[Plain, Box<[Plain]>]", 2)]
    public void ABracketedPackIsOneLiftedValue(string pack, int elements)
    {
        var lifted = Assert.IsType<LiftedType>(First($"Box<{pack}>"));

        Assert.Equal(elements, Assert.IsType<TypePackValue>(lifted.Value).Elements.Length);
        Assert.Same(lifted, First($"Box<{pack}>"));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    private IMistType First(string written)
    {
        var name = written[..written.IndexOf('<')];
        var arguments = ParsedSyntax.Parse(written[name.Length..], MistParser.WithPositions.ParseTypeArgumentList);
        return f.Builder.Resolver.ResolveTypeArguments(arguments, f.Types, definitions[name])[0];
    }

    private void Declare(string name, ClassType definition, params Slot[] slots)
    {
        foreach(var slot in slots)
        {
            var ordinal = definition.TypeParametersList.Count;
            definition.TypeParametersList.Add(new TypeParameter($"{name}{ordinal}", ordinal, definition.Scope, definition)
            {
                IsDependent = slot.IsDependent,
                ProjectedOwnership = slot.Projected,
                Domain = f.Built.Type(slot.IsDependent ? "Int32" : "Type"),
            });
        }

        f.Register(definition);
        definitions.Add(MistType.StripArity(name), definition);
    }

    private static void AddField(ConcreteType owner, IMistType type)
    {
        owner.FieldsList.Add(new Field($"field{owner.FieldsList.Count}", type, OwnershipKind.Unrestricted, new MemberModifiers()) { DeclaringType = owner });
    }

    private sealed class Slot
    {
        public bool IsDependent { get; init; }

        public OwnershipKind? Projected { get; init; }
    }
}