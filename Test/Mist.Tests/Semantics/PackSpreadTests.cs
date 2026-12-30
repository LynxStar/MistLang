using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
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
        var bundle = f.Types.Generic("Bundle", "TArgs");
        var parameter = bundle.TypeParametersList[0];
        TypeResolutionFragments.Pack(parameter, TypePackKind.Unbracketed);
        var spread = SpreadMember.AggregateType(f.Types.Resolve("TArgs...", bundle.Scope), f.Interner);
        var closed = Assert.IsType<ConstructedType>(f.Types.Resolve("Bundle<int, string, bool>"));

        var type = TypeSubstitution.ForReceiver(closed).Apply(spread, f.Interner);

        Assert.Equal(["Int32", "String", "Boolean"], Assert.IsType<TupleType>(type).ElementTypes.Select(e => e.Name));
    }

    [Theory]
    [InlineData("Item", true, "Item1", false)]
    [InlineData("Item1", false, "Item", true)]
    [InlineData("Item", true, "ItemExtra", true)]
    public void NameASpreadCouldClaim_IsRefused(string first, bool firstSpread, string second, bool secondSpread)
    {
        var f = new Fixture();
        var owner = f.Types.Generic("S", "TArgs");
        f.AddField(owner, first, firstSpread);
        f.AddField(owner, second, secondSpread);

        Validate(f, owner);

        var error = Assert.Single(f.Types.Binding.Diagnostics.ToImmutableArray(), d => d.Severity == DiagnosticSeverity.Error);
        Assert.Equal("MIST0412", error.Number.Value);
    }

    [Fact]
    public void NameTheFamilyCannotClaim_IsAllowed()
    {
        var f = new Fixture();
        var owner = f.Types.Generic("S", "TArgs");
        f.AddField(owner, "Item", spread: true);
        f.AddField(owner, "ItemName", spread: false);
        f.AddField(owner, "Other", spread: false);

        Validate(f, owner);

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

    private static void Validate(Fixture f, ClassType owner)
    {
        var node = ParsedSyntax.Parse("public class S<params TArgs> { }", MistParser.WithPositions.ParseTypeDeclaration);
        SpreadMember.ValidateStems(owner, node, f.Types.Binding.Diagnostics);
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

        public void AddField(ConcreteType owner, string name, bool spread)
        {
            var type = spread
                ? SpreadMember.AggregateType(new SpreadType(owner.TypeParametersList[0]), Interner)
                : Types.Binding.Built.Type("Int32");
            owner.FieldsList.Add(new Field(name, type, default, DeclarationFragments.Public) { DeclaringType = owner });
        }

        public BindingContext ProjectionBody()
        {
            var f = Types.Binding;
            var shape = new AbstractType("IShape", "Probe", f.Types, null, null);
            _ = BindingFragments.Member(shape, "Area", f.Built.Type("Int32"));
            var pair = new StructType("Pair<>", "Probe", f.Types, null, null);
            var slot = DeclarationFragments.Parameter(pair, pair.Scope, "TShapes");
            var domain = (MistType)Types.Resolver.ConstructArray(f.Built.Type("Type"), length: 2);
            TypeResolutionFragments.Pack(slot, TypePackKind.Unbracketed, domain, length: 2);
            slot.ConstraintsList.Add(new TypeConstraint(shape));
            AddField(pair, "Shape", spread: true);
            return new BindingContext(new BodyScope(new MethodScope(pair.Scope)), null);
        }
    }
}