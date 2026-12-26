using System.Collections.Immutable;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// See <see cref="FlattenedStruct"/> for why this exists and what it guarantees.
/// </summary>
internal sealed class StructFlattener
{
    private readonly DiagnosticBag diagnostics;

    public StructFlattener(DiagnosticBag diagnostics)
    {
        this.diagnostics = diagnostics;
    }

    /// <summary>
    /// Safe to call on a struct with no base, which yields its own members with accessibility
    /// remapped -- so the emitter has one code path rather than two.
    /// </summary>
    public FlattenedStruct Flatten(StructType structType)
    {
        using var timer = EmissionProfile.Time("StructFlattener.Flatten");
        EmissionProfile.Current?.Count("StructFlattener.Flatten", structType);

        var fields = ImmutableArray.CreateBuilder<FlattenedField>();
        var methods = ImmutableArray.CreateBuilder<Method>();
        var properties = ImmutableArray.CreateBuilder<Property>();
        var methodPaths = new Dictionary<Method, IReadOnlyList<ConstructedType>>(ReferenceEqualityComparer.Instance);
        var propertyPaths = new Dictionary<Property, IReadOnlyList<ConstructedType>>(ReferenceEqualityComparer.Instance);

        CollectInto(structType, structType, [], fields, methods, properties, methodPaths, propertyPaths);

        for(var i = 0; i < fields.Count; i++)
        {
            fields[i] = fields[i] with { Type = TypeSubstitution.ForPath(receiver: null, fields[i].Path, interner: null).Apply(fields[i].Field.Type, interner: null) };
        }

        return new FlattenedStruct(fields.ToImmutable(), methods.ToImmutable(), properties.ToImmutable())
        {
            Ancestors = CollectAncestors(structType),
            MethodPaths = methodPaths,
            PropertyPaths = propertyPaths,
        };
    }

    /// <summary>
    /// Recursive rather than iterative because each level decides which of its ancestors' members it
    /// redeclares. A member is collected with the path it was reached through and as it is written:
    /// its type is closed once, over the whole path, by the caller.
    /// </summary>
    private void CollectInto(
        StructType structType,
        StructType absorbing,
        IReadOnlyList<ConstructedType> path,
        ImmutableArray<FlattenedField>.Builder fields,
        ImmutableArray<Method>.Builder methods,
        ImmutableArray<Property>.Builder properties,
        Dictionary<Method, IReadOnlyList<ConstructedType>> methodPaths,
        Dictionary<Property, IReadOnlyList<ConstructedType>> propertyPaths)
    {
        var (baseStruct, constructedBase) = UnwrapBase(structType.BaseType);
        if(baseStruct is not null)
        {
            var inheritedFields = ImmutableArray.CreateBuilder<FlattenedField>();
            var inheritedMethods = ImmutableArray.CreateBuilder<Method>();
            var inheritedProperties = ImmutableArray.CreateBuilder<Property>();

            CollectInto(
                baseStruct,
                absorbing,
                constructedBase is null ? path : [.. path, constructedBase],
                inheritedFields, inheritedMethods, inheritedProperties, methodPaths, propertyPaths);

            // Before this struct's own fields, which is the ordering FlattenedStruct.Fields
            // guarantees.
            fields.AddRange(inheritedFields);

            foreach(var inheritedMethod in inheritedMethods)
            {
                // A redeclared signature is an override, and the derived one wins. Flattened
                // structs are not polymorphic -- a base-typed value holding a converted derived
                // value IS a base value, by copy -- so static dispatch to the derived body is the
                // correct reading rather than a limitation.
                if(!DeclaresSignature(structType, path, inheritedMethod, methodPaths.GetValueOrDefault(inheritedMethod)))
                {
                    methods.Add(inheritedMethod);
                }
            }

            foreach(var inheritedProperty in inheritedProperties)
            {
                if(DeclaresProperty(structType, path, inheritedProperty, propertyPaths.GetValueOrDefault(inheritedProperty)))
                {
                    continue;
                }

                var inheritable = Inheritable(inheritedProperty, absorbing);

                if(!ReferenceEquals(inheritable, inheritedProperty)
                    && propertyPaths.TryGetValue(inheritedProperty, out var reached))
                {
                    propertyPaths[inheritable] = reached;
                }

                properties.Add(inheritable);
            }
        }

        foreach(var field in structType.FieldsList)
        {
            ReportIfCollides(field, structType, fields);

            fields.Add(new FlattenedField(field, field.Type, StructAccessibility.Of(field.Modifiers.Accessibility, structType, field))
            {
                DeclaringStruct = structType,
                Path = path,
            });
        }

        foreach(var method in structType.MethodsList)
        {
            methods.Add(method);

            if(path.Count > 0)
            {
                methodPaths[method] = path;
            }
        }

        foreach(var property in structType.PropertiesList)
        {
            properties.Add(property);

            if(path.Count > 0)
            {
                propertyPaths[property] = path;
            }
        }
    }

