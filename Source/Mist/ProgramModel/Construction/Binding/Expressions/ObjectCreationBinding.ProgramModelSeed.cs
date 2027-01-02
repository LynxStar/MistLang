using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;

namespace Mist.ProgramModel.Construction.Binding.Expressions;

internal interface IObjectCreationSite
{
    IMistType Nested(QualifiedIdentifierNode name, TypeArgumentListNode list, ObjectCreationNestedNode nested);
    IMistType Generic(QualifiedIdentifierNode name, TypeArgumentListNode list);
    IReadOnlyList<IMistType> Pack(IMistType definition, TypeArgumentListNode list);
    IMistType Expand(ITypeAlias alias, IReadOnlyList<IMistType> arguments);
    IConstructedType? Enclosing(IMistType definition);
    void Record(IMistType definition, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing);
    IMistType Close(IMistType definition, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing);
    IMistType Single(QualifiedIdentifierNode name);
    bool IsError(IMistType value);
    IMistType MissingType();
    IMistType? Expected { get; }
    bool TargetFailed { get; }
    bool Rejected(IMistType value);
    bool RefuseRefinement(IMistType value);
    void ReportAbstract(IMistType value);
    void ReportMissing();
    void ReportTarget(IMistType value);
    bool Built(IFailureValue result);
    bool Admits(IMistType value, IFailureValue result);
    bool HasEvidence(IFailureValue result);
    bool ArgumentFailed(IFailureValue result);
    IFailureValue Error(IFailureValue? child);

    void Accessible(IMistType value);
    void Constrained(ITypeParameter parameter);
    bool Supplied { get; }
    void Candidates(IMistType value);
    void BindArguments(IMistType value);
    IMistType Unrefined(IMistType value);
    bool Scalar(IConcreteType value);
    bool SourceRejected(IMistType definition);
    bool HasCandidates { get; }
    bool Runtime(IMistType value, IConcreteType definition);
    void Choose(IMistType value);
    IConstructor? Selected { get; }
    void RetainDeclared(IConcreteType definition);
    IConcreteType? CloneSource(IConcreteType definition);
    int Count { get; }
    bool Proven(IConcreteType wrapped);
    string GenericValueTask { get; }
    void Unselected(bool wrongArity);
    void RetainImplicit(IConcreteType definition, bool parameterless);
    bool Failed { get; }
    void Settle();

    bool HasInitializer { get; }
    IFailureValue? Regex(IMistType value);
    void SubstituteParameters();
    void ConvertArguments();
    void OwnArguments(IConstructor? constructor);
    void BindInitializer(IMistType value);
    IFailureValue Creation(IMistType value, IConstructor? constructor);
    IFailureValue Deferred(IFailureValue creation);
}

internal static class ObjectCreationBinding
{
    public static IFailureValue Named(QualifiedIdentifierNode name, TypeArgumentListNode? list,
        ObjectCreationNestedNode? nested, IObjectCreationSite site)
    {
        if(Resolve(name, list, nested, site) is IMistType value)
        {
            if(Definition(value) is IAbstractType)
            {
                site.ReportAbstract(value);
                return site.Error(null);
            }

            if(site.RefuseRefinement(value))
            {
                return site.Error(null);
            }

            var result = Construct(value, site);
            if(site.Built(result) && !site.Admits(value, result))
            {
                return Refuse(value, result, site);
            }

            return result;
        }

        return site.Error(null);
    }

    private static IMistType? Resolve(QualifiedIdentifierNode name, TypeArgumentListNode? list,
        ObjectCreationNestedNode? nested, IObjectCreationSite site)
    {
        if(list is TypeArgumentListNode written)
        {
            if(nested is ObjectCreationNestedNode inner)
            {
                return site.Nested(name, written, inner);
            }

            var definition = site.Generic(name, written);
            if(site.IsError(definition))
            {
                return null;
            }

            var arguments = site.Pack(definition, written);
            if(definition is ITypeAlias alias)
            {
                return site.Expand(alias, arguments);
            }

            var enclosing = site.Enclosing(definition);
            site.Record(definition, arguments, enclosing);
            return site.Close(definition, arguments, enclosing);
        }

        return site.Single(name);
    }

