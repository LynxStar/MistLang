using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class AttributeBindingTests
{
    [Fact]
    public void WrittenNameThatIsNotAnAttribute_LosesToTheSuffixedOne()
    {
        var written = new ClassType("Range", "System", null, null, null);
        var suffixed = new ClassType("RangeAttribute", "System", null, null, null)
        {
            BaseType = new ClassType("Attribute", "System", null, null, null),
        };
        var model = new HandBuiltModel().Model;
        var builder = new BuilderContext(model, new DiagnosticBag(), NullAmbientTypeProvider.Instance).Attributes;
        var applied = new List<DeclaredAttribute>();
        var attribute = new AttributeNode { Name = BindingFragments.Name("Range") };

        builder.Build([new AttributeListNode { Attribute = attribute }], applied, new CandidateScope(written, suffixed));

        Assert.Same(suffixed, Assert.Single(applied).AttributeType);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void AttributeNameRefusesADependentValue(bool closed, bool hasNonAttributeSuffix)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var owner = DependentOwner(f);
        if(hasNonAttributeSuffix)
        {
            f.Register(HandBuiltModel.Class("NAttribute"));
        }

        Scope scope = closed
            ? new ConstructionScope(f.Types, new ConstructedType(owner, [f.Built.Interner.LiftLiteral(integer, 6L)]))
            : new TypeScope(f.Types, owner);

        Assert.Same(ErrorType.Instance, BindDependentAttribute(f, scope).AttributeType);
        var diagnostic = Assert.Single(f.Diagnostics.Admitted);
        Assert.Same(ProgramModelDiagnostics.DependentValueUsedAsType, diagnostic.Descriptor);
        Assert.Equal(new NameValue("N"), Assert.Single(diagnostic.Arguments));
        Assert.Equal(18, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }

    [Fact]
    public void ARealSuffixedAttributeWinsOverTheDependentValue()
    {
        var f = new BindingFragments();
        var suffixed = HandBuiltModel.Class("NAttribute", new ClassType("Attribute", "System", null, null, null));
        f.Register(suffixed);
        var scope = new TypeScope(f.Types, DependentOwner(f));

        Assert.Same(suffixed, BindDependentAttribute(f, scope).AttributeType);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    [Fact]
    public void ASuffixedAttributeAliasWinsOverTheDependentValue()
    {
        var f = new BindingFragments();
        var target = HandBuiltModel.Class("ActualAttribute", new ClassType("Attribute", "System", null, null, null));
        f.Register(new TypeAlias("NAttribute", "Probe", f.Types, null, new TypeAliasDeclarationNode()) { AliasedType = target });
        var scope = new TypeScope(f.Types, DependentOwner(f));

        Assert.Same(target, BindDependentAttribute(f, scope).AttributeType);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    [Fact]
    public void AResolvedSuffixedAttributeKeepsItsBindingWhenTheExactClassIsDeclaredLater()
    {
        var f = new BindingFragments();
        f.Register(new ClassType("Attribute", "System", null, null, null));
        var suffixed = DeclareClassWithBase(f, "MarkerAttribute", "Attribute");
        var exact = DeclareClassWithBase(f, "Marker", "Attribute");
        var declaration = ClassDeclaration("Ring");
        var node = new AttributeNode { Name = BindingFragments.Name("Marker") };
        declaration.TypeBody.Attributes = [new AttributeListNode { Attribute = node }];
        var owner = DependentOwner(f, declaration);

        ProgramModelBuilder.BuildMemberSignatures([suffixed, owner, exact], [], f.Builder);

        Assert.Same(suffixed, Assert.Single(owner.DeclaredAttributesList).AttributeType);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnExactAttributeAliasWinsOverAForwardDeclaredSuffixedClass(bool generic)
    {
        var f = new BindingFragments();
        f.Register(new ClassType("Attribute", "System", null, null, null));
        var arity = generic ? "<>" : "";
        var target = DeclareClassWithBase(f, "ActualAttribute" + arity, "Attribute");
        var suffixed = DeclareClassWithBase(f, "MarkerAttribute" + arity, "Attribute");
        var alias = new TypeAlias("Marker" + arity, "Probe", f.Types, null, new TypeAliasDeclarationNode());
        IMistType expected = target;
        if(generic)
        {
            target.TypeParametersList.Add(new TypeParameter("T", 0, target.Scope, target));
            suffixed.TypeParametersList.Add(new TypeParameter("T", 0, suffixed.Scope, suffixed));
            var parameter = new TypeParameter("T", 0, alias.Scope, alias);
            alias.TypeParametersList.Add(parameter);
            alias.AliasedType = f.Built.Interner.GetOrCreateConstructedType(target, [parameter]);
            expected = f.Built.Interner.GetOrCreateConstructedType(target, [f.Built.Type("Int32")]);
        }
        else
        {
            alias.AliasedType = target;
        }

        f.Register(alias);
        var node = new AttributeNode
        {
            Name = BindingFragments.Name("Marker"),
            TypeArgs = generic ? BindingFragments.TypeArguments("Int32") : null,
        };
        var declaration = ClassDeclaration("Ring");
        declaration.TypeBody.Attributes = [new AttributeListNode { Attribute = node }];
        var owner = DependentOwner(f, declaration);

        ProgramModelBuilder.BuildMemberSignatures([owner, suffixed, target], [], f.Builder);

        Assert.Same(expected, Assert.Single(owner.DeclaredAttributesList).AttributeType);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AForwardDeclaredSuffixedAttributeWinsAfterBaseTypesAreLinked(bool genericBase)
    {
        var f = new BindingFragments();
        var attributeBase = new ClassType("Attribute", "System", null, null, null);
        f.Register(attributeBase);
        var node = new AttributeNode { Name = BindingFragments.Name("N") };
        var ownerDeclaration = ClassDeclaration("Ring");
        ownerDeclaration.TypeBody.Attributes = [new AttributeListNode { Attribute = node }];
        var owner = DependentOwner(f, ownerDeclaration);
        var suffixed = DeclareClassWithBase(f, "NAttribute", genericBase ? "BaseAttribute" : "Attribute",
            genericBase ? BindingFragments.TypeArguments("Int32") : null);
        var declarations = new List<DeclaredType> { owner, suffixed };
        if(genericBase)
        {
            var intermediate = DeclareClassWithBase(f, "BaseAttribute<>", "Attribute");
            intermediate.TypeParametersList.Add(new TypeParameter("T", 0, intermediate.Scope, intermediate));
            declarations.Add(intermediate);
        }

        ProgramModelBuilder.BuildMemberSignatures(declarations, [], f.Builder);

        Assert.Same(suffixed, Assert.Single(owner.DeclaredAttributesList).AttributeType);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    private static ClassType DeclareClassWithBase(BindingFragments f, string name, string baseName, TypeArgumentListNode? arguments = null)
    {
        var declaration = ClassDeclaration(MistType.StripArity(name));
        declaration.TypeBody.BaseList = new BaseListNode
        {
            First = new BaseTypeRefNode { Name = BindingFragments.Name(baseName), TypeArgs = arguments },
        };
        var type = new ClassType(name, "Probe", f.Types, null, declaration);
        f.Register(type);
        return type;
    }

    private static BodyTypeTypeDeclarationNode ClassDeclaration(string name)
    {
        return new BodyTypeTypeDeclarationNode
        {
            TypeBody = new TypeBodyDeclarationNode { Name = BindingFragments.Token(name), Keyword = new ClassKeywordTypeKeywordNode() },
        };
    }

    private static ClassType DependentOwner(BindingFragments f, TypeDeclarationNode? declaration = null)
    {
        var owner = new ClassType("Ring<>", "Probe", f.Types, null, declaration);
        owner.TypeParametersList.Add(new TypeParameter("N", 0, owner.Scope, owner)
        {
            IsDependent = true,
            Domain = f.Built.Type("Int32"),
        });
        return owner;
    }

    private static DeclaredAttribute BindDependentAttribute(BindingFragments f, Scope scope)
    {
        var name = BindingFragments.At<QualifiedIdentifierNode>(18);
        name.IDENTIFIER = BindingFragments.Token("N");
        var attribute = new AttributeNode { Name = name };
        var applied = new List<DeclaredAttribute>();

        f.Builder.Attributes.Build([new AttributeListNode { Attribute = attribute }], applied, scope);

        return Assert.Single(applied);
    }

    private sealed class CandidateScope(ClassType written, ClassType suffixed) : Scope(null)
    {
        protected override LookupResult LookupSelf(LookupRequest request)
        {
            return request.Name switch
            {
                "Range" => new TypeResult(written),
                "RangeAttribute" => new TypeResult(suffixed),
                _ => new NotFoundResult(),
            };
        }
    }
}