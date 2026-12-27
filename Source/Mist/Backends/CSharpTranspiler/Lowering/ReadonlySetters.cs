using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Which readonly properties take a C# <c>init</c> accessor (readonly-contexts Requirement 17.2): those whose
/// setter only a C# constructor of the declaring type calls. The others keep <c>set</c>, because C# has no static
/// <c>init</c>, because an async constructor and the constructor of an absorbed struct run as methods (one a readonly
/// struct absorbs writes the storage of a wholly automatic property instead, <see cref="AbsorbedStorage"/>), or because
/// the property answers an abstract's or a CLR base's <c>set</c> accessor, which C# lets no <c>init</c> answer.
/// </summary>
internal static class ReadonlySetters
{
    [ThreadStatic]
    private static HashSet<Property>? inScope;

    public static IDisposable Enter(ProgramModel.Model.ProgramModel programModel)
    {
        return Enter(EmittedSources.Types(programModel).OfType<ConcreteType>(), programModel.TypeInterner);
    }

    internal static IDisposable Enter(IEnumerable<ConcreteType> types, TypeInterner interner)
    {
        var declared = types.ToList();
        inScope = declared.SelectMany(type => type.PropertiesList.Where(property => SetOnlyInConstructors(property, type)))
            .ToHashSet<Property>(ReferenceEqualityComparer.Instance);

        foreach(var type in declared)
        {
            if(ConformanceAnalyzer.ReceiverChain(type).Any(link => link.Type.PropertiesList.Exists(inScope.Contains)))
            {
                inScope.ExceptWith(AnsweringSet(type, ConformanceAnalyzer.Fillers(type).ToList(), interner));
            }
        }

        return new Scope();
    }

    public static bool EmitsInit(Property property, IMistType? emittedIn = null)
    {
        return property.Setter is { } setter
            && (AbsorbedReadonly(property, emittedIn) || (setter.IsInit ? !SettableByAncestors(property, emittedIn) : (inScope?.Contains(property) == true && (emittedIn is not StructType absorbing || ReferenceEquals(absorbing, property.DeclaringType)
                || (absorbing.IsReadonly && BackingStorage.DeclaredField(property) is null)))));
    }

    /// <summary>
    /// Whether a plain <c>get; set;</c> property is absorbed by a readonly struct, whose members are all readonly
    /// (readonly-contexts Requirement 8.1): C# lets that struct have no automatic <c>set</c>, and
    /// <see cref="AbsorbedStorage"/> writes the storage for the ancestor's constructor.
    /// </summary>
    public static bool AbsorbedReadonly(Property property, IMistType? emittedIn)
    {
        return property is { Getter.IsAuto: true, Setter: { IsAuto: true, IsInit: false }, Modifiers.IsStatic: false }
            && emittedIn is StructType { IsReadonly: true } absorbing && !ReferenceEquals(absorbing, property.DeclaringType)
            && BackingStorage.DeclaredField(property) is null;
    }

    /// <summary>
    /// Whether an inherited <c>init</c> accessor is a C# <c>set</c> on the struct that absorbs it, so that an ancestor's
    /// constructor, which is a method there, can call it. A readonly struct takes one only over a declared field, since C#
    /// lets it have no automatic setter; <see cref="AbsorbedStorage"/> writes that field.
    /// </summary>
    public static bool SettableByAncestors(Property property, IMistType? emittedIn)
    {
        return property is { Setter.IsInit: true, Modifiers.IsStatic: false, ImplementedClosing: null } && emittedIn is StructType absorbing && !ReferenceEquals(absorbing, property.DeclaringType)
            && (!absorbing.IsReadonly || BackingStorage.DeclaredField(property) is not null || !AccessorEmitter.IsBodiless(property.Setter));
    }

    public static Property? InitializedBy(NewExpression creation, ObjectInitializerAssignment entry)
    {
        var created = BodyEmitter.Unaliased(TypeNameEmitter.Closed(creation.Type));
        var type = created is ConstructedType constructed ? constructed.Definition : created;
        return entry.Member is PropertyResult { Property: var property } && EmitsInit(property, type) ? property : null;
    }

    private static bool SetOnlyInConstructors(Property property, ConcreteType type)
    {
        return property is { Setter: { IsInit: false } setter, Modifiers: { IsReadonly: true, IsStatic: false }, IsSupplied: false }
            && ReadonlyInference.Declared(setter, property.Modifiers).IsReadonly
            && !type.IsSupplied
            && !type.ConstructorsList.Exists(AsyncConstruction.Applies);
    }

    private static IEnumerable<Property> AnsweringSet(ConcreteType type, List<ConformanceAnalyzer.Filler> fillers, TypeInterner interner)
    {
        foreach(var fill in NativeSlotFills.Of(type, interner))
        {
            if(fill is { Filler.Member: Property filler, Slot.Setter.IsInit: false })
            {
                yield return filler;
            }
        }

        var conformances = type.ConformancesList.Select(conformance => (Root: conformance.AbstractType, Mappings: (ConformanceDeclaration?)conformance));
        foreach(var (root, mappings) in type.BaseAbstractTypes.Select(root => (Root: (IMistType)root, Mappings: (ConformanceDeclaration?)null)).Concat(conformances))
        {
            foreach(var (closing, definition, substitution) in ConformanceAnalyzer.ReachedTypes([root], interner, type))
            {
                foreach(var slot in definition.PropertiesList.Where(slot => slot is { Modifiers.IsStatic: false, Setter.IsInit: false }))
                {
                    if(ConformanceAnswers.Property(EmissionFlow.Graphs.Clones, slot, substitution, fillers, mappings, interner, type, closing)?.Member is { } answer)
                    {
                        yield return answer;
                    }
                }
            }
        }
    }

    private sealed class Scope : IDisposable
    {
        public void Dispose()
        {
            inScope = null;
        }
    }
}