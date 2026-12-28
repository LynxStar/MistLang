using Mist.Generated;
using Mist.ProgramModel.Construction.Resolution;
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

    [Theory]
    [InlineData("Int32")]
    [InlineData("Good")]
    [InlineData("Box", "Int32")]
    [InlineData("String")]
    [InlineData("Bad")]
    [InlineData("Box", "String")]
    public void ConcreteReferencesRecordTheArgumentOnGate(string name, string? item = null)
    {
        var (gate, parameter) = Constrained("Gate");
        IMistType expected;
        TypeArgumentNode argument;
        if(item is not null)
        {
            var box = HandBuiltModel.Struct("Box<>");
            _ = DeclarationFragments.Parameter(box, box.Scope, "T");
            f.Register(box);
            var nested = At<NamedSingleTypeRefSingleTypeRefNode>(40);
            nested.Name = Name(name);
            nested.TypeArgs = new TypeArgumentListNode { TypeArgument = Primitive(item) };
            argument = new TypeReferenceTypeArgumentTypeArgumentNode { Type = new TypeReferenceNode { First = nested } };
            expected = f.Built.Interner.GetOrCreateConstructedType(box, [f.Built.Type(item)]);
        }
        else if(name is "Good" or "Bad")
        {
            expected = HandBuiltModel.Struct(name);
            f.Register(expected);
            argument = TypeArguments(name).TypeArgument;
        }
        else
        {
            expected = f.Built.Type(name);
            argument = Primitive(name);
        }

        var closing = ResolveGate(gate, parameter, new TypeArgumentListNode { TypeArgument = argument });

        Assert.Same(expected, closing.Argument);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(TypeParameterConstraintKind.Struct)]
    [InlineData(TypeParameterConstraintKind.Default)]
    [InlineData(TypeParameterConstraintKind.Stampable)]
    public void OpenReferencesRecordTheParameterWithItsWrittenGuarantee(TypeParameterConstraintKind? kind)
    {
        var (_, parameter) = Constrained("Gate");
        var forward = new ClassType("Forward<>", "Probe", f.Types, null, null);
        var source = DeclarationFragments.Parameter(forward, forward.Scope, "T");
        if(kind is { } guarantee)
        {
            ConstraintNode keyword = guarantee switch
            {
                TypeParameterConstraintKind.Struct => new StructConstraintConstraintNode(),
                TypeParameterConstraintKind.Default => new DefaultConstraintConstraintNode(),
                _ => new StampableConstraintConstraintNode(),
            };
            ResolveConstraints(forward, source, new ConstraintListNode { Constraint = keyword });
            Assert.Equal(guarantee, Assert.Single(source.ConstraintsList).Kind);
        }

        var reference = At<NamedSingleTypeRefSingleTypeRefNode>();
        reference.Name = Name("Gate");
        reference.TypeArgs = TypeArguments("T");
        _ = f.Builder.Resolver.Resolve(reference, new MethodScope(forward.Scope) { IsStatic = true });

        Check(parameter, source, reference);
    }

    [Theory]
    [InlineData("Int32")]
    [InlineData("String")]
    [InlineData("empty")]
    public void ClosedPacksRecordTheWrittenElements(string last)
    {
        var (gate, parameter) = Constrained("Gate");
        MakePack(parameter);
        var arguments = last == "empty"
            ? new TypeArgumentListNode { TypeArgument = new BracketedPackTypeArgumentTypeArgumentNode() }
            : new TypeArgumentListNode { TypeArgument = Primitive("Int32"), TypeArguments = [Primitive(last)] };

        var closing = ResolveGate(gate, parameter, arguments);

        var elements = PackElements(closing);
        if(last == "empty")
        {
            Assert.Empty(elements);
        }
        else
        {
            Assert.Collection(elements,
                first => Assert.Same(f.Built.Type("Int32"), first),
                second => Assert.Same(f.Built.Type(last), second));
        }
    }

    [Theory]
    [InlineData("open")]
    [InlineData("struct")]
    [InlineData("stampable")]
    public void ForwardedPacksRecordTheSpreadParameter(string constraint)
    {
        var (gate, parameter) = Constrained("Gate");
        MakePack(parameter);
        var forward = new ClassType("Forward<>", "Probe", f.Types, null, null);
        var source = DeclarationFragments.Parameter(forward, forward.Scope, "TArgs");
        source.PackKind = TypePackKind.Unbracketed;
        source.Domain = parameter.Domain;
        if(constraint != "open")
        {
            source.ConstraintsList.Add(new KeywordConstraint(constraint == "struct" ? TypeParameterConstraintKind.Struct : TypeParameterConstraintKind.Stampable));
        }

        var spread = At<SpreadSingleTypeRefSingleTypeRefNode>(40);
        spread.Name = Name(source.Name);
        var arguments = new TypeArgumentListNode
        {
            TypeArgument = new TypeReferenceTypeArgumentTypeArgumentNode { Type = new TypeReferenceNode { First = spread } },
        };

        var closing = ResolveGate(gate, parameter, arguments, forward.Scope);

        Assert.Same(source, Assert.IsType<SpreadType>(Assert.Single(PackElements(closing))).Operand);
    }

    [Theory]
    [InlineData("Int32", false)]
    [InlineData("String", false)]
    [InlineData("Int32", true)]
    [InlineData("String", true)]
    public void SiblingConstraintsRecordTheKeyAlongsideTheValue(string key, bool pack)
    {
        var keyed = new AbstractType("IKeyed<>", "Probe", f.Types, null, null);
        _ = DeclarationFragments.Parameter(keyed, keyed.Scope, "K");
        var value = HandBuiltModel.Struct("Value");
        value.BaseAbstractTypes.Add(f.Built.Interner.GetOrCreateConstructedType(keyed, [f.Built.Type("Int32")]));
        f.Register(value);
        f.Register(keyed);
        var gate = new ClassType("Gate<,>", "Probe", f.Types, null, null);
        f.Register(gate);
        var k = DeclarationFragments.Parameter(gate, gate.Scope, "K");
        var v = DeclarationFragments.Parameter(gate, gate.Scope, "V");
        if(pack)
        {
            MakePack(v);
        }

        var bound = At<NamedSingleTypeRefSingleTypeRefNode>(60);
        bound.Name = Name("IKeyed");
        bound.TypeArgs = TypeArguments("K");
        ResolveConstraints(gate, v, new ConstraintListNode
        {
            Constraint = new StampableConstraintConstraintNode(),
            Constraints = [new TypeConstraintConstraintNode { Type = new TypeReferenceNode { First = bound } }],
        });
        Assert.Collection(v.ConstraintsList,
            first => Assert.Equal(TypeParameterConstraintKind.Stampable, first.Kind),
            second => Assert.Same(f.Built.Interner.GetOrCreateConstructedType(keyed, [k]), Assert.IsType<TypeConstraint>(second).ConstraintType));
        var arguments = new TypeArgumentListNode
        {
            TypeArgument = Primitive(key),
            TypeArguments = pack ? [ValueTypeArgument(), ValueTypeArgument()] : [ValueTypeArgument()],
        };

        var closing = ResolveGate(gate, v, arguments);

        Assert.Same(f.Built.Type(key), closing.Closing.Bindings[k]);
        if(pack)
        {
            Assert.Collection(PackElements(closing), first => Assert.Same(value, first), second => Assert.Same(value, second));
        }
        else
        {
            Assert.Same(value, closing.Argument);
        }
    }

    private void ResolveConstraints(ClassType owner, TypeParameter parameter, ConstraintListNode constraints)
    {
        var clause = At<GenericConstraintClauseWhereClauseNode>(50);
        clause.Name = Token(parameter.Name);
        clause.Constraints = constraints;
        new ConstraintResolver(f.Builder, f.Builder.Resolver).ResolveGeneric([clause], owner.TypeParametersList, owner.Scope);
    }

    private void MakePack(TypeParameter parameter)
    {
        var array = f.Built.Type("Array<,>");
        f.Register(array);
        var length = f.Built.Interner.GetOrCreateUnknownValue(f.Built.Type("Int32"));
        parameter.PackKind = TypePackKind.Unbracketed;
        parameter.Domain = f.Built.Interner.GetOrCreateConstructedType(array, [f.Built.Type("Type"), length]);
    }

    private static TypeArgumentNode Primitive(string name)
    {
        var primitive = new PrimitiveSingleTypeRefSingleTypeRefNode
        {
            PrimitiveType = name == "Int32" ? new IntTypePrimitiveTypeNode() : new StringTypePrimitiveTypeNode(),
        };
        return new TypeReferenceTypeArgumentTypeArgumentNode { Type = new TypeReferenceNode { First = primitive } };
    }

    private static TypeArgumentNode ValueTypeArgument()
    {
        return new TypeReferenceTypeArgumentTypeArgumentNode { Type = TypeName("Value") };
    }

    private static IReadOnlyList<IMistType> PackElements(TypeArgumentClosing closing)
    {
        return Assert.IsType<TypePackValue>(Assert.IsType<LiftedType>(closing.Argument).Value).Elements;
    }

    private TypeArgumentClosing ResolveGate(MemberType gate, TypeParameter parameter, TypeArgumentListNode arguments, Scope? scope = null)
    {
        var reference = At<NamedSingleTypeRefSingleTypeRefNode>();
        reference.Name = Name("Gate");
        reference.TypeArgs = arguments;
        var resolved = Assert.IsType<ConstructedType>(f.Builder.Resolver.Resolve(reference, scope ?? f.Scope));

        Assert.Empty(f.Diagnostics.Admitted);
        Assert.Same(gate, resolved.Definition);
        var closing = Assert.Single(f.Built.Model.ConstructorConstraintClosures.Closings, entry => entry.Parameter == parameter);
        Assert.Same(reference, closing.Node);
        Assert.Same(resolved.TypeArguments[parameter.Ordinal], closing.Argument);
        Assert.Same(closing.Argument, closing.Closing.Bindings[parameter]);
        return closing;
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