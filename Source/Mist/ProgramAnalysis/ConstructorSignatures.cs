using System.Collections.Immutable;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal readonly record struct ConstructorSignature(bool KeepsReceiver, Promise Promise);

internal sealed class ConstructorSignatures(IReadOnlyDictionary<object, ConstructorSignature> signatures)
{
    public static ConstructorSignatures Empty { get; } = new(ImmutableDictionary<object, ConstructorSignature>.Empty);

    public bool KeepsReceiver(object constructor)
    {
        return Of(constructor)?.KeepsReceiver ?? Declared(constructor).Pure;
    }

    public bool IsReadonly(object constructor)
    {
        return (Of(constructor)?.Promise ?? Declared(constructor)).Readonly;
    }

    public ConstructorSignature? Of(object constructor)
    {
        return signatures.TryGetValue(DeclarationOf(constructor), out var signature) ? signature : null;
    }

    public static ConstructorSignatures Publish(FlowGraphs flowGraphs,
        IReadOnlyList<MistType> types, IEnumerable<object> roots, CloneDerivation? clones = null,
        TypeInterner? interner = null, IReadOnlyList<ExtensionBlock>? extensions = null)
    {
        var inference = new PurityInference(flowGraphs, new AnalysisScope(types, [], extensions ?? [], []), interner ?? new(), Empty, clones,
            constructorDeclarations: Declarations(types, roots));
        return inference.PublishConstructors();
    }

    public static HashSet<object> Declarations(IEnumerable<MistType> types, IEnumerable<object> roots)
    {
        var constructors = types.OfType<ConcreteType>().SelectMany(ConstructorsOf)
            .Concat(roots.SelectMany(BodyWalker.DescendantsAndSelf).OfType<NewExpression>()
                .Select(ConstructionCalls.ConstructorOf).OfType<object>());
        var declarations = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach(var constructor in constructors)
        {
            var member = DeclarationOf(constructor);
            while(declarations.Add(member) && ConstructionCalls.ChainedOf(member) is { } chained)
            {
                member = DeclarationOf(chained);
            }
        }

        return declarations;
    }

    public static object DeclarationOf(object constructor)
    {
        return constructor is Constructor { SourceDeclaration: Constructor declaration } ? declaration : constructor;
    }

    public static Promise Declared(object constructor)
    {
        return DeclarationOf(constructor) switch
        {
            Constructor method => Promise.Declared(method.Modifiers),
            ConcreteType type => new Promise(type.Modifiers.IsReadonly, false, type.Modifiers.IsPure),
            _ => Promise.None,
        };
    }

    private static IEnumerable<object> ConstructorsOf(ConcreteType type)
    {
        var explicitConstructors = type.ConstructorsList.Where(constructor => !constructor.Modifiers.IsStatic).ToList();
        return explicitConstructors.Count == 0 ? [type] : explicitConstructors;
    }
}