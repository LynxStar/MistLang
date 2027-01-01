using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Content;

internal enum DestinationKind
{
    SwitchArm,
    CoalesceRight,
    ArrayElement,
    FlagElement,
    LambdaResult,
    WithBlock,
    Initializer,
    Getter,
    DefaultValue,
}

internal readonly record struct ValueDestination(Expression Value, IMistType Type, DestinationKind Kind, SyntaxNode? DeclarationSite = null, bool IsTargetTyped = false)
{
    public static IEnumerable<ValueDestination> Of(object node)
    {
        return node switch
        {
            SwitchExpression switched => switched.Arms.Select(arm => new ValueDestination(arm.Result, switched.Type, DestinationKind.SwitchArm)),
            CoalesceExpression coalesce => [new(coalesce.Right, coalesce.Type, DestinationKind.CoalesceRight)],
            ArrayLiteralExpression literal => literal.Elements.Select(element =>
                new ValueDestination(element, literal.ElementType, DestinationKind.ArrayElement, IsTargetTyped: literal.IsTargetTyped)),
            FlagsLiteralExpression flags => flags.Elements.Select(element => new ValueDestination(element, flags.Type, DestinationKind.FlagElement)),
            LambdaExpression { Result: { } result } lambda when ResultTarget(lambda) is { } type => [new(result, type, DestinationKind.LambdaResult)],
            WithBlockStatement ambient when !ReferenceEquals(ambient.KeyType, ambient.Value.Type) => [Ambient(ambient)],
            _ => [],
        };
    }

    public static ValueDestination Ambient(WithBlockStatement ambient)
    {
        return new(ambient.Value, ambient.KeyType, DestinationKind.WithBlock, ambient.DeclarationNode);
    }

    private static IMistType? ResultTarget(LambdaExpression lambda)
    {
        if(lambda.Type is not IFunctionType function)
        {
            return null;
        }

        var declared = TaskResult.Yielded(function.ReturnType, lambda.IsAsync);

        return OptionalUnion.IsVoid(declared) ? null : declared;
    }

    public static IEnumerable<ValueDestination> DeclaredBy(object member)
    {
        switch(member)
        {
            case Field { Initializer: { } initializer } field:
                yield return new(initializer, field.Type, DestinationKind.Initializer, field.DeclarationNode);
                break;

            case Property property:
                if(property.Initializer is { } value)
                {
                    yield return new(value, property.Type, DestinationKind.Initializer, property.DeclarationNode);
                }

                if(property.Getter?.ExpressionBody is { } body)
                {
                    yield return new(body, property.Type, DestinationKind.Getter, property.DeclarationNode);
                }

                break;

            case Indexer { Getter.ExpressionBody: { } getter } indexer:
                yield return new(getter, indexer.Type, DestinationKind.Getter, indexer.DeclarationNode);
                break;
        }
    }

    public static ValueDestination Default(Expression value, IMistType storedType, Field field)
    {
        return new(value, storedType, DestinationKind.DefaultValue, field.DeclarationNode);
    }

    public static ValueDestination? ForRoot(SourceRoot root)
    {
        if(root.Root is not Expression expression)
        {
            return null;
        }

        if(root.Member is null)
        {
            return root is { Initializes: { } field, StoredType: { } type } ? Default(expression, type, field) : null;
        }

        foreach(var destination in DeclaredBy(root.Member))
        {
            if(ReferenceEquals(destination.Value, expression))
            {
                return destination;
            }
        }

        return null;
    }
}