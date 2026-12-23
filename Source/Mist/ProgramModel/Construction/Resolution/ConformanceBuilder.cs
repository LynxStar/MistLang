using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

/// <summary>
/// Phase 2c builder for retroactive conformance (with blocks), run after types and extensions are
/// resolved.
/// </summary>
internal sealed class ConformanceBuilder
{
    private readonly BuilderContext context;
    private readonly ScopeResolver scopeResolver;

    public ConformanceBuilder(BuilderContext context, ScopeResolver scopeResolver)
    {
        this.context = context;
        this.scopeResolver = scopeResolver;
    }

    public void BuildAll()
    {
        foreach(var pending in context.PendingConformances)
        {
            Build(pending);
        }
    }

    private void Build(PendingConformance pending)
    {
        var decl = pending.Declaration;

        var conformingType = scopeResolver.ResolveNamedType(decl.TypeName.Lexeme, pending.Scope, decl);

        var abstractName = decl.AbstractName.Lexeme;
        IMistType abstractType;

        if(decl.AbstractTypeArgs is { } typeArgList)
        {
            var arity = 1 + typeArgList.TypeArguments.Length;
            var arityName = ScopeResolver.BuildArityName(abstractName, arity);

            var definition = scopeResolver.ResolveNamedType(arityName, pending.Scope, decl);
            var typeArgs = scopeResolver.ResolveTypeArguments(typeArgList, pending.Scope, definition);

            if(definition is ErrorType)
            {
                return;
            }

            if(conformingType is MistType conforming)
            {
                context.ProgramModel.ConstructorConstraintClosures.MarkSite(decl, ClosingSite.Conformance, conforming);
            }

            context.ProgramModel.ConstructorConstraintClosures.RecordType(definition, typeArgs, decl, boundIn: pending.Scope);
            abstractType = context.ProgramModel.TypeInterner.GetOrCreateConstructedType(definition, typeArgs);
        }
        else
        {
            abstractType = scopeResolver.ResolveNamedType(abstractName, pending.Scope, decl);
        }

        if(conformingType is ErrorType || abstractType is ErrorType)
        {
            return;
        }

        if(conformingType is not ConcreteType conformer)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ConformanceSourceNotConcrete, decl, null, DiagnosticSnapshot.Type(conformingType));
            return;
        }

        var target = abstractType is ConstructedType constructed ? constructed.Definition : abstractType;

        if(target is not AbstractType)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ConformanceTargetNotAbstract, decl, null, DiagnosticSnapshot.Type(abstractType), DiagnosticSnapshot.Type(conformingType));
            return;
        }

        var mappings = new List<MemberMapping>();
        var unresolved = new List<string>();

        foreach(var mapping in decl.Mappings)
        {
            var resolved = Resolve(conformer, abstractType, mapping, decl);

            if(resolved.Count > 0)
            {
                mappings.AddRange(resolved);
            }
            else
            {
                unresolved.Add(mapping.TargetName.Lexeme);
            }
        }

        var conformance = new ConformanceDeclaration(
            conformer, abstractType, pending.NamespaceName, mappings, unresolved, decl)
        {
            Assembly = AccessSite.Of(pending.Scope).Assembly,
        };

        // Dropping the flat registration silently disables CSharpEmitterV2.ReportForeignConformances.
        conformer.ConformancesList.Add(conformance);
        context.ProgramModel.ConformancesList.Add(conformance);
    }

    private List<MemberMapping> Resolve(
        ConcreteType conformer,
        IMistType named,
        MemberMappingNode mapping,
        SyntaxNode node)
    {
        var targetName = mapping.TargetName.Lexeme;
        var sourceName = mapping.SourceName.Lexeme;

        var slots = FindSlots(conformer, named, targetName);

        if(slots.Count == 0)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ConformanceUnresolvedSlot, node, null, DiagnosticSnapshot.Type(named), new NameValue(targetName));
            return [];
        }

        var candidates = new CandidateSet();
        TypeMemberLookup.Gather(conformer, LookupRequest.Member(sourceName, MemberVisibility.InstanceAndStatic, node), candidates);
        var source = candidates.Resolve(conformer, nativeSlotInterner: context.ProgramModel.TypeInterner);

        var resolved = Pair(conformer, slots, source);

        if(resolved.Count == 0)
        {
            context.Diagnostics.ReportAtNodeTyped(ProgramModelDiagnostics.ConformanceMappingUnsatisfied, node, null, new NameValue(sourceName), DiagnosticSnapshot.Type(conformer), new NameValue(targetName), DiagnosticSnapshot.Type(named));
        }

        return resolved;
    }

    private List<MemberMapping> Pair(ConcreteType conformer, IReadOnlyList<Slot> slots, LookupResult source)
    {
        var mappings = new List<MemberMapping>();
        var interner = context.ProgramModel.TypeInterner;

        foreach(var slot in slots)
        {
            if(slot.Property is { } propertySlot && source is PropertyResult found)
            {
                var substitution = TypeSubstitution.ForMember(null, found, interner);

                if(OverloadSignature.TypeOf(slot.Fill(propertySlot.Type)) is { } type
                    && type == OverloadSignature.TypeOf(substitution.Apply(found.Property.Type, interner)))
                {
                    mappings.Add(new PropertyMapping(found.Property, propertySlot, slot.Declarer));
                }
            }
            else if(slot.Method is { } methodSlot && source is MethodGroupResult sources)
            {
                var filled = Close(methodSlot, slot.Fill);
                var matching = sources.Methods.Where(candidate =>
                {
                    var path = sources.Paths?.GetValueOrDefault(candidate);
                    var substitution = TypeSubstitution.ForPath(null, path, interner);

                    return SlotSignatures.SameReturnPassing(methodSlot.Modifiers, candidate.Modifiers)
                        && OverloadSignature.Of(filled, TypeSubstitution.Empty, interner, exactPassing: true) is { } signature
                        && signature == OverloadSignature.Of(candidate, substitution, interner, exactPassing: true)
                        && OverloadSignature.TypeOf(filled.ReturnType, filled.TypeParametersList) is { } returnType
                        && returnType == OverloadSignature.TypeOf(substitution.Apply(candidate.ReturnType, interner), candidate.TypeParametersList);
                }).Take(2).ToList();

                if(matching.Count > 1)
                {
                    return [];
                }

                if(matching is [var method])
                {
                    mappings.Add(new MethodMapping(method, methodSlot, slot.Declarer)
                    {
                        DeclaredSlot = slot.Declared!,
                        Dispatch = NativeSlotFills.DispatchForMapping(conformer, method, interner),
                    });
                }
            }
        }

        return mappings;
    }

    /// <summary>
    /// A slot that has type parameters of its own is filled only for the comparison with the mapped member. The mapping
    /// keeps the slot as declared, because its construction is what tells the backend that the type is the slot's.
    /// </summary>
    private List<Slot> FindSlots(ConcreteType conformer, IMistType named, string name)
    {
        var slots = new List<Slot>();
        var interner = context.ProgramModel.TypeInterner;
        var reached = AbstractInheritance.Reached([named], interner).ToList();
        var fillers = TypeSlots.Closing(conformer, reached.Select(each => each.Definition));
        var parameterized = reached.Exists(each => each.Definition.TypeSlotsList.Exists(slot => slot.TypeParametersList.Count > 0));

        foreach(var (declarer, definition, closing) in reached)
        {
            var substitution = closing.Extend(fillers);

            foreach(var method in definition.MethodsList.Where(method => method.Name == name))
            {
                slots.Add(new Slot(declarer, Close(method, close), null, fill, method));
            }

            foreach(var property in definition.PropertiesList.Where(property => property.Name == name))
            {
                slots.Add(new Slot(declarer, null, Close(property, close), fill));
            }

            IMistType close(IMistType type)
            {
                return substitution.Apply(type, interner);
            }

            IMistType fill(IMistType type)
            {
                return parameterized ? TypeSlots.Applied(type, declarer, conformer) : type;
            }
        }

        return slots;
    }

    private static Method Close(Method method, Func<IMistType, IMistType> close)
    {
        var returnType = close(method.ReturnType);
        var parameters = method.ParametersList.ConvertAll(parameter => Close(parameter, close));

        if(ReferenceEquals(returnType, method.ReturnType)
            && parameters.Zip(method.ParametersList).All(pair => ReferenceEquals(pair.First, pair.Second)))
        {
            return method;
        }

        var closed = new Method(method.Name, returnType, parameters, method.Modifiers)
        {
            Scope = method.Scope,
            SequenceLengthOperation = method.SequenceLengthOperation,
            ReturnOwnership = method.ReturnOwnership,
            ReturnedLoanParameter = method.ReturnedLoanParameter,
            ConstraintOverloadName = method.ConstraintOverloadName,
            DeclaredThisTier = method.DeclaredThisTier,
            DeclaringType = method.DeclaringType,
            DeclarationNode = method.DeclarationNode,
            ClrHidesAttribute = method.ClrHidesAttribute,
        };

        closed.EnclosingConditions.AddRange(method.EnclosingConditions);
        closed.EmptyStorageConditions.AddRange(method.EmptyStorageConditions);
        closed.TypeParametersList.AddRange(method.TypeParametersList);
        closed.ContextBindingsList.AddRange(method.ContextBindingsList);
        closed.AttributesList.AddRange(method.AttributesList);
        closed.DeclaredAttributesList.AddRange(method.DeclaredAttributesList);
        return closed;
    }

    private static Parameter Close(Parameter parameter, Func<IMistType, IMistType> close)
    {
        var type = close(parameter.Type);

        if(ReferenceEquals(type, parameter.Type))
        {
            return parameter;
        }

        var closed = new Parameter(parameter.Name, type, parameter.Modifier)
        {
            IsFlattened = parameter.IsFlattened,
            RetainedOwnership = parameter.RetainedOwnership,
            IsFailed = parameter.IsFailed,
            HasNativeDefault = parameter.HasNativeDefault,
            ClrDeclaresNullable = parameter.ClrDeclaresNullable,
            ClrLeavesNull = parameter.ClrLeavesNull,
            ClrHidesAttribute = parameter.ClrHidesAttribute,
        };

        closed.AttributesList.AddRange(parameter.AttributesList);
        closed.DeclaredAttributesList.AddRange(parameter.DeclaredAttributesList);
        return closed;
    }

    private static Property Close(Property property, Func<IMistType, IMistType> close)
    {
        var type = close(property.Type);

        if(ReferenceEquals(type, property.Type))
        {
            return property;
        }

        var closed = new Property(property.Name, type, property.Modifiers)
        {
            DeclaringType = property.DeclaringType,
            DeclarationNode = property.DeclarationNode,
            Scope = property.Scope,
            Getter = property.Getter,
            Setter = property.Setter,
        };

        closed.AttributesList.AddRange(property.AttributesList);
        closed.DeclaredAttributesList.AddRange(property.DeclaredAttributesList);
        return closed;
    }

    private sealed record Slot(IMistType Declarer, Method? Method, Property? Property, Func<IMistType, IMistType> Fill, Method? Declared = null);
}