    public static IFailureValue Contextual(IObjectCreationSite site)
    {
        var expected = site.Expected;
        if(site.TargetFailed || (expected is IMistType prior && site.Rejected(prior)))
        {
            return site.Error(Construct(expected ?? site.MissingType(), site));
        }

        if(expected is IMistType target && !site.IsError(target))
        {
            if(target is ITypeParameter)
            {
                var result = Construct(target, site);
                if(site.Built(result) && !site.HasEvidence(result))
                {
                    return Refuse(target, result, site);
                }

                return result;
            }

            if(Definition(target) is not IConcreteType)
            {
                site.ReportTarget(target);
                return site.Error(null);
            }

            if(site.RefuseRefinement(target))
            {
                return site.Error(null);
            }

            return Construct(target, site);
        }

        site.ReportMissing();
        return site.Error(null);
    }

    private static IFailureValue Refuse(IMistType value, IFailureValue result, IObjectCreationSite site)
    {
        if(!site.ArgumentFailed(result))
        {
            site.ReportTarget(value);
        }

        return site.Error(result);
    }

    public static IMistType Definition(IMistType value)
    {
        if(value is IConstructedType closed)
        {
            return closed.Definition;
        }

        return value;
    }

    public static IMistType Target(IMistType definition, bool rejected)
    {
        if(definition is INewtype wrapper && !rejected && wrapper.SourceType is IMistType source)
        {
            return Definition(source);
        }

        return definition;
    }

    public static bool Instance(IConstructor candidate)
    {
        return !candidate.Modifiers.IsStatic;
    }

    public static void Call(IMistType value, IObjectCreationSite site)
    {
        if(value is ITypeParameter parameter)
        {
            site.Constrained(parameter);
            return;
        }

        if(!site.Supplied)
        {
            site.Candidates(value);
        }

        site.BindArguments(value);
        Select(value, site);
        if(!site.Failed)
        {
            site.Settle();
        }
    }

    private static void Select(IMistType value, IObjectCreationSite site)
    {
        if(value is IRefinedType && site.Unrefined(value) is IConcreteType scalar && site.Scalar(scalar))
        {
            Implicit(scalar, scalar, site);
            return;
        }

        var written = Definition(value);
        if(Target(written, site.SourceRejected(written)) is IConcreteType definition)
        {
            if(site.HasCandidates)
            {
                site.Choose(value);
                if(site.Selected is null)
                {
                    site.RetainDeclared(definition);
                }
            }
            else if(!site.Runtime(value, definition))
            {
                Implicit(definition, written, site);
            }

            return;
        }

        site.Unselected(false);
    }

    private static void Implicit(IConcreteType definition, IMistType written, IObjectCreationSite site)
    {
        var wrapped = definition;
        if(written is not INewtype)
        {
            wrapped = site.CloneSource(definition);
        }

        var takesValue = wrapped is IConcreteType source && source.Modifiers.IsIntrinsic && site.Count == 1 && site.Proven(source);
        var lacks = LacksParameterless(definition, site.GenericValueTask);
        var wrong = (site.Count > 0 && !takesValue) || (site.Count == 0 && lacks);
        site.Unselected(wrong);
        if(wrong)
        {
            site.RetainImplicit(definition, !lacks);
        }
    }

    public static bool LacksParameterless(IConcreteType definition, string genericValueTask)
    {
        return definition is IClassType && definition.Modifiers.IsIntrinsic && definition.FullyQualifiedName != genericValueTask;
    }

    public static IFailureValue Construct(IMistType value, IObjectCreationSite site)
    {
        site.Accessible(value);
        Call(value, site);
        if(!site.HasInitializer && site.Count == 1 && site.Regex(value) is IFailureValue pattern)
        {
            return pattern;
        }

        IConstructor? constructor = null;
        if(value is not ITypeParameter)
        {
            constructor = site.Selected;
        }

        site.SubstituteParameters();
        site.ConvertArguments();
        site.OwnArguments(constructor);
        site.BindInitializer(value);
        var creation = site.Creation(value, constructor);
        if(site.Failed)
        {
            return site.Deferred(creation);
        }

        return creation;
    }
}