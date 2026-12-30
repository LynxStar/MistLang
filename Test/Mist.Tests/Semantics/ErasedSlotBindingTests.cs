using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

public sealed class ErasedSlotBindingTests
{
    [Theory]
    [Trait("Tier", "1")]
    [InlineData("Int32")]
    [InlineData("Boolean")]
    [InlineData("Char")]
    public void AnErasedDependentSlotKeepsItsOwnDomain(string type)
    {
        var built = new HandBuiltModel();
        var domain = built.Type(type);
        var meter = HandBuiltModel.Class("Meter<>");
        var slot = new TypeParameter("Value", 0, meter.Scope, meter) { IsDependent = true, Domain = domain };
        meter.TypeParametersList.Add(slot);
        var closing = built.Interner.GetOrCreateConstructedType(meter, [new UnknownValueType(domain)]);

        Assert.Same(domain, InstanceSlotRead.TypeOf(slot, closing));
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Int32")]
    [InlineData("Boolean")]
    [InlineData("Char")]
    public void AnErasedDependentMemberReadRecordsItsSlotAndDomain(string type)
    {
        var f = new BindingFragments();
        var domain = f.Built.Type(type);
        var meter = HandBuiltModel.Class("Meter<>");
        var slot = new TypeParameter("Value", 0, meter.Scope, meter) { IsDependent = true, Domain = domain };
        meter.TypeParametersList.Add(slot);
        var closing = f.Built.Interner.GetOrCreateConstructedType(meter, [new UnknownValueType(domain)]);
        _ = f.Local("meter", closing);

        var value = Read(f, "meter.Value");

        Assert.Same(slot, Assert.IsType<TypeResult>(value.Member).Type);
        Assert.Same(domain, value.Type);
    }

    [Fact]
    [Trait("Tier", "2")]
    public void AnErasedOrdinaryTypeParameter_RemainsTheTopType()
    {
        var f = new BindingFragments();
        var box = HandBuiltModel.Class("Box<>");
        var t = DeclarationFragments.Parameter(box, box.Scope, "T");
        var property = new Property("Value", t, DeclarationFragments.Public)
        {
            Getter = new PropertyAccessor { IsAuto = true },
            DeclaringType = box,
        };
        box.PropertiesList.Add(property);
        var closing = f.Built.Interner.GetOrCreateConstructedType(box, [UnknownType.Instance]);
        _ = f.Local("box", closing);

        var value = Read(f, "box.Value");

        Assert.Same(property, Assert.IsType<PropertyResult>(value.Member).Property);
        Assert.Same(UnknownType.Instance, value.Type);
    }

    [Theory]
    [Trait("Tier", "2")]
    [InlineData("Span<int>", "Span", false)]
    [InlineData("ReadOnlySpan<int>", "ReadOnlySpan", false)]
    [InlineData("Span<int, unknown>", "Span", false)]
    [InlineData("ReadOnlySpan<int, unknown>", "ReadOnlySpan", false)]
    [InlineData("Array<int, unknown>", "Array", false)]
    [InlineData("int[]", "Array", false)]
    [InlineData("Span<int, 3>", "Span", true)]
    [InlineData("ReadOnlySpan<int, 3>", "ReadOnlySpan", true)]
    [InlineData("Array<int, 3>", "Array", true)]
    public void AWrittenSequenceTypeSuppliesItsDeclaredLengthSlotToAMemberRead(string text, string type, bool sized)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var nonnegative = HandBuiltRefinements.RefinePattern(integer, new ComparisonPattern(HandBuiltModel.Node(), integer,
            ComparisonKind.GreaterThanOrEqual, HandBuiltModel.Literal(integer, 0L)), "ZeroOrPositiveInt");
        var declaration = ParsedSyntax.Parse("public type ZeroOrPositiveInt = int >= 0;", MistParser.WithPositions.ParseTypeAliasDeclaration);
        var domain = new TypeAlias("ZeroOrPositiveInt", "Standard", f.Types, null, declaration) { AliasedType = nonnegative };
        var definition = type == "Array"
            ? (ConcreteType)f.Built.Type("Array<,>")
            : new StructType(type + "<,>", "Standard", f.Types, null, null);
        definition.Modifiers = DeclarationFragments.Public with { IsIntrinsic = true, IsRef = type != "Array" };
        var lengthSlot = new TypeParameter("Length", 1, definition.Scope, definition) { IsDependent = true, Domain = domain };
        definition.TypeParametersList.Add(new TypeParameter("T", 0, definition.Scope, definition));
        definition.TypeParametersList.Add(lengthSlot);
        f.Register(definition);
        if(type != "Array")
        {
            var aliasDeclaration = ParsedSyntax.Parse($"public type {type}<T> = {type}<T, unknown>;",
                MistParser.WithPositions.ParseTypeAliasDeclaration);
            var alias = new TypeAlias(type + "<>", "Standard", f.Types, null, aliasDeclaration);
            var element = DeclarationFragments.Parameter(alias, alias.Scope, "T");
            alias.AliasedType = f.Built.Interner.GetOrCreateConstructedType(definition, [element, new UnknownValueType(domain)]);
            f.Register(alias);
        }

        var syntax = ParsedSyntax.Parse(text, MistParser.WithPositions.ParseTypeReference);
        var closing = Assert.IsType<ConstructedType>(f.Builder.Resolver.Resolve(syntax, f.Types));

        Assert.Empty(f.Diagnostics.ToImmutableArray());
        Assert.Same(definition, closing.Definition);
        Assert.Same(integer, closing.TypeArguments[0]);
        var length = closing.TypeArguments[1];
        if(sized)
        {
            Assert.Equal(3L, Assert.IsType<LiftedType>(length).Value);
        }
        else
        {
            Assert.True(length is UnknownValueType or UnknownType);
        }

        _ = f.Local("span", closing);
        var read = Read(f, "span.Length");

        Assert.Same(lengthSlot, Assert.IsType<TypeResult>(read.Member).Type);
        Assert.Same(domain, read.Type);
    }

    private static MemberAccessExpression Read(BindingFragments f, string text)
    {
        var value = Assert.IsType<MemberAccessExpression>(ExpressionBinder.BindExpression(
            ParsedSyntax.Expression(text), f.Binding, f.Builder));
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        return value;
    }
}