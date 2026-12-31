using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Construction.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.ProgramAnalysis;

[Trait("Tier", "2")]
public sealed class DeclarationBindingRefusalTests
{
    [Fact]
    public void RefusedAliasRemainsFailedInValuePosition()
    {
        var f = new BindingFragments();
        f.Register(new TypeAlias("Broken", "Probe", f.Types, null, BindingFragments.At<TypeAliasDeclarationNode>())
        {
            AliasedType = ErrorType.Instance,
            IsFailed = true,
        });

        Assert.True(PriorFailure.Of(PostfixBinder.BindPostfix(ParsedSyntax.Postfix("Broken"), f.Binding, f.Builder)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RefusedAliasRemainsFailedWhenQualified(bool nested)
    {
        var f = new BindingFragments();
        var owner = new ClassType("Holder", "Probe", f.Types, null, null);
        var alias = new TypeAlias("Broken", "Probe", nested ? owner.Scope : f.Types, nested ? owner : null, BindingFragments.At<TypeAliasDeclarationNode>())
        {
            AliasedType = ErrorType.Instance,
            IsFailed = true,
        };
        if(nested)
        {
            owner.NestedTypes.Add(alias);
        }
        else
        {
            f.Register(alias);
        }

        var node = ParsedSyntax.Parse("Broken", MistParser.WithPositions.ParsePrimary);
        Expression qualifier = nested ? new TypeReferenceExpression(node, owner) : new NamespaceReferenceExpression(node, "Probe");

        Assert.True(PriorFailure.Of(PostfixBinder.BindMemberAccess(node, qualifier, "Broken", f.Binding, f.Builder)));
    }

    [Fact]
    public void RefusedNewtypeDoesNotOfferSourceConstructors()
    {
        var f = new BindingFragments();
        var written = ParsedSyntax.Parse("class Probe { intrinsic Int32 Supply(); }", MistParser.WithPositions.ParseTypeDeclaration);
        var source = new ClassType("Crate", "Probe", f.Types, null, written);
        source.ConstructorsList.Add(new Constructor("Crate", source, [], default));
        f.Register(source);
        var declaration = ParsedSyntax.Parse("type Wrapped = new Crate;", MistParser.WithPositions.ParseNewtypeDeclaration);
        var wrapper = new Newtype("Wrapped", "Probe", f.Types, null, declaration);
        new NewtypeBuilder(f.Builder, f.Builder.Resolver).Build(wrapper);

        using(f.Binding.PushTargetType(wrapper))
        {
            Assert.True(PriorFailure.Of(PostfixBinder.BindPostfix(ParsedSyntax.Postfix("new()"), f.Binding, f.Builder)));
        }

        Assert.Equal("MIST0419", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
        Assert.Empty(ExpressionBinder.ConstructorsOf(wrapper));
        var receiver = new LocalReferenceExpression(declaration, new LocalVariable("l", wrapper));
        Assert.True(PriorFailure.Of(receiver));
        Assert.True(PriorFailure.Of(PostfixBinder.BindMemberAccess(declaration, receiver, "Missing", f.Binding, f.Builder)));
        _ = Assert.Single(f.Diagnostics.ToImmutableArray());
    }

    [Fact]
    public void ARejectedCycleOwnsTheFailureOfAnInferredLoopElement()
    {
        var f = new BindingFragments();
        var loop = HandBuiltModel.Newtype("Loop", ErrorType.Instance);
        loop.SourceType = loop;
        new NewtypeBuilder(f.Builder, f.Builder.Resolver).RejectCycles([loop]);
        _ = f.Local("items", loop);
        var syntax = ParsedSyntax.Statement("foreach (var item in items) {}");

        _ = StatementBinder.BindStatement(syntax, f.Binding, f.Builder);

        Assert.Equal("MIST0419", Assert.Single(f.Diagnostics.ToImmutableArray()).Number.Value);
    }

    [Theory]
    [InlineData("duplicate-type-name", "MIST0295", 19)]
    [InlineData("intrinsic-reserved-for-standard", "MIST0327", 1)]
    [InlineData("stampable-modifier-on-a-class", "MIST0317", 1)]
    [InlineData("stampable-modifier-on-a-member", "MIST0317", 1)]
    [InlineData("static-property-with-an-init-accessor", "MIST0315", 1)]
    [InlineData("operator-on-abstract", "MIST0335", 18)]
    [InlineData("newtype-over-an-enum", "MIST0419", 1)]
    [InlineData("newtype-over-a-class-with-a-target-supplied-member", "MIST0419", 1)]
    [InlineData("enum-variant-omitted-over-an-inferred-union", "MIST0398", 1)]
    [InlineData("conformance-mapping-signature-mismatch", "MIST0402", 1)]
    [InlineData("newtype-clone-passes-itself-as-its-source", "MIST0418", 1)]
    public void DeclarationBuilderReportsItsRefusal(string refusal, string diagnosticId, int column)
    {
        var f = new BindingFragments();
        switch(refusal)
        {
            case "duplicate-type-name":
                var unit = ParsedSyntax.Parse("type Dup = Int32; type Dup = Int32;", MistParser.WithPositions.ParseCompilationUnit);
                _ = new TypeBuilder(f.Builder).Build(f.Types, "Probe", unit, MistAssembly.Synthetic);
                break;
            case "stampable-modifier-on-a-class":
                var stampableClass = ParsedSyntax.Parse("stampable class Probe {}", MistParser.WithPositions.ParseTypeBodyDeclaration);
                _ = ModifierBuilder.Build(stampableClass, f.Diagnostics, declaringType: null);
                break;
            case "stampable-modifier-on-a-member":
                var member = ParsedSyntax.Parse("stampable Int32 M();", MistParser.WithPositions.ParseMethodDeclaration);
                _ = ModifierBuilder.Build(member, f.Diagnostics, declaringType: HandBuiltModel.Struct("Token"));
                break;
            case "intrinsic-reserved-for-standard":
                var intrinsic = new ClassType("Ghost", "Probe", f.Types, null,
                    ParsedSyntax.Parse("intrinsic class Probe {}", MistParser.WithPositions.ParseTypeDeclaration));
                new ConcreteTypeBuilder(f.Builder, f.Builder.Resolver).Build(intrinsic);
                break;
            case "static-property-with-an-init-accessor":
                var setter = new AccessorBuilder(f.Builder).BuildInitAccessor(null, null,
                    new AccessorSite("P", new MemberModifiers { IsStatic = true }, null, IsAbstract: false),
                    ParsedSyntax.Parse("init;", MistParser.WithPositions.ParseAccessorDeclaration),
                    isAuto: true, body: null, expression: null);
                Assert.NotNull(setter);
                Assert.False(setter.IsInit);
                break;
            case "operator-on-abstract":
                var body = ParsedSyntax.Parse("abstract Probe { Int32 operator +(Int32 left, Int32 right); }",
                    MistParser.WithPositions.ParseTypeDeclaration);
                var abstraction = new AbstractType("Shape", "Probe", f.Types, null, body);
                new AbstractTypeBuilder(f.Builder, f.Builder.Resolver).Build(abstraction);
                break;
            case "newtype-over-an-enum":
                f.Register(HandBuiltModel.Enum("Color", f.Built.Type("Int32")));
                var declaration = ParsedSyntax.Parse("type Tint = new Color;", MistParser.WithPositions.ParseNewtypeDeclaration);
                new NewtypeBuilder(f.Builder, f.Builder.Resolver).Build(new Newtype("Tint", "Probe", f.Types, null, declaration));
                break;
            case "newtype-over-a-class-with-a-target-supplied-member":
                var written = ParsedSyntax.Parse("class Probe { intrinsic Int32 Supply(); }", MistParser.WithPositions.ParseTypeDeclaration);
                f.Register(new ClassType("Crate", "Probe", f.Types, null, written));
                var wrapper = ParsedSyntax.Parse("type Wrapped = new Crate;", MistParser.WithPositions.ParseNewtypeDeclaration);
                new NewtypeBuilder(f.Builder, f.Builder.Resolver).Build(new Newtype("Wrapped", "Probe", f.Types, null, wrapper));
                break;
            case "enum-variant-omitted-over-an-inferred-union":
                var mixed = new EnumType("Mixed", "Probe", f.Types, null, null);
                mixed.MembersList.AddRange([new EnumMember("Num", false, HandBuiltModel.Literal(f.Built.Type("Int32"), 1L)),
                    new EnumMember("Text", false, HandBuiltModel.Literal(f.Built.Type("String"), "x")),
                    new EnumMember("Other", false, null, ParsedSyntax.Parse("Other", MistParser.WithPositions.ParseEnumMember))]);
                EnumMemberBinder.BindAll(mixed, f.Builder);
                _ = Assert.IsType<UnionType>(mixed.UnderlyingType);
                Assert.NotNull(mixed.MembersList[0].Value);
                Assert.NotNull(mixed.MembersList[1].Value);
                break;
            case "conformance-mapping-signature-mismatch":
                var conformer = HandBuiltModel.Class("Card");
                var contract = new AbstractType("Described", "Probe", f.Types, null, null);
                _ = BindingFragments.Member(conformer, "Text", f.Built.Type("String"), f.Built.Type("Int32"));
                _ = BindingFragments.Member(contract, "Describe", f.Built.Type("String"));
                f.Register(conformer);
                f.Register(contract);
                var mapping = ParsedSyntax.Parse("with Card : Described { Text as Describe; }", MistParser.WithPositions.ParseWithDeclaration);
                f.Builder.PendingConformances.Add(new PendingConformance(mapping, f.Types, "Probe"));
                new ConformanceBuilder(f.Builder, f.Builder.Resolver).BuildAll();
                _ = Assert.Single(conformer.ConformancesList);
                Assert.Equal(["Describe"], conformer.ConformancesList[0].UnresolvedTargets);
                break;
            case "newtype-clone-passes-itself-as-its-source":
                RefuseClone(f);
                break;
            default:
                throw new ArgumentException("Unknown refusal", nameof(refusal));
        }

        var diagnostic = Assert.Single(f.Diagnostics.ToImmutableArray());
        Assert.Equal(diagnosticId, diagnostic.Number.Value);
        Assert.Equal(column, diagnostic.Position().Start.Column);
    }

    private static void RefuseClone(BindingFragments f)
    {
        var lion = HandBuiltModel.Class("Lion");
        var puma = HandBuiltModel.Class("Puma");
        puma.CloneSource = lion;
        puma.CloneSourceType = lion;
        puma.NewtypeDeclaration = ParsedSyntax.Parse("type Puma = new Lion;", MistParser.WithPositions.ParseNewtypeDeclaration);
        var original = Assert.Single(f.Diagnostics.Withhold(() =>
            f.Diagnostics.ReportAtNode(ProgramAnalysisDiagnostics.NoImplicitConversion, HandBuiltModel.Node(40), null, "Puma", "Lion")).Occurrences);
        Assert.Empty(f.Diagnostics.ToImmutableArray());
        CloneDiagnostics.Run([puma], _ => f.Diagnostics.Add(original), f.Diagnostics);
    }
}