using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class TypeParameterConstructionClosingTests
{
    [Theory]
    [InlineData("default")]
    [InlineData("target-default")]
    [InlineData("parameterless")]
    [InlineData("parameterized")]
    public void BindingRecordsOneConstructionDependencyInItsScope(string kind)
    {
        var f = new BindingFragments();
        var integer = f.Built.Type("Int32");
        var scope = new MethodScope(f.Types);
        var parameter = new TypeParameter("T", 0, scope, null);
        scope.DeclareType("T", parameter);
        var empty = new ConstructorConstraint([]);
        var integerConstructor = new ConstructorConstraint([integer]);
        parameter.ConstraintsList.AddRange([empty, integerConstructor, new ConstructorConstraint([f.Built.Type("String")])]);
        var binding = new BindingContext(new BodyScope(scope), returnType: null);
        binding.Scope.DeclareLocal(new LocalVariable("value", integer), HandBuiltModel.Node(), f.Diagnostics);

        PrimaryNode primary;
        if(kind == "default")
        {
            var fallback = BindingFragments.At<DefaultExpressionPrimaryNode>();
            fallback.Type = BindingFragments.TypeName("T");
            primary = fallback;
        }
        else if(kind == "target-default")
        {
            primary = BindingFragments.At<DefaultLiteralExpressionPrimaryNode>();
        }
        else
        {
            var creation = BindingFragments.At<ObjectCreationExpressionPrimaryNode>();
            creation.Type = BindingFragments.Name("T");
            creation.Arguments = kind == "parameterless" ? null : BindingFragments.Arguments(BindingFragments.Expression(BindingFragments.Identifier("value")));
            primary = creation;
        }

        using(binding.PushTargetType(parameter))
        {
            var result = PostfixBinder.BindPostfix(new PostfixNode { Target = primary }, binding, f.Builder);
            Assert.Same(parameter, result.Type);
        }

        var dependency = Assert.Single(f.Built.Model.ConstructorConstraintClosures.ConstructionDependencies);
        Assert.Same(parameter, dependency.Type);
        Assert.Same(primary, dependency.Node);
        Assert.Same(binding.Scope, dependency.BoundIn);
        Assert.Same(kind switch
        {
            "parameterless" => empty.ParameterTypes,
            "parameterized" => integerConstructor.ParameterTypes,
            _ => null,
        }, dependency.Signature);
        if(kind is "default" or "target-default")
        {
            Assert.Null(dependency.ArgumentTypes);
        }
    }

    [Fact]
    public void AStorageDefaultRecordsTheOmittedSlotsDependency()
    {
        var f = new BindingFragments();
        var owner = new ClassType("Holder<>", "Probe", f.Types, null, null);
        var parameter = DeclarationFragments.Parameter(owner, owner.Scope, "T");
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        var omitted = new Field("Missing", parameter, OwnershipKind.Unrestricted, DeclarationFragments.Public)
        {
            DeclaringType = owner,
            DeclarationNode = HandBuiltModel.Node(30),
        };
        var assigned = new Field("Present", parameter, OwnershipKind.Unrestricted, DeclarationFragments.Public)
        {
            DeclaringType = owner,
            Initializer = new ErrorExpression(HandBuiltModel.Node(40)),
        };
        owner.FieldsList.AddRange([omitted, assigned]);

        MemberBinder.BindAll([owner], f.Builder);

        var dependency = Assert.Single(f.Built.Model.ConstructorConstraintClosures.ConstructionDependencies);
        Assert.Same(parameter, dependency.Type);
        Assert.Same(omitted.DeclarationNode, dependency.Node);
        Assert.Same(owner.DefaultInitializers, dependency.BoundIn);
        Assert.Null(dependency.ArgumentTypes);
    }

    [Fact]
    public void ATakeRecordsTheDefaultDependencyForItsReplacement()
    {
        var f = new BindingFragments();
        var parameter = new TypeParameter("T", 0, f.Scope, null);
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Default));
        _ = f.Local("value", parameter);
        var expression = (AssignmentFormExpressionNode)BindingFragments.Expression(BindingFragments.Identifier("value"));
        var take = BindingFragments.At<InferredTakeDeclarationTakeDeclarationStatementNode>();
        take.Name = BindingFragments.Token("taken");
        take.Source = expression.Assignment.Target;

        var statement = ExchangeBinder.BindDeclaration(take, f.Binding, f.Builder);

        var replace = Assert.IsType<ReplaceExpression>(statement.Initializer);
        _ = Assert.IsType<DefaultExpression>(replace.Value);
        var dependency = Assert.Single(f.Built.Model.ConstructorConstraintClosures.ConstructionDependencies);
        Assert.Same(parameter, dependency.Type);
        Assert.Same(take.Source, dependency.Node);
        Assert.Same(f.Scope, dependency.BoundIn);
    }
}