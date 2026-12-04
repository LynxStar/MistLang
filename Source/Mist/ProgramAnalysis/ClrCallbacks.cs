using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

/// <summary>
/// CLR interface callbacks run Mist members from runtime code absent from the model.
/// Rules judging a scope's effects must include those calls.
/// </summary>
internal static class ClrCallbacks
{
    public static bool Implements(IMistType type, string contract)
    {
        var visited = new HashSet<IMistType>(ReferenceEqualityComparer.Instance);

        for(var current = Concrete(type); current is not null; current = current.BaseType is { } baseType ? Concrete(baseType) : null)
        {
            var reached = current.BaseAbstractTypes.Cast<IMistType>().Concat(current.ConformancesList.Select(conformance => conformance.AbstractType));

            if(reached.Any(abstractType => Reaches(abstractType, contract, visited)))
            {
                return true;
            }
        }

        return false;
    }

    public static Method? Answering(IMistType type, string name, int arity)
    {
        for(var current = Concrete(type); current is not null; current = current.BaseType is { } baseType ? Concrete(baseType) : null)
        {
            var mapped = current.ConformancesList.SelectMany(conformance => conformance.Mappings).OfType<MethodMapping>()
                .FirstOrDefault(mapping => mapping.TargetName == name && mapping.Source.ParametersList.Count == arity);

            if((mapped?.Source ?? current.MethodsList.Find(method => method.Name == name && method.ParametersList.Count == arity && !method.Modifiers.IsStatic)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    public static IEnumerable<Method> ProjectedEnumeratorAnswers(ConcreteType type)
    {
        var candidates = type is StructType ? [type] : SelfAndBases(type);
        var conformer = candidates.FirstOrDefault(candidate => AbstractInheritance.Reached(TypeSlots.Reached(candidate), interner: null)
            .Any(reached => reached.Definition.FullyQualifiedName == WellKnownTypes.IEnumerator.FullyQualifiedName));

        if(conformer is null)
        {
            yield break;
        }

        var ancestors = SelfAndBases(conformer).Skip(1).ToList();
        var declared = conformer is StructType
            ? [.. conformer.MethodsList, .. ancestors.SelectMany(ancestor => ancestor.MethodsList)]
            : conformer.MethodsList;
        var restated = DefaultMemberDuplication.For(conformer, declared);

        foreach(var name in (string[])["Dispose", "Reset"])
        {
            var written = declared.Find(method => IsAdapterShape(method, name));
            var fallback = RestatedCallback(restated, name);
            var answer = written is { Modifiers.Accessibility: Accessibility.Public } && OptionalUnion.IsVoid(written.ReturnType)
                ? written
                : fallback ?? InheritedEnumeratorAnswer(ancestors, name, written is not null);

            if(answer is not null)
            {
                yield return answer;
            }
        }
    }

    private static Method? InheritedEnumeratorAnswer(IReadOnlyList<ConcreteType> ancestors, string name, bool hasOwnMethod)
    {
        var written = ancestors.SelectMany(ancestor => ancestor.MethodsList)
            .FirstOrDefault(method => method.Modifiers.Accessibility == Accessibility.Public && IsAdapterShape(method, name));

        // The conformer emits an adapter unless its own declarations or a written public base method occupy the signature.
        if(!hasOwnMethod && written is null)
        {
            return null;
        }

        foreach(var ancestor in ancestors)
        {
            var publicMethod = ancestor.MethodsList.Find(method => method.Modifiers.Accessibility == Accessibility.Public
                && IsAdapterShape(method, name) && OptionalUnion.IsVoid(method.ReturnType));
            var inherited = publicMethod ?? RestatedCallback(DefaultMemberDuplication.For(ancestor, ancestor.MethodsList), name);

            if(inherited is not null)
            {
                return inherited;
            }
        }

        return null;
    }

    private static Method? RestatedCallback(List<RestatedDefault> restated, string name)
    {
        return restated.Find(entry => IsAdapterShape(entry.Method, name) && OptionalUnion.IsVoid(entry.Method.ReturnType))?.Method;
    }

    private static bool IsAdapterShape(Method method, string name)
    {
        return method.Name == name && method is { ParametersList.Count: 0, TypeParametersList.Count: 0, Modifiers.IsStatic: false };
    }

    private static IEnumerable<ConcreteType> SelfAndBases(ConcreteType type)
    {
        for(var current = type; current is not null; current = current.BaseType is { } baseType ? Concrete(baseType) : null)
        {
            yield return current;
        }
    }

    public static Method? DisposeOf(ForEachStatement loop)
    {
        return loop.GetEnumerator is { ReturnType: var enumerator } && Implements(enumerator, "System.IDisposable")
            ? Answering(enumerator, "Dispose", 0)
            : null;
    }

    public static bool IsUnrecorded(ForEachStatement loop)
    {
        return loop.GetEnumerator is null
            && Indexability.ArrayElement(loop.Collection.Type) is null
            && PurityJudge.DefinitionOf(loop.Collection.Type) is ConcreteType { IsIntrinsic: false } or AbstractType;
    }

    private static ConcreteType? Concrete(IMistType type)
    {
        return PurityJudge.DefinitionOf(type) is ConcreteType { IsIntrinsic: false } concrete ? concrete : null;
    }

    private static bool Reaches(IMistType abstractType, string contract, HashSet<IMistType> visited)
    {
        if(PurityJudge.DefinitionOf(abstractType) is not AbstractType definition || !visited.Add(definition))
        {
            return false;
        }

        return MistType.StripArity(definition.FullyQualifiedName) == contract
            || definition.BaseAbstractTypes.Any(inherited => Reaches(inherited, contract, visited));
    }
}