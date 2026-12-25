using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Construction;

[Trait("Tier", "2")]
public sealed class CopyingMemberTests
{
    private readonly BindingFragments f = new();
    private readonly ClassType ordinary = new("Reader<>", "Probe", new Scope(null), null, null);
    private readonly ClassType admitting = new("Keeper<>", "Probe", new Scope(null), null, null);

    public CopyingMemberTests()
    {
        ordinary.TypeParametersList.Add(new TypeParameter("U", 0, ordinary.Scope, ordinary));
        var held = new TypeParameter("U", 0, admitting.Scope, admitting);
        held.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Owned));
        admitting.TypeParametersList.Add(held);
        foreach(var definition in new[] { ordinary, admitting })
        {
            f.Types.DeclareTopLevelType(definition.Name, definition);
        }
    }

    [Theory]
    [InlineData("a parameter closing an ordinary generic", true)]
    [InlineData("a parameter closing a generic that admits an owned element", false)]
    [InlineData("a parameter of the element", false)]
    [InlineData("an ordinary array result", true)]
    [InlineData("an owned array result", false)]
    [InlineData("a call to a copying method", true)]
    [InlineData("a call to another method", false)]
    [InlineData("an ordinary closing under its own condition", false)]
    public void AMemberNeedsACopyOnlyWhereItUsesTheElementAsAnOrdinaryValue(string shape, bool expected)
    {
        var member = Method("Probed", shape switch
        {
            "a parameter closing an ordinary generic" => Closing("Reader"),
            "a parameter closing a generic that admits an owned element" => Closing("Keeper"),
            "an ordinary closing under its own condition" => Closing("Reader"),
            "a parameter of the element" => BindingFragments.TypeName("T"),
            _ => null,
        });
        if(shape.Contains("array result", StringComparison.Ordinal))
        {
            var result = new NamedSingleTypeRefSingleTypeRefNode { Name = BindingFragments.Name("T"), ArrayRank = new UnsizedArrayRankArrayRankSuffixNode() };
            member.ReturnType = new TypeReferenceNode { First = result };
            member.ReturnOwnership = shape.Contains("owned", StringComparison.Ordinal) ? new OwnedSpecifierOwnershipSpecifierNode() : null;
        }
        else if(shape.Contains("call", StringComparison.Ordinal))
        {
            member.Body = Calls(shape == "a call to a copying method" ? "Copying" : "Plain");
        }
        else if(shape.Contains("condition", StringComparison.Ordinal))
        {
            member.Constraints = Owned();
        }

        var holder = Holder(OwnershipKind.Unrestricted, false, member, Method("Copying", Closing("Reader")), Method("Plain", null));

        Assert.Equal(expected, CopyingMembers.NeedsCopy(holder, member, f.Builder.Resolver));
    }

    [Theory]
    [InlineData(OwnershipKind.Unrestricted, false, nameof(CopyAccess.Always))]
    [InlineData(OwnershipKind.Owned, true, nameof(CopyAccess.WhereCopied))]
    [InlineData(OwnershipKind.Owned, false, nameof(CopyAccess.Never))]
    [InlineData(OwnershipKind.Borrowed, false, nameof(CopyAccess.Never))]
    [InlineData(OwnershipKind.Frozen, false, nameof(CopyAccess.Never))]
    public void AProjectionOffersACopyingMethodAsItsElementAllows(OwnershipKind mode, bool undisciplined, string expected)
    {
        var copying = Method("Copying", Closing("Reader"));
        var holder = Holder(mode, undisciplined, copying);

        Resolve(copying, holder);

        Assert.Equal(expected, CopyingMembers.Access(holder, copying, f.Builder.Resolver).ToString());
        if(expected == nameof(CopyAccess.Never))
        {
            Assert.Empty(holder.MethodsList);
            return;
        }

        var method = Assert.Single(holder.MethodsList);
        var closed = Assert.IsType<ConstructedType>(Assert.Single(method.ParametersList).Type);
        if(expected == nameof(CopyAccess.Always))
        {
            Assert.Empty(method.EnclosingConditions);
            Assert.Same(holder.DisciplineSlot, Assert.Single(closed.TypeArguments));
        }
        else
        {
            Assert.Same(holder.CopiedSlot, Assert.Single(method.EnclosingConditions));
            Assert.Same(holder.CopiedSlot, Assert.Single(closed.TypeArguments));
        }

        Assert.Empty(f.Diagnostics.ToImmutableArray());
    }

    [Theory]
    [InlineData("int", true)]
    [InlineData("owned class", false)]
    [InlineData("linear class", false)]
    public void AnOwnedProjectionConformsOnlyWhereItsElementCanBeCopied(string element, bool expected)
    {
        var shapes = new OwnedTypeArgumentShapes();
        var holder = Holder(OwnershipKind.Owned, true);
        var copied = CopyingMembers.CopiedSlot(holder);
        var argument = element switch
        {
            "int" => shapes.Int32,
            "owned class" => (IMistType)shapes.Engine,
            _ => shapes.Token,
        };
        var closing = TypeSubstitution.ForParameters([holder.DisciplineSlot!], [argument]);

        Assert.Equal(expected, CopyingMembers.Conforms(holder, new ConstructedType(ordinary, [copied]), closing));
        Assert.True(CopyingMembers.Conforms(holder, new ConstructedType(ordinary, [holder.DisciplineSlot!]), closing));
    }

    private void Resolve(MethodDeclarationNode declaration, ClassType host)
    {
        var resolver = f.Builder.Resolver;
        var parameters = new ParameterBuilder(resolver, f.Builder.Attributes, f.Diagnostics);
        new MethodBuilder(f.Builder, resolver, new DelegateResolver(f.Builder, parameters, resolver), new ConstraintResolver(f.Builder, resolver)).Resolve(declaration, host);
    }

    private ClassType Holder(OwnershipKind mode, bool undisciplined, params MethodDeclarationNode[] methods)
    {
        var body = new TypeBodyDeclarationNode
        {
            Keyword = new ClassKeywordTypeKeywordNode(),
            Name = BindingFragments.Token("Rack"),
            Members = [.. methods.Select(method => new MethodMemberMemberDeclarationNode { Method = method })],
        };
        var holder = new ClassType("Rack<>", "Probe", f.Types, null, new BodyTypeTypeDeclarationNode { TypeBody = body })
        { ProjectionMode = mode, IsUndisciplinedProjection = undisciplined };
        holder.TypeParametersList.Add(new TypeParameter("T", 0, holder.Scope, holder) { ProjectedOwnership = mode });
        return holder;
    }

    private static MethodDeclarationNode Method(string name, TypeReferenceNode? parameter)
    {
        var method = BindingFragments.At<MethodDeclarationNode>();
        method.Modifiers = [new PublicModifierModifierNode()];
        method.ReturnType = BindingFragments.TypeName("Int32");
        method.Name = BindingFragments.Token(name);
        method.Parameters = parameter is null ? null : new ParameterListNode { Parameter = new ParameterNode { Type = parameter, Name = BindingFragments.Token("given") } };
        method.Body = new CallableBlockBodyCallableBodyNode { Block = new BlockNode() };
        return method;
    }

    private static CallableBlockBodyCallableBodyNode Calls(string name)
    {
        var arguments = name == "Plain" ? null : new ArgumentListNode { Argument = new ValueArgumentArgumentNode { Expression = BindingFragments.Expression(BindingFragments.Identifier("given")) } };
        var call = BindingFragments.Expression(BindingFragments.Identifier(name), new InvocationSuffixPostfixSuffixNode { Arguments = arguments });
        return new CallableBlockBodyCallableBodyNode { Block = new BlockNode { Statements = [new ExpressionStatementStatementNode { ExpressionStatement = new ExpressionStatementNode { Expression = call } }] } };
    }

    private static TypeReferenceNode Closing(string generic)
    {
        return new TypeReferenceNode { First = new NamedSingleTypeRefSingleTypeRefNode { Name = BindingFragments.Name(generic), TypeArgs = Arguments() } };
    }

    private static TypeArgumentListNode Arguments()
    {
        return new TypeArgumentListNode { TypeArgument = new TypeReferenceTypeArgumentTypeArgumentNode { Type = BindingFragments.TypeName("T") } };
    }

    private static ImmutableArray<WhereClauseNode> Owned()
    {
        return [new GenericConstraintClauseWhereClauseNode
        {
            Name = BindingFragments.Token("T"),
            Constraints = new ConstraintListNode { Constraint = new OwnedConstraintConstraintNode() },
        }];
    }
}