using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis;

internal sealed class ConstructorSignatures(Func<object, bool> retained, IReadOnlySet<object> inferredReadonly)
{
    public static ConstructorSignatures Empty { get; } = new(_ => false, new HashSet<object>());

    public bool KeepsReceiver(object constructor)
    {
        return retained(DeclarationOf(constructor)) || constructor switch
        {
            Constructor method => method.Modifiers.IsPure,
            ConcreteType type => type.Modifiers.IsPure,
            _ => false,
        };
    }

    public bool IsReadonly(object constructor)
    {
        return DeclaresReadonly(constructor) || inferredReadonly.Contains(DeclarationOf(constructor));
    }

    public static ConstructorSignatures Publish(IEnumerable<MistType> types, IEnumerable<object> roots, CloneDerivation? clones = null)
    {
        var constructors = Declarations(types, roots);
        var retained = ThisEscapes.ConstructorRetention(constructors);
        var remaining = constructors.Where(constructor => constructor is not Constructor { Body: null }).ToHashSet(ReferenceEqualityComparer.Instance);

        // Constructor dependencies read the previous round so recursive allocations can retain readonly.
        while(remaining.Count > 0)
        {
            var signatures = new ConstructorSignatures(retained, remaining);
            var inference = new ReadonlyInference(clones: clones, constructors: signatures);
            var refused = remaining.Where(constructor => constructor is Constructor method
                ? !inference.IsReadonly(method)
                : !inference.IsReadonly((ConcreteType)constructor)).ToList();
            if(refused.Count == 0)
            {
                return signatures;
            }

            remaining.ExceptWith(refused);
        }

        return new ConstructorSignatures(retained, remaining);
    }

    public static HashSet<object> Declarations(IEnumerable<MistType> types, IEnumerable<object> roots)
    {
        var constructors = types.OfType<ConcreteType>().SelectMany(ConstructorsOf)
            .Concat(roots.SelectMany(BodyWalker.DescendantsAndSelf).OfType<NewExpression>()
                .Select(PurityJudge.ConstructorOf).OfType<object>());
        var declarations = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach(var constructor in constructors)
        {
            var member = DeclarationOf(constructor);
            while(declarations.Add(member) && PurityJudge.ChainedOf(member) is { } chained)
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

    public static bool DeclaresReadonly(object constructor)
    {
        return DeclarationOf(constructor) switch
        {
            Constructor method => method.Modifiers.IsReadonly || method.Modifiers.IsPure,
            ConcreteType type => type.Modifiers.IsReadonly || type.Modifiers.IsPure,
            _ => false,
        };
    }

    private static IEnumerable<object> ConstructorsOf(ConcreteType type)
    {
        var explicitConstructors = type.ConstructorsList.Where(constructor => !constructor.Modifiers.IsStatic).ToList();
        return explicitConstructors.Count == 0 ? [type] : explicitConstructors;
    }
}