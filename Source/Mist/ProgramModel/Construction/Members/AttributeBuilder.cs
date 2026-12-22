using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Members;

/// <summary>
/// <para>
/// BRACKET GROUPING IS DELIBERATELY NOT PRESERVED. <c>[A, B]</c> and <c>[A][B]</c> apply the same two
/// attributes, so the model records what the author meant, not how they typed it.
/// </para>
/// <para>
/// THE SUFFIX CONVENTION IS A FILTER, NOT A FALLBACK. <c>[Range(0, 100)]</c> must reach
/// <c>RangeAttribute</c> even though <c>Range</c> also resolves, to the slicing struct. Stopping at the
/// first hit binds that struct unseen: C# applies the filter to the emitted name and binds the
/// attribute the author meant, so only the model is wrong and nothing downstream says so.
/// </para>
/// </summary>
internal sealed class AttributeBuilder(BuilderContext context)
{
    private const string ConventionSuffix = "Attribute";
    private const string AttributeBaseName = "System.Attribute";

    private sealed record PendingAttribute(AttributeNode Node, List<DeclaredAttribute> Target, Scope Scope, IMistType? Definition);

    private List<PendingAttribute>? deferred;

    public Action Defer(Action buildDeclarations)
    {
        var pending = new List<PendingAttribute>();
        var previous = deferred;
        deferred = pending;
        try
        {
            buildDeclarations();
        }
        finally
        {
            deferred = previous;
        }

        return () =>
        {
            foreach(var (node, target, scope, definition) in pending)
            {
                target.Add(Resolve(node, scope, definition));
            }
        };
    }

    public void Build(ImmutableArray<AttributeListNode> lists, List<DeclaredAttribute> target, Scope scope)
    {
        if(lists.IsDefaultOrEmpty)
        {
            return;
        }

        foreach(var list in lists)
        {
            foreach(var attribute in AllAttributes(list))
            {
                if(deferred is { } pending)
                {
                    // A verified binding survives a later declaration completing a competing base chain.
                    var definition = FindAttributeDefinition(attribute, scope, allowFallback: false);
                    pending.Add(new PendingAttribute(attribute, target, scope, definition));
                }
                else
                {
                    target.Add(Resolve(attribute, scope, definition: null));
                }
            }
        }
    }

    private static IEnumerable<AttributeNode> AllAttributes(AttributeListNode list)
    {
        yield return list.Attribute;

        foreach(var attribute in list.Attributes)
        {
            yield return attribute;
        }
    }

    private static IEnumerable<AttributeArgumentNode> AllArguments(AttributeArgumentListNode list)
    {
        yield return list.AttributeArgument;

        foreach(var argument in list.AttributeArguments)
        {
            yield return argument;
        }
    }

    private DeclaredAttribute Resolve(AttributeNode node, Scope scope, IMistType? definition)
    {
        var metadataScope = new AttributeScope(scope);
        var attributeType = ResolveAttributeType(node, metadataScope, definition);
        if(context.Resolver.RefuseOpenAttributeType(attributeType, metadataScope, node.Name))
        {
            attributeType = ErrorType.Instance;
        }

        var flags = new AttributeFlags(attributeType, metadataScope, context);
        var positional = new List<Expression>();
        var named = new List<(string, Expression)>();

        if(node.Arguments?.ArgList is { } argumentList)
        {
            foreach(var argument in AllArguments(argumentList))
            {
                switch(argument)
                {
                    case NamedAttributeArgumentAttributeArgumentNode namedArgument:
                        named.Add((namedArgument.Name.Lexeme, BindNamed(namedArgument, flags, metadataScope)));
                        break;
                    case PositionalAttributeArgumentAttributeArgumentNode positionalArgument:
                        positional.Add(Literal(positionalArgument.Value) is { } literal
                            ? new UnboundContextualExpression(literal)
                            : BindValue(positionalArgument.Value, metadataScope));
                        break;
                }
            }
        }

        var expected = flags.Positional(positional);
        var settled = positional.Select((argument, i) => argument is UnboundContextualExpression literal
            ? BindOrdinary(literal.Syntax, metadataScope, expected[i])
            : argument).ToList();

        foreach(var argument in settled.Concat(named.Select(entry => entry.Item2)))
        {
            flags.RequireMembers(argument);
        }

        return new DeclaredAttribute(node, attributeType, settled, named);
    }

