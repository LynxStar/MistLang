using Mist.Generated;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Mist.Tests.Helpers;

using static Mist.Tests.Helpers.BindingFragments;

namespace Mist.Tests.Semantics;

[Trait("Tier", "2")]
public sealed class StampableClosingTests
{
    private readonly BindingFragments f = new();

    [Theory]
    [InlineData("Alias", "reference", "Int32")]
    [InlineData("Alias", "reference", "String")]
    [InlineData("Alias", "new", "Int32")]
    [InlineData("Alias", "new", "String")]
    [InlineData("Alias", "static", "Int32")]
    [InlineData("Alias", "static", "String")]
    [InlineData("Alias", "literal", "Int32")]
    [InlineData("Alias", "literal", "String")]
    [InlineData("Gate", "literal", "Int32")]
    [InlineData("Gate", "literal", "String")]
    [InlineData("Gate", "static", "Int32")]
    [InlineData("Gate", "static", "String")]
    public void EachTypeUseRecordsTheConstrainedArgument(string name, string form, string argument)
    {
        var (owner, parameter) = Constrained(name);
        var count = Static(owner, "Count", f.Built.Type("Int32"));
        var args = TypeArguments(argument);
        Storm.Runtime.SyntaxNode anchor;
        switch(form)
        {
            case "reference":
                var reference = At<NamedSingleTypeRefSingleTypeRefNode>();
                reference.Name = Name(name);
                reference.TypeArgs = args;
                anchor = reference;
                _ = f.Builder.Resolver.Resolve(reference, f.Scope);
                break;
            case "new":
                var creation = At<ObjectCreationExpressionPrimaryNode>();
                creation.Type = Name(name);
                creation.TypeArgs = args;
                creation.Arguments = Arguments(Value(argument));
                anchor = creation;
                _ = Assert.IsType<NewExpression>(f.Bind(creation));
                break;
            case "static":
                var call = At<GenericTypeMemberAccessExpressionPrimaryNode>();
                call.Type = Name(name);
                call.TypeArgs = args;
                call.Member = Token("Count");
                anchor = call;
                Assert.Same(count, Assert.IsType<InvocationExpression>(f.Bind(call, At<InvocationSuffixPostfixSuffixNode>(44))).Method);
                break;
            default:
                var literal = At<GenericNameExpressionPrimaryNode>();
                literal.Name = Token(name);
                literal.TypeArgs = args;
                anchor = literal;
                _ = Assert.IsType<TypeLiteralExpression>(f.Bind(literal));
                break;
        }

        Check(parameter, f.Built.Type(argument), anchor);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpenAliasesRecordTheTargetParameter(bool constrained)
    {
        var (_, parameter) = Constrained("Gate");
        var alias = new TypeAlias("Alias<>", "Probe", f.Types, null, new());
        var argument = new TypeParameter("T", 0, alias.Scope, alias);
        alias.TypeParametersList.Add(argument);
        if(constrained)
        {
            argument.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        }

        var reference = At<NamedSingleTypeRefSingleTypeRefNode>();
        reference.Name = Name("Gate");
        reference.TypeArgs = TypeArguments("T");
        alias.AliasedType = f.Builder.Resolver.Resolve(reference, alias.Scope);

        Check(parameter, argument, reference);
    }

    [Theory]
    [InlineData("Int32")]
    [InlineData("String")]
    [InlineData("open")]
    [InlineData("struct")]
    [InlineData("stampable")]
    public void CallsRecordInferredAndForwardedArguments(string shape)
    {
        var use = new ClassType("Use", "Probe", f.Types, null, null);
        var need = Static(use, "Need", f.Built.Type("Void"));
        var parameter = Parameter(need, "T");
        parameter.DeclaringMethod = need;
        parameter.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        var caller = Static(use, "Forward", f.Built.Type("Void"));
        var scope = Assert.IsType<MethodScope>(caller.Scope);
        f.Binding.Scope = new BodyScope(scope);
        if(shape is "Int32" or "String")
        {
            need.ParametersList.Add(new Parameter("value", parameter));
            var call = At<InvocationSuffixPostfixSuffixNode>();
            call.Arguments = Arguments(Value(shape));

            Assert.Same(need, Assert.IsType<InvocationExpression>(f.Bind(Identifier("Need"), call)).Method);
            Check(parameter, f.Built.Type(shape), call);
        }
        else
        {
            var argument = Parameter(caller, "T");
            argument.DeclaringMethod = caller;
            if(shape != "open")
            {
                argument.ConstraintsList.Add(new KeywordConstraint(shape == "struct" ? TypeParameterConstraintKind.Struct : TypeParameterConstraintKind.Stampable));
            }

            scope.DeclareType("T", argument);
            var call = At<GenericInvocationExpressionPrimaryNode>();
            call.Name = Token("Need");
            call.TypeArgs = TypeArguments("T");

            Assert.Same(need, Assert.IsType<InvocationExpression>(f.Bind(call)).Method);
            Check(parameter, argument, call);
        }
    }

    private (MemberType Owner, TypeParameter Required) Constrained(string name)
    {
        MemberType owner = name == "Gate" ? HandBuiltModel.Class("Gate<>") : HandBuiltModel.Struct("Box<>");
        var item = new TypeParameter("T", 0, owner.Scope, owner);
        owner.TypeParametersList.Add(item);
        f.Register(owner);
        var required = item;
        if(name == "Alias")
        {
            var box = Assert.IsType<StructType>(owner);
            box.ConstructorsList.Add(new Constructor("Box", box, [new Parameter("item", item)], DeclarationFragments.Public)
            {
                DeclaringType = box,
                Scope = new MethodScope(box.Scope),
            });
            var alias = new TypeAlias("Alias<>", "Probe", f.Types, null, new());
            required = new TypeParameter("T", 0, alias.Scope, alias);
            alias.TypeParametersList.Add(required);
            alias.AliasedType = new ConstructedType(box, [required]);
            f.Register(alias);
        }

        required.ConstraintsList.Add(new KeywordConstraint(TypeParameterConstraintKind.Stampable));
        return (owner, required);
    }

    private static Method Static(MemberType owner, string name, IMistType result)
    {
        var method = new Method(name, result, [], DeclarationFragments.Public with { IsStatic = true })
        {
            DeclaringType = owner,
            Scope = new MethodScope(owner.Scope) { IsStatic = true },
        };
        owner.MethodsList.Add(method);
        return method;
    }

    private static ExpressionNode Value(string argument)
    {
        return argument == "Int32" ? Expression(new IntegerLiteralExpressionPrimaryNode { IntegerLiteral = Token("1") })
            : Expression(new StringLiteralExpressionPrimaryNode { StringLiteral = Token("\"x\"") });
    }

    private void Check(TypeParameter parameter, IMistType argument, Storm.Runtime.SyntaxNode node)
    {
        Assert.Empty(f.Diagnostics.Admitted);
        var registry = f.Built.Model.ConstructorConstraintClosures;
        var closing = Assert.Single(argument is TypeParameter ? registry.OpenClosings : registry.Closings, entry => entry.Parameter == parameter);
        Assert.Same(argument, closing.Argument);
        Assert.Same(node, closing.Node);
        Assert.Same(argument, closing.Closing.Bindings[parameter]);
    }
}