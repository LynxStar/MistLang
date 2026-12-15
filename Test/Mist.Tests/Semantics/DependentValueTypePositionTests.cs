using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class DependentValueTypePositionTests
{
    [Theory]
    [InlineData("bare")]
    [InlineData("binding")]
    [InlineData("property")]
    public void TypePatternsRefuseADependentValueAtItsName(string form)
    {
        var f = new BindingFragments();
        _ = DeclareDependent(f);
        var name = WrittenName();
        PrimaryPatternNode primary = form switch
        {
            "bare" => new BareTypePatternPrimaryPatternNode { Type = new TypeReferenceNode { First = name } },
            "binding" => new TypePatternPrimaryPatternNode { Type = new TypeReferenceNode { First = name }, Name = BindingFragments.Token("value") },
            _ => new PropertyPatternPrimaryPatternNode { TypeName = name.Name },
        };
        var syntax = new PatternNode
        {
            OrPattern = new OrPatternNode
            {
                Left = new AndPatternNode { Left = new DirectPatternUnaryPatternNode { Primary = primary } },
            },
        };

        var bound = PatternBinder.Bind(syntax, f.Built.Type("Int32"), f.Binding, f.Builder);

        Assert.NotNull(bound);
        Assert.True(bound.IsFailed);
        Assert.Same(ErrorType.Instance, bound.NarrowedType);
        AssertRefused(f);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADependentValueIsAdmittedOnlyInADependentSlotOfAnOptionalGenericType(bool dependent)
    {
        var f = new BindingFragments();
        var value = DeclareDependent(f);
        var box = HandBuiltModel.Class("Box<>");
        box.TypeParametersList.Add(new TypeParameter("Slot", 0, box.Scope, box)
        {
            IsDependent = dependent,
            Domain = dependent ? f.Built.Type("Int32") : f.Built.Type("Type"),
        });
        f.Register(box);
        var reference = new TypeReferenceNode
        {
            First = new NamedSingleTypeRefSingleTypeRefNode
            {
                Name = BindingFragments.Name("Box"),
                TypeArgs = WrittenArguments(),
                Optional = BindingFragments.Token("?"),
            },
        };

        var bound = f.Builder.Resolver.ResolveWithFailure(reference, f.Types);

        Assert.Equal(!dependent, bound.IsFailed);
        if(dependent)
        {
            var union = Assert.IsType<UnionType>(bound.Type);
            var closed = Assert.Single(union.Constituents.OfType<ConstructedType>());
            Assert.Same(value, Assert.Single(closed.TypeArguments));
            Assert.Empty(f.Diagnostics.Admitted);
        }
        else
        {
            AssertRefused(f);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStatedMethodArgumentForwardsADependentValueOnlyToADependentSlot(bool dependent)
    {
        var f = new BindingFragments();
        var value = DeclareDependent(f);
        var method = f.Function("Read", f.Built.Type("Int32"));
        var slot = BindingFragments.Parameter(method, "Slot");
        slot.IsDependent = dependent;
        slot.Domain = f.Built.Type(dependent ? "Int32" : "Type");
        var node = BindingFragments.At<GenericMethodGroupSuffixPostfixSuffixNode>();
        var group = new MethodGroupExpression(node, null, method.Name, [method], null);

        var bound = Assert.IsType<MethodGroupExpression>(
            StatedMethodArguments.Bind(group, WrittenArguments(), method.Name, node, f.Binding, f.Builder));

        Assert.NotNull(bound.StatedTypeArguments);
        if(dependent)
        {
            Assert.Same(value, Assert.Single(bound.StatedTypeArguments));
            Assert.Empty(Assert.Single(bound.StatedPerCandidate!).Value.Captures);
            Assert.Empty(f.Diagnostics.Admitted);
        }
        else
        {
            Assert.Same(ErrorType.Instance, Assert.Single(bound.StatedTypeArguments));
            AssertRefused(f);
        }
    }

    [Fact]
    public void AClosedDependentSlotStillNamesAValue()
    {
        var f = new BindingFragments();
        var owner = HandBuiltModel.Class("Owner<>");
        var integer = f.Built.Type("Int32");
        owner.TypeParametersList.Add(new TypeParameter("N", 0, owner.Scope, owner) { IsDependent = true, Domain = integer });
        var literal = f.Built.Interner.LiftLiteral(integer, 6L);
        var closed = new ConstructionScope(f.Types, new ConstructedType(owner, [literal]));

        var bound = f.Builder.Resolver.ResolveWithFailure(WrittenName(), closed);
        var arguments = f.Builder.Resolver.ResolveTypeArguments(WrittenArguments(), closed, owner);

        Assert.True(bound.IsFailed);
        Assert.Same(ErrorType.Instance, bound.Type);
        AssertRefused(f);
        Assert.Same(literal, Assert.Single(arguments));
    }

    private static TypeParameter DeclareDependent(BindingFragments f)
    {
        var value = new TypeParameter("N", 0, f.Types, null) { IsDependent = true, Domain = f.Built.Type("Int32") };
        f.Register(value);
        return value;
    }

    private static TypeArgumentListNode WrittenArguments()
    {
        return new TypeArgumentListNode
        {
            TypeArgument = new TypeReferenceTypeArgumentTypeArgumentNode { Type = new TypeReferenceNode { First = WrittenName() } },
        };
    }

    private static NamedSingleTypeRefSingleTypeRefNode WrittenName()
    {
        var node = BindingFragments.At<NamedSingleTypeRefSingleTypeRefNode>(18);
        node.Name = BindingFragments.At<QualifiedIdentifierNode>(18);
        node.Name.IDENTIFIER = BindingFragments.Token("N");
        return node;
    }

    private static void AssertRefused(BindingFragments f)
    {
        var diagnostic = Assert.Single(f.Diagnostics.Admitted);
        Assert.Same(ProgramModelDiagnostics.DependentValueUsedAsType, diagnostic.Descriptor);
        Assert.Equal(new NameValue("N"), Assert.Single(diagnostic.Arguments));
        Assert.Equal(18, Assert.IsType<SourceRange>(diagnostic.Location).Offset);
    }
}