using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class PackSpreadTests
{
    [Fact]
    public void SpreadIntoATypeArgumentList_ExpandsInPlace()
    {
        var f = new Fixture();

        Assert.Equal(f.Slots("F<int, string, void>"), f.Slots("A<int, string>"));
    }

    [Fact]
    public void EmptyPackSpread_ExpandsToNothing()
    {
        var f = new Fixture();

        Assert.Equal(f.Slots("F<void>"), f.Slots("A"));
    }

    [Fact]
    public void SpreadMember_HoldsTheTupleItsPackExpandsTo()
    {
        var f = new Fixture();
        var bundle = f.BuildPackClass("Bundle", "public TArgs... Item;");
        var spread = Assert.Single(bundle.FieldsList);
        var closed = Assert.IsType<ConstructedType>(f.Types.Resolve("Bundle<int, string, bool>"));

        var type = TypeSubstitution.ForReceiver(closed).Apply(spread.Type, f.Interner);

        Assert.Empty(f.Types.Binding.Diagnostics.ToImmutableArray().Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Equal(["Int32", "String", "Boolean"], Assert.IsType<TupleType>(type).ElementTypes.Select(e => e.Name));
    }

    [Theory]
    [InlineData("public TArgs... Item; public int Item1;")]
    [InlineData("public int Item1; public TArgs... Item;")]
    [InlineData("public TArgs... Item; public TArgs... ItemExtra;")]
    public void NameASpreadCouldClaim_IsRefused(string fields)
    {
        var f = new Fixture();

        _ = f.BuildPackClass("S", fields);

        var error = Assert.Single(f.Types.Binding.Diagnostics.ToImmutableArray(), d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("MIST0412", error.Number.Value);
    }

    [Fact]
    public void NameTheFamilyCannotClaim_IsAllowed()
    {
        var f = new Fixture();

        _ = f.BuildPackClass("S", "public TArgs... Item; public int ItemName; public int Other;");

        Assert.DoesNotContain(f.Types.Binding.Diagnostics.ToImmutableArray(), d => d.Number.Value == "MIST0412");
    }

    [Fact]
    public void FixedArityPack_HasProjectionsWhileStillOpen()
    {
        var f = new Fixture();
        var body = f.ProjectionBody();

        var value = ExpressionBinder.BindExpression(ParsedSyntax.Expression("Shape1.Area() + Shape2.Area()"), body, f.Types.Binding.Builder);

        Assert.Same(f.Types.Binding.Built.Type("Int32"), value.Type);
        Assert.Empty(f.Types.Binding.Diagnostics.ToImmutableArray().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void ProjectionPastAFixedArity_IsRefused()
    {
        var f = new Fixture();
        var body = f.ProjectionBody();

        _ = ExpressionBinder.BindExpression(ParsedSyntax.Expression("Shape3"), body, f.Types.Binding.Builder);

        _ = Assert.Single(f.Types.Binding.Diagnostics.ToImmutableArray(), d => d.Number.Value == "MIST0296" && d.Severity == DiagnosticSeverity.Error);
    }

    [Fact]
    public void SpreadPreservesOrder()
    {
        var f = new Fixture();

        Assert.NotEqual(f.Slots("A<int, string>"), f.Slots("A<string, int>"));
    }

    private sealed class Fixture
    {
        public TypeResolutionFragments Types { get; } = new();
        public TypeInterner Interner => Types.Binding.Built.Interner;

        public Fixture()
        {
            _ = Types.RegisterArray();
            var family = Types.Generic("F", "TArgs", "TResult");
            TypeResolutionFragments.Pack(family.TypeParametersList[0], TypePackKind.Unbracketed);
            var alias = Types.RegisterAlias("A<>", "public type A<params TArgs> = F<TArgs..., void>;", "TArgs");
            TypeResolutionFragments.Pack(alias.TypeParametersList[0], TypePackKind.Unbracketed);
            _ = Types.ResolveAliasesOnDemand();
        }

        public IReadOnlyList<string> Slots(string text)
        {
            var type = Assert.IsType<ConstructedType>(Types.Resolve(text));
            Assert.Empty(Types.Binding.Diagnostics.ToImmutableArray().Where(d => d.Severity == DiagnosticSeverity.Error));

            return [.. type.TypeArguments.Select(argument => argument.Name)];
        }

        public ClassType BuildPackClass(string name, string fields)
        {
            var declaration = ParsedSyntax.Parse($"public class {name}<params TArgs> {{ {fields} }}", MistParser.WithPositions.ParseTypeDeclaration);
            var owner = new ClassType($"{name}<>", "Probe", Types.Binding.Types, null, declaration);
            var slot = DeclarationFragments.Parameter(owner, owner.Scope, "TArgs");
            TypeResolutionFragments.Pack(slot, TypePackKind.Unbracketed);
            Types.Binding.Register(owner);
            new ConcreteTypeBuilder(Types.Binding.Builder, Types.Resolver).Build(owner);
            return owner;
        }

        public BindingContext ProjectionBody()
        {
            var f = Types.Binding;
            var shape = new AbstractType("IShape", "Probe", f.Types, null, null);
            _ = BindingFragments.Member(shape, "Area", f.Built.Type("Int32"));
            var declaration = ParsedSyntax.Parse(
                "public struct Pair<Type[2]:TShapes> { public TShapes... Shape; }",
                MistParser.WithPositions.ParseTypeDeclaration);
            var pair = new StructType("Pair<>", "Probe", f.Types, null, declaration);
            var slot = DeclarationFragments.Parameter(pair, pair.Scope, "TShapes");
            var domain = (MistType)Types.Resolver.ConstructArray(f.Built.Type("Type"), length: 2);
            TypeResolutionFragments.Pack(slot, TypePackKind.Unbracketed, domain, length: 2);
            slot.ConstraintsList.Add(new TypeConstraint(shape));
            new ConcreteTypeBuilder(f.Builder, Types.Resolver).Build(pair);
            return new BindingContext(new BodyScope(new MethodScope(pair.Scope)), null);
        }
    }
}