    internal static bool DeclaresProperty(
        ConcreteType declaring, IReadOnlyList<ConstructedType> path, Property candidate, IReadOnlyList<ConstructedType>? reached)
    {
        foreach(var declared in declaring.PropertiesList)
        {
            if(string.Equals(declared.Name, candidate.Name, StringComparison.Ordinal)
                && Closing(declared.ImplementedClosing, path) == Closing(candidate.ImplementedClosing, reached))
            {
                return !AncestorCalls.Keep(declaring, candidate);
            }
        }

        return false;
    }

    /// <summary>
    /// The property as the absorbing struct must declare it. An ancestor's constructor becomes an
    /// ordinary initializer METHOD on that struct (see <see cref="Emitter.StructInitEmitter"/>), and
    /// C# allows writing a get-only auto-property only from a constructor -- so an inherited one needs
    /// a plain setter for that initializer to reach, private because nothing outside the struct gained
    /// the right to write it. One over a declared field needs none. A readonly struct may declare no such setter, so there
    /// the property stays as written and <see cref="Emitter.AbsorbedStorage"/> reaches its storage. An <c>init</c> accessor keeps its body
    /// and <see cref="ReadonlySetters.SettableByAncestors"/> decides how it is spelled.
    /// </summary>
    internal static Property Inheritable(Property property, StructType? absorbing)
    {
        if(absorbing is { IsReadonly: true } || property.Modifiers.IsStatic || property.ImplementedClosing is not null || property.Setter is not null
            || ReplacementLifetimes.ReplacesInConstructors(property))
        {
            return property;
        }

        return new Property(property.Name, property.Type, property.Modifiers)
        {
            DeclaringType = property.DeclaringType,
            DeclarationNode = property.DeclarationNode,
            Getter = property.Getter,
            Setter = new PropertyAccessor
            {
                IsAuto = true,
                Accessibility = Accessibility.Private,
            },
            Initializer = property.Initializer,
            UsesBackingField = property.UsesBackingField,
        };
    }

    /// <summary>
    /// Each ancestor's reference is taken from the level that named it, so a grandparent is named
    /// as the PARENT spelled it. For a generic ancestor more than one level up that means its type
    /// arguments are the parent's, which is only correct where they pass straight through unchanged.
    /// Where a base clause closes a generic over its own parameters they do not, and the ancestor is
    /// named by its whole closing.
    /// </summary>
    internal static ImmutableArray<AbsorbedAncestor> CollectAncestors(StructType structType)
    {
        var ancestors = new List<AbsorbedAncestor>();
        var path = new List<ConstructedType>();

        var reference = structType.BaseType;
        var (current, constructed) = UnwrapBase(reference);

        while(current is not null && reference is not null)
        {
            if(constructed is not null)
            {
                path.Add(constructed);
            }

            var named = path.Exists(step => TypeSubstitution.ForReceiver(step).Settled().IsSettled) ? Closed(current, path) : reference;
            ancestors.Insert(0, new AbsorbedAncestor(current, named) { Path = [.. path] });

            reference = current.BaseType;
            (current, constructed) = UnwrapBase(reference);
        }

        return [.. ancestors];
    }

    /// <summary>
    /// Enforces <see cref="BackendDiagnostics.StructInheritanceFieldCollision"/>, refusing rather than
    /// resolving by picking, which would silently drop a field.
    /// </summary>
    private void ReportIfCollides(
        Field field,
        StructType declaringStruct,
        ImmutableArray<FlattenedField>.Builder alreadyFlattened)
    {
        foreach(var existing in alreadyFlattened)
        {
            if(!string.Equals(existing.Name, field.Name, StringComparison.Ordinal))
            {
                continue;
            }

            if(declaringStruct.DeclarationNode is { } node)
            {
                diagnostics.ReportAtNodeTyped(
                    BackendDiagnostics.StructInheritanceFieldCollision, node, null,
                    new NameValue(field.Name),
                    DiagnosticSnapshot.Type(declaringStruct, declaringStruct.Name),
                    DiagnosticSnapshot.Type(existing.DeclaringStruct, existing.DeclaringStruct.Name));
            }

            return;
        }
    }

    private static bool DeclaresSignature(
        StructType structType, IReadOnlyList<ConstructedType> path, Method candidate, IReadOnlyList<ConstructedType>? reached)
    {
        var overloads = structType.MethodsList.Where(declared => declared.Name == candidate.Name).ToList();

        if(overloads.Count == 0)
        {
            return false;
        }

        var inherited = TypeSubstitution.ForPath(receiver: null, [.. (reached ?? []).Skip(path.Count)], interner: null);
        var signature = OverloadSignature.Of(candidate, inherited, interner: null);

        return overloads.Exists(declared => signature == OverloadSignature.Of(declared, TypeSubstitution.Empty, interner: null)
            && !InheritedConditions.SetApart(declared, candidate)
            && Closing(declared.ImplementedClosing, path) == Closing(candidate.ImplementedClosing, reached))
            && !AncestorCalls.Keep(structType, candidate);
    }

    private static IMistType Closed(StructType ancestor, IReadOnlyList<ConstructedType> path)
    {
        return TypeSubstitution.ForPath(receiver: null, path, interner: null)
            .Apply(ancestor.TypeParametersList.Count == 0 ? ancestor : new ConstructedType(ancestor, ancestor.TypeParametersList), interner: null);
    }

    private static string? Closing(IMistType? implemented, IReadOnlyList<ConstructedType>? path)
    {
        return implemented is null ? null
            : TypeSubstitution.ForPath(receiver: null, path ?? [], interner: null).Apply(implemented, interner: null).FullyQualifiedName;
    }

    /// <summary>
    /// Both null when the base is not a struct: an abstract in the base list is a conformance rather
    /// than something to flatten, and is left for the base list to emit.
    /// </summary>
    private static (StructType? BaseStruct, ConstructedType? Constructed) UnwrapBase(MistType? baseType)
    {
        // An intrinsic ancestor is dropped rather than flattened, so no fields are collected from it
        // and no conversion to it is emitted. Reported by ReportIntrinsicBase, which runs once per
        // struct rather than once per flatten.
        return baseType switch
        {
            StructType { IsSupplied: true } => (null, null),
            ConstructedType { Definition: StructType { IsSupplied: true } } => (null, null),
            StructType direct => (direct, null),
            ConstructedType constructed when constructed.Definition is StructType definition
                => (definition, constructed),
            _ => (null, null),
        };
    }

    /// <summary>
    /// The immediate base only: every struct in a chain is flattened in its own right, so a deeper
    /// intrinsic ancestor is reported against the struct that names it, which is where the
    /// declaration a reader has to change actually sits.
    /// </summary>
    public static void ReportIntrinsicBase(StructType structType, DiagnosticBag diagnostics)
    {
        var declared = structType.BaseType switch
        {
            StructType direct => direct,
            ConstructedType { Definition: StructType definition } => definition,
            _ => null,
        };

        if(declared is not { IsSupplied: true } || structType.DeclarationNode is not { } node)
        {
            return;
        }

        diagnostics.ReportAtNodeTyped(
            BackendDiagnostics.IntrinsicStructBase, node, null, DiagnosticSnapshot.Type(structType, structType.Name), DiagnosticSnapshot.Type(declared, declared.Name));
    }
}