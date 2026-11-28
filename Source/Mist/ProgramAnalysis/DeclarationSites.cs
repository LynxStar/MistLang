using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis;

/// <summary>
/// Every place a declaration can write a tier or take or give a value with no position for one. Context clauses,
/// iteration and deconstruction locals, non-moving pattern locals, closed copies and synthesized clones are never
/// sites: none of them spells a tier, and a clone repeats what its source declared.
/// </summary>
internal static class DeclarationSites
{
    public static IEnumerable<DeclarationSite> Of(AnalysisContext context)
    {
        var clones = context.Model.Clones;
        var types = context.Types.OfType<MemberType>().Where(type => type is not ConcreteType { CloneSource: not null } && !type.Modifiers.IsClrProjected);

        foreach(var type in types)
        {
            foreach(var site in Members(type, clones))
            {
                yield return site;
            }
        }

        foreach(var block in context.Extensions)
        {
            foreach(var method in block.MethodsList.Where(Declared))
            {
                foreach(var site in Callable(method, block.ResolvedReceiverType))
                {
                    yield return site;
                }
            }

            foreach(var property in block.PropertiesList)
            {
                yield return Site(property, storageRefused: false);
            }
        }

        foreach(var node in context.Nodes)
        {
            if(context.OwnerOf(node) is ConcreteType { CloneSource: not null } || context.MemberOf(node) is CastOperator { ClonesThrough: not null })
            {
                continue;
            }

            foreach(var site in Body(node))
            {
                yield return site;
            }
        }
    }

    public static DeclarationSite Site(Parameter parameter, Method? owner, SiteKind? kind = null)
    {
        return new DeclarationSite(
            kind ?? (owner is Operator or CastOperator ? SiteKind.OperatorParameter : SiteKind.Parameter),
            parameter.Name, parameter.Type, WrittenTiers.Of(parameter, owner), parameter.DeclarationNode, Member: owner is null ? null : Display(owner));
    }

    public static DeclarationSite Result(Method method)
    {
        return method switch
        {
            Constructor constructor => new DeclarationSite(
                SiteKind.ConstructorResult, constructor.DeclaringType?.Name ?? constructor.Name, (IMistType?)constructor.DeclaringType ?? ErrorType.Instance,
                WrittenTiers.OfResult(constructor.Modifiers), constructor.DeclarationNode),
            Operator => new DeclarationSite(SiteKind.OperatorResult, Display(method), method.ReturnType, WrittenTiers.OfResult(method.Modifiers), method.DeclarationNode),
            CastOperator cast => new DeclarationSite(SiteKind.CastResult, Display(method), cast.TargetType, WrittenTiers.OfResult(cast.Modifiers), method.DeclarationNode),
            _ => new DeclarationSite(
                SiteKind.Return, method.Name, ResultType(method.ReturnType, method.Modifiers.IsAsync), WrittenTiers.OfResult(method), method.DeclarationNode,
                IsAsync: method.Modifiers.IsAsync),
        };
    }

    public static DeclarationSite Site(Property property, bool storageRefused)
    {
        return new DeclarationSite(SiteKind.Property, property.Name, property.Type, WrittenTiers.OfResult(property.Modifiers), property.DeclarationNode, StorageRefused: storageRefused);
    }

    public static DeclarationSite Site(Indexer indexer)
    {
        return new DeclarationSite(SiteKind.Indexer, "this[]", indexer.Type, WrittenTiers.OfResult(indexer.Modifiers), indexer.DeclarationNode);
    }

    public static DeclarationSite Site(Field field, bool storageRefused)
    {
        return new DeclarationSite(
            field.Modifiers.IsStatic ? SiteKind.StaticField : SiteKind.Field, field.Name, field.Type, WrittenTiers.Of(field), field.DeclarationNode,
            StorageRefused: storageRefused);
    }

    public static DeclarationSite Site(LocalVariable local, SyntaxNode? at)
    {
        return new DeclarationSite(SiteKind.Local, local.Name, local.Type, WrittenTiers.Of(local), at);
    }

    public static DeclarationSite LambdaParameter(LocalVariable parameter, LambdaExpression lambda)
    {
        return new DeclarationSite(SiteKind.LambdaParameter, parameter.Name, parameter.Type, WrittenTier.None, lambda.Node);
    }

