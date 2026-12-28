using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AttributeArgumentRefusesAnOpenDependentValue(bool named)
    {
        var f = new BindingFragments();
        var scope = new TypeScope(f.Types, DependentOwner(f));
        var read = BindingFragments.Expression(BindingFragments.Identifier("N"));
        if(named)
        {
            read = BindingFragments.Expression(new ParenthesizedExpressionPrimaryNode { Inner = read });
        }

        var value = new RegularExpressionAttributeExpressionNode { Expr = read };
        AttributeArgumentNode argument = named
            ? new NamedAttributeArgumentAttributeArgumentNode { Name = BindingFragments.Token("Value"), Value = value }
            : new PositionalAttributeArgumentAttributeArgumentNode { Value = value };

        var applied = BindMarker(f, scope, argument);

        _ = Assert.IsType<ErrorExpression>(named ? Assert.Single(applied.NamedArguments).Value : Assert.Single(applied.PositionalArguments));
        AssertOpenAttributeValueDiagnostic(f);
    }

    [Fact]
    public void AttributeTypeLiteralRefusesAnOpenDependentClosing()
    {
        var f = new BindingFragments();
        var owner = DependentOwner(f);
        f.Register(owner);
        var scope = new TypeScope(f.Types, owner);
        var written = BindingFragments.At<QualifiedIdentifierNode>();
        written.IDENTIFIER = BindingFragments.Token("N");
        var argument = new TypeReferenceTypeArgumentTypeArgumentNode
        {
            Type = new TypeReferenceNode { First = new NamedSingleTypeRefSingleTypeRefNode { Name = written } },
        };
        var value = new GenericTypeLiteralExpressionAttributeExpressionNode
        {
            Name = BindingFragments.Name("Ring"),
            TypeArgs = new TypeArgumentListNode { TypeArgument = argument },
        };

        _ = BindMarker(f, scope, new PositionalAttributeArgumentAttributeArgumentNode { Value = value });

        AssertOpenAttributeValueDiagnostic(f);
    }

    [Fact]
    public void AClosedDependentArgumentStaysAValueAndATypeNameBindsAsATypeLiteral()
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var literal = f.Built.Interner.LiftLiteral(integer, 6L);
        var scope = new ConstructionScope(f.Types, new ConstructedType(DependentOwner(f), [literal]));
        var applied = BindMarker(f, scope,
            new PositionalAttributeArgumentAttributeArgumentNode
            {
                Value = new RegularExpressionAttributeExpressionNode { Expr = BindingFragments.Expression(BindingFragments.Identifier("N")) },
            },
            new PositionalAttributeArgumentAttributeArgumentNode
            {
                Value = new RegularExpressionAttributeExpressionNode { Expr = BindingFragments.Expression(BindingFragments.Identifier("Int32")) },
            });

        Assert.Same(literal, Assert.IsType<TypeReferenceExpression>(applied.PositionalArguments[0]).ReferencedType);
        var typeLiteral = Assert.IsType<TypeLiteralExpression>(applied.PositionalArguments[1]);
        Assert.Same(integer, typeLiteral.ReferencedType);
        Assert.Same(f.Built.Type("Type"), typeLiteral.Type);
        Assert.Empty(f.Diagnostics.Admitted);
    }

    [Fact]
    public void AttributeTypeLiteralRefusesAnAliasThatDependsOnAnOpenValue()
    {
        var f = new BindingFragments();
        var owner = DependentOwner(f);
        var scope = new TypeScope(f.Types, owner);
        var type = new ConstructedType(owner, [owner.TypeParametersList[0]]);
        f.Register(new TypeAlias("Alias", "Probe", scope, owner, new TypeAliasDeclarationNode()) { AliasedType = type });
        var value = new RegularExpressionAttributeExpressionNode
        {
            Expr = BindingFragments.Expression(BindingFragments.Identifier("Alias")),
        };

        var applied = BindMarker(f, scope, new PositionalAttributeArgumentAttributeArgumentNode { Value = value });

        _ = Assert.IsType<ErrorExpression>(Assert.Single(applied.PositionalArguments));
        AssertOpenAttributeValueDiagnostic(f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericAttributeArgumentChecksTheExpandedAlias(bool open)
    {
        var f = new BindingFragments();
        var owner = DependentOwner(f);
        var scope = new TypeScope(f.Types, owner);
        var target = new ClassType("Fixed<,>", "Probe", f.Types, null, null);
        var integer = f.Built.Type("Int32");
        target.TypeParametersList.Add(new TypeParameter("R", 0, target.Scope, target) { IsDependent = true, Domain = integer });
        target.TypeParametersList.Add(new TypeParameter("U", 1, target.Scope, target));
        var alias = new TypeAlias("Alias<>", "Probe", scope, owner, new TypeAliasDeclarationNode());
        var parameter = new TypeParameter("T", 0, alias.Scope, alias);
        alias.TypeParametersList.Add(parameter);
        IMistType closing = open ? owner.TypeParametersList[0] : f.Built.Interner.LiftLiteral(integer, 6L);
        alias.AliasedType = new ConstructedType(target, [closing, parameter]);
        f.Register(alias);
        var value = BindingFragments.At<GenericTypeLiteralExpressionAttributeExpressionNode>();
        value.Name = BindingFragments.Name("Alias");
        value.TypeArgs = BindingFragments.TypeArguments("Int32");

        var applied = BindMarker(f, scope, new PositionalAttributeArgumentAttributeArgumentNode { Value = value });
        var bound = Assert.Single(applied.PositionalArguments);

        if(open)
        {
            _ = Assert.IsType<ErrorExpression>(bound);
            AssertOpenAttributeValueDiagnostic(f);
        }
        else
        {
            var type = Assert.IsType<ConstructedType>(Assert.IsType<TypeLiteralExpression>(bound).ReferencedType);
            Assert.Same(target, type.Definition);
            Assert.Equal([closing, integer], type.TypeArguments);
            Assert.Empty(f.Diagnostics.Admitted);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GenericAttributeArgumentChecksTheElementsOfAnAliasPack(bool open)
    {
        var f = new BindingFragments();
        var owner = DependentOwner(f);
        var scope = new TypeScope(f.Types, owner);
        var alias = new TypeAlias("Alias<>", "Probe", scope, owner, new TypeAliasDeclarationNode());
        var parameter = new TypeParameter("T", 0, alias.Scope, alias);
        alias.TypeParametersList.Add(parameter);
        var integer = f.Built.Type("Int32");
        var packDomain = f.Built.Interner.GetOrCreateConstructedType(
            f.Built.Type("Array<,>"), [f.Built.Type("Type"), f.Built.Interner.GetOrCreateUnknownValue(integer)]);
        var target = new ClassType("Pack<>", "Probe", f.Types, null, null);
        target.TypeParametersList.Add(new TypeParameter("Ts", 0, target.Scope, target)
        {
            IsDependent = true,
            PackKind = TypePackKind.Unbracketed,
            Domain = packDomain,
        });
        IMistType closing = open ? owner.TypeParametersList[0] : f.Built.Interner.LiftLiteral(integer, 6L);
        var element = new ConstructedType(owner, [closing]);
        var pack = f.Built.Interner.LiftPack(packDomain, new TypePackValue([parameter, element]));
        alias.AliasedType = new ConstructedType(target, [pack]);
        f.Register(alias);
        var value = BindingFragments.At<GenericTypeLiteralExpressionAttributeExpressionNode>();
        value.Name = BindingFragments.Name("Alias");
        value.TypeArgs = BindingFragments.TypeArguments("Int32");

        var applied = BindMarker(f, scope, new PositionalAttributeArgumentAttributeArgumentNode { Value = value });
        var bound = Assert.Single(applied.PositionalArguments);

        if(open)
        {
            _ = Assert.IsType<ErrorExpression>(bound);
            AssertOpenAttributeValueDiagnostic(f);
        }
        else
        {
            var type = Assert.IsType<ConstructedType>(Assert.IsType<TypeLiteralExpression>(bound).ReferencedType);
            Assert.Same(target, type.Definition);
            var lifted = Assert.IsType<LiftedType>(Assert.Single(type.TypeArguments));
            var elements = Assert.IsType<TypePackValue>(lifted.Value).Elements;
            Assert.Equal(2, elements.Length);
            Assert.Same(integer, elements[0]);
            var fixedElement = Assert.IsType<ConstructedType>(elements[1]);
            Assert.Same(owner, fixedElement.Definition);
            Assert.Same(closing, Assert.Single(fixedElement.TypeArguments));
            Assert.Empty(f.Diagnostics.Admitted);
        }
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void AttributeArgumentChecksTheValueSuppliedToAProjectedSlot(bool open, bool inherited)
    {
        var f = new BindingFragments();
        var owner = DependentOwner(f);
        var scope = new TypeScope(f.Types, owner);
        var integer = f.Built.Type("Int32");
        var target = new ClassType("Fixed<>", "Probe", f.Types, null, null);
        var slot = new TypeParameter("R", 0, target.Scope, target) { IsDependent = true, Domain = integer };
        slot.ValueProperty = new Property("R", integer, new MemberModifiers { Accessibility = Accessibility.Public, IsStatic = true })
        {
            DeclaringType = target,
            ProjectedParameter = slot,
            Getter = new PropertyAccessor(),
        };
        target.TypeParametersList.Add(slot);
        IMistType closing = open ? owner.TypeParametersList[0] : f.Built.Interner.LiftLiteral(integer, 6L);
        var closed = new ConstructedType(target, [closing]);
        var read = BindingFragments.Expression(BindingFragments.Identifier("R"));
        if(inherited)
        {
            owner.BaseType = closed;
        }
        else
        {
            f.Register(new TypeAlias("Alias", "Probe", scope, owner, new TypeAliasDeclarationNode()) { AliasedType = closed });
            var member = BindingFragments.At<MemberAccessSuffixPostfixSuffixNode>();
            member.Name = BindingFragments.Token("R");
            read = BindingFragments.Expression(BindingFragments.Identifier("Alias"), member);
        }

        var value = new RegularExpressionAttributeExpressionNode { Expr = read };
        var applied = BindMarker(f, scope, new PositionalAttributeArgumentAttributeArgumentNode { Value = value });
        var bound = Assert.Single(applied.PositionalArguments);

        if(open)
        {
            _ = Assert.IsType<ErrorExpression>(bound);
            AssertOpenAttributeValueDiagnostic(f);
        }
        else
        {
            Assert.Same(integer, bound.Type);
            Assert.Empty(f.Diagnostics.Admitted);
        }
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

        ProgramModelBuilder.BuildMemberSignatures([suffixed, owner, exact], [], f.Builder)();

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

        ProgramModelBuilder.BuildMemberSignatures([owner, suffixed, target], [], f.Builder)();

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

        ProgramModelBuilder.BuildMemberSignatures(declarations, [], f.Builder)();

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

    private static DeclaredAttribute BindMarker(BindingFragments f, Scope scope, AttributeArgumentNode first, params AttributeArgumentNode[] rest)
    {
        var marker = HandBuiltModel.Class("MarkerAttribute", new ClassType("Attribute", "System", null, null, null));
        _ = GenericDefaultShapes.Constructor(marker);
        _ = GenericDefaultShapes.Constructor(marker, UnknownType.Instance);
        _ = GenericDefaultShapes.Constructor(marker, UnknownType.Instance, UnknownType.Instance);
        f.Register(marker);
        var attribute = new AttributeNode
        {
            Name = BindingFragments.Name("Marker"),
            Arguments = new AttributeArgumentsNode
            {
                ArgList = new AttributeArgumentListNode { AttributeArgument = first, AttributeArguments = [.. rest] },
            },
        };
        var applied = new List<DeclaredAttribute>();
        f.Builder.Attributes.Build([new AttributeListNode { Attribute = attribute }], applied, scope);

        return Assert.Single(applied);
    }

    private static void AssertOpenAttributeValueDiagnostic(BindingFragments f)
    {
        var diagnostic = Assert.Single(f.Diagnostics.Admitted);
        Assert.Same(ProgramModelDiagnostics.DependentValueInAttribute, diagnostic.Descriptor);
        Assert.Equal(new NameValue("N"), Assert.Single(diagnostic.Arguments));
        Assert.Equal(30, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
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