    private IMistType ResolveAttributeType(AttributeNode node, Scope scope, IMistType? definition)
    {
        definition ??= FindAttributeDefinition(node, scope, allowFallback: true);
        if(definition is null)
        {
            var writtenName = WithArity(QualifiedNameHelper.Build(node.Name), node.TypeArgs);
            return context.Resolver.ResolveNamedType(writtenName, scope, node.Name);
        }

        context.ProgramModel.TypeNamings.Record(definition, scope, node);

        if(definition is TypeAlias alias)
        {
            return context.Resolver.ExpandAlias(alias, node.TypeArgs, scope, node);
        }

        if(node.TypeArgs is null)
        {
            return definition;
        }

        var typeArguments = context.Resolver.ResolveTypeArguments(node.TypeArgs, scope, definition);
        return context.ProgramModel.TypeInterner.GetOrCreateConstructedType(definition, typeArguments);
    }

    private static IMistType? FindAttributeDefinition(AttributeNode node, Scope scope, bool allowFallback)
    {
        var name = QualifiedNameHelper.Build(node.Name);
        var written = ProbeWithoutReporting(WithArity(name, node.TypeArgs), scope);
        var suffixed = ProbeWithoutReporting(WithArity(name + ConventionSuffix, node.TypeArgs), scope);
        var writtenIsValue = ScopeResolver.IsDependentValue(written);
        var writtenType = writtenIsValue ? null : written?.Type;
        var suffixedType = ScopeResolver.IsDependentValue(suffixed) ? null : suffixed?.Type;

        if(DerivesFromAttribute(writtenType))
        {
            return writtenType;
        }

        if(DerivesFromAttribute(suffixedType))
        {
            return suffixedType;
        }

        return allowFallback && !writtenIsValue ? writtenType ?? suffixedType : null;
    }

    private static bool DerivesFromAttribute(IMistType? type)
    {
        var visited = new HashSet<IMistType>();
        while(type is not null && visited.Add(type))
        {
            if(type is ClassType { FullyQualifiedName: AttributeBaseName })
            {
                return true;
            }

            type = type switch
            {
                TypeAlias alias => alias.AliasedType,
                ConstructedType constructed => constructed.Definition,
                ClassType current => current.BaseType,
                _ => null,
            };
        }

        return false;
    }

    private static string WithArity(string name, TypeArgumentListNode? arguments)
    {
        return arguments is null ? name : ScopeResolver.BuildArityName(name, 1 + arguments.TypeArguments.Length);
    }

    private static TypeResult? ProbeWithoutReporting(string name, Scope scope)
    {
        return scope.Lookup(new LookupRequest(name, MemberVisibility.None, LocationNode: null)) as TypeResult;
    }

    private Expression BindNamed(NamedAttributeArgumentAttributeArgumentNode argument, AttributeFlags flags, Scope scope)
    {
        return Literal(argument.Value) is { } literal
            ? BindOrdinary(literal, scope, flags.Named(argument.Name.Lexeme))
            : BindValue(argument.Value, scope);
    }

    private static ExpressionNode? Literal(AttributeExpressionNode value)
    {
        return value is RegularExpressionAttributeExpressionNode { Expr: var written } && FlagsBinder.Literal(written) is not null ? written : null;
    }

    private Expression BindValue(AttributeExpressionNode value, Scope scope)
    {
        return value switch
        {
            GenericTypeLiteralExpressionAttributeExpressionNode generic => BindGenericTypeLiteral(generic, scope),
            RegularExpressionAttributeExpressionNode regular => BindOrdinary(regular.Expr, scope),
            _ => new ErrorExpression(value),
        };
    }

    private Expression BindGenericTypeLiteral(
        GenericTypeLiteralExpressionAttributeExpressionNode node, Scope scope)
    {
        var referenced = context.Resolver.ResolveNamed(node.Name, node.TypeArgs, scope, node);

        return referenced is ErrorType
            ? new ErrorExpression(node)
            : TypeNameValues.Literal(node, referenced, scope, context);
    }

    private Expression BindOrdinary(ExpressionNode node, Scope scope, IMistType? expected = null)
    {
        var bindingContext = new BindingContext(new BodyScope(new InitializerScope(scope)), returnType: null);

        using(bindingContext.PushTargetType(expected))
        {
            return ExpressionBinder.BindExpression(node, bindingContext, context);
        }
    }
}