    private static IEnumerable<DeclarationSite> Members(MemberType type, CloneDerivation clones)
    {
        if(type is ConcreteType concrete)
        {
            var owned = OwnedTypes.IsOwnedType(concrete, clones);
            var refusedStorage = owned
                ? InstanceStorage.Of(concrete).Where(slot => OwnedFieldTypes.WhyRefused(slot.Type, clones) is not null).Select(slot => slot.Member).ToHashSet(ReferenceEqualityComparer.Instance)
                : [];

            foreach(var field in concrete.FieldsList)
            {
                yield return Site(field, refusedStorage.Contains(field) || DisciplineAnalyzer.StaticOwned(field, clones) || OwnedFieldTypes.RefusedAtDeclaration(field, clones));
            }

            foreach(var property in concrete.PropertiesList)
            {
                yield return Site(property, refusedStorage.Contains(property));
            }
        }
        else
        {
            foreach(var property in type.PropertiesList)
            {
                yield return Site(property, storageRefused: false);
            }
        }

        foreach(var indexer in type.IndexersList)
        {
            yield return Site(indexer);

            foreach(var parameter in indexer.ParametersList)
            {
                yield return Site(parameter, owner: null, SiteKind.IndexerParameter);
            }
        }

        foreach(var method in type.EnumerateDelegates().Where(Declared))
        {
            foreach(var site in Callable(method, type))
            {
                yield return site;
            }
        }
    }

    private static IEnumerable<DeclarationSite> Callable(Method method, IMistType? receiver)
    {
        foreach(var parameter in method.ParametersList)
        {
            yield return Site(parameter, method);
        }

        yield return Result(method);

        if(method is not Constructor && method.DeclaredThisTier is { } tier && receiver is not null)
        {
            yield return new DeclarationSite(SiteKind.This, method.Name, receiver, WrittenTiers.Of(tier), method.DeclarationNode);
        }
    }

    private static IEnumerable<DeclarationSite> Body(object node)
    {
        switch(node)
        {
            case LocalFunctionStatement { Function: var function }:
                foreach(var parameter in function.ParametersList)
                {
                    yield return Site(parameter, function);
                }

                yield return new DeclarationSite(
                    SiteKind.LocalFunctionResult, function.Name, ResultType(function.ReturnType, function.Modifiers.IsAsync), WrittenTiers.OfResult(function),
                    function.DeclarationNode, IsAsync: function.Modifiers.IsAsync);
                break;

            case LambdaExpression { IsTargetTyped: false } lambda:
                foreach(var parameter in lambda.Parameters)
                {
                    yield return LambdaParameter(parameter, lambda);
                }

                break;

            case LocalDeclarationStatement { Local: var local } when WrittenTiers.Of(local).WritesKeyword:
                yield return Site(local, local.DeclarationNode);
                break;

            case Pattern pattern when MovingPattern(pattern) is { } moving:
                yield return moving;
                break;
        }
    }

    public static DeclarationSite? MovingPattern(Pattern pattern)
    {
        var binding = pattern switch
        {
            TypeTestPattern { MovesScrutinee: true } => pattern.Binding,
            TuplePattern { MovesScrutinee: true } => pattern.Binding,
            _ => null,
        };

        return binding is null ? null : new DeclarationSite(SiteKind.Local, binding.Name, pattern.NarrowedType, new WrittenTier(Tier.Owned, WritesKeyword: true), pattern.Node);
    }

    public static string Display(Method method)
    {
        return method switch
        {
            Operator op => $"operator {op.Symbol}",
            CastOperator cast => $"{(cast.IsImplicit ? "implicit" : "explicit")} operator {TypeDisplay.Mist(cast.TargetType)}",
            _ => method.Name,
        };
    }

    private static bool Declared(Method method)
    {
        return method is { DeclarationNode: not null, SourceDeclaration: null, IsDerivedClone: false, Modifiers.IsClrProjected: false };
    }

    private static IMistType ResultType(IMistType type, bool isAsync)
    {
        return isAsync ? TaskResult.Of(type) ?? type : type;
    }
}