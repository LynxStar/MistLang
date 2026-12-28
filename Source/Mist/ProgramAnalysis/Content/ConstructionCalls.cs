using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Content;

internal static class ConstructionCalls
{
    public static object? ChainedOf(object constructor)
    {
        return constructor switch
        {
            Constructor declared => declared.ChainedConstructor ?? ImplicitlyChained(declared),
            ConcreteType type => Defaultability.IsDefaultable(type) && type.BaseType is { } baseType && Defaultability.DeclarationOf(baseType) is { } defaulted
                ? defaulted
                : ImplicitChains.Of(type),
            _ => null,
        };
    }

    public static IReadOnlyList<IMistType> ChainContextTypes(object from, Constructor called)
    {
        if(from is Constructor { ChainContextTypes: { } bound } written && ReferenceEquals(written.ChainedConstructor, called))
        {
            return bound;
        }

        if(called.ContextBindingsList.Count == 0)
        {
            return [];
        }

        var owner = from switch
        {
            Constructor { ChainKind: not ConstructorChainKind.This, DeclaringType: ConcreteType type } => type,
            ConcreteType type => type,
            _ => null,
        };
        var closing = TypeSubstitution.ForReceiver(owner?.BaseType as ConstructedType);
        return ContextBinding.TypesOf(called, key => closing.Apply(key, interner: null));
    }

    public static object? ConstructorOf(NewExpression allocation)
    {
        return allocation.Constructor ?? (object?)ImplicitConstructorOf(allocation);
    }

    public static ConcreteType? ImplicitConstructorOf(NewExpression allocation)
    {
        return allocation.Constructor is null && PurityJudge.DefinitionOf(allocation.Type) is ConcreteType { IsIntrinsic: false } type ? type : null;
    }

    public static bool AllocatesTypeParameter(NewExpression allocation)
    {
        return allocation.Constructor is null && PurityJudge.DefinitionOf(allocation.Type) is TypeParameter;
    }

    public static bool DefaultsTypeParameter(DefaultExpression fallback)
    {
        return PurityJudge.DefinitionOf(fallback.Type) is TypeParameter parameter
            && parameter.ConstraintsList.Exists(constraint => constraint is KeywordConstraint { Kind: TypeParameterConstraintKind.Default });
    }

    internal static object? ImplicitlyChained(Constructor constructor)
    {
        var declaring = constructor.DeclaringType as ConcreteType;

        if(constructor.ChainKind != ConstructorChainKind.This)
        {
            return ImplicitChains.Of(declaring);
        }

        return declaring is null
            ? null
            : ImplicitConstructorSelection.CalledWithNothing(
                declaring.ConstructorsList.FindAll(candidate => !candidate.Modifiers.IsStatic && !ReferenceEquals(candidate, constructor)),
                declaring);
    }

    public static object? StorageOwner(NewExpression allocation)
    {
        return (object?)allocation.Constructor ?? CopyCalls.Definition(allocation.Type);
    }

    public static Constructor? WithArguments(Constructor constructor)
    {
        return constructor.ChainedConstructor ?? (constructor.ChainArgumentsList.Count == 0 ? NextDeclared(constructor) : null);
    }

    public static Constructor? NextDeclared(object constructor)
    {
        var next = ChainedOf(constructor);
        while(next is ConcreteType)
        {
            next = ChainedOf(next);
        }

        return next as Constructor;
    }

    public static IEnumerable<(Constructor Constructor, TypeSubstitution Closing)> ClosedChain(NewExpression allocation, IMistType type)
    {
        var constructor = allocation.Constructor;
        foreach(var (owner, _, closing) in ConformanceAnalyzer.ReceiverChain(type))
        {
            var visited = new HashSet<Constructor>();
            while(constructor is not null && ReferenceEquals(constructor.DeclaringType, owner) && visited.Add(constructor))
            {
                yield return (constructor, closing);
                constructor = constructor.ChainKind is ConstructorChainKind.This or ConstructorChainKind.Base
                    ? constructor.ChainedConstructor : ImplicitChains.Of(owner) as Constructor;
            }

            constructor ??= ImplicitChains.Of(owner) as Constructor;
        }
    }
}