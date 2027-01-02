using Mist.Common.Diagnostics;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction.Scaffolding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed class ConformanceEntities(BuilderContext context, ScopeResolver scopeResolver, PendingConformance pending) : IConformanceEntities
{
    private readonly WithDeclarationNode node = pending.Declaration;
    private readonly TypeInterner interner = context.ProgramModel.TypeInterner;

    public IMistType ResolveConformer()
    {
        return scopeResolver.ResolveNamedType(node.TypeName.Lexeme, pending.Scope, node);
    }

    public NamedAbstract ResolveAbstract()
    {
        var (definition, arguments) = scopeResolver.ResolveAbstract(node.AbstractName.Lexeme, node.AbstractTypeArgs, pending.Scope, node);

        return new NamedAbstract(definition, arguments);
    }

    public bool IsFailed(IMistType resolved)
    {
        return resolved is ErrorType;
    }

    public IMistType Construct(IMistType conforming, IMistType definition, IReadOnlyList<IMistType> arguments)
    {
        var closures = context.ProgramModel.ConstructorConstraintClosures;
        if(conforming is MistType subject)
        {
            closures.MarkSite(node, ClosingSite.Conformance, subject);
        }

        closures.RecordType(definition, arguments, node, boundIn: pending.Scope);

        return interner.GetOrCreateConstructedType(definition, arguments);
    }

    public IReadOnlyList<ReachedAbstract> Reached(IConcreteType conformer, IMistType named)
    {
        var reached = AbstractInheritance.Reached([named], interner).ToList();
        var fillers = TypeSlots.Closing((ConcreteType)conformer, reached.Select(each => each.Definition));

        return [.. reached.Select(each => new ReachedAbstract(
            each.Type, each.Definition, new ConformanceClosing(each.Substitution.Extend(fillers), interner)))];
    }

    public LookupResult Find(IConcreteType conformer, MemberMappingNode mapping)
    {
        var type = (ConcreteType)conformer;
        var candidates = new CandidateSet();
        TypeMemberLookup.Gather(type, LookupRequest.Member(mapping.SourceName.Lexeme, MemberVisibility.InstanceAndStatic, node), candidates);

        return candidates.Resolve(type, nativeSlotInterner: interner);
    }

    public IReadOnlyList<IMethod>? MethodsOf(LookupResult source)
    {
        return (source as MethodGroupResult)?.Methods;
    }

    public IConformanceClosing ClosingOfProperty(PropertyResult source)
    {
        return new ConformanceClosing(TypeSubstitution.ForMember(null, source, interner), interner);
    }

    public IConformanceClosing ClosingOfMethod(LookupResult source, IMethod method)
    {
        var path = ((MethodGroupResult)source).Paths?.GetValueOrDefault((Method)method);

        return new ConformanceClosing(TypeSubstitution.ForPath(null, path, interner), interner);
    }

    public IMistType Applied(IMistType written, IMistType declarer, IConcreteType conformer)
    {
        return TypeSlots.Applied(written, declarer, conformer);
    }

    public string? MethodSignature(IMethod method, IConformanceClosing? closing)
    {
        return OverloadSignature.Of(
            (Method)method, (closing as ConformanceClosing)?.Substitution ?? TypeSubstitution.Empty, interner, exactPassing: true);
    }

    public string? TypeSignature(IMistType written, IMethod? within)
    {
        return OverloadSignature.TypeOf(written, (within as Method)?.TypeParametersList);
    }

    public IMethod CopyMethod(IMethod method, IMistType returnType, IReadOnlyList<IParameter> parameters)
    {
        var declared = (Method)method;
        var closed = new Method(declared.Name, returnType, [.. parameters.Cast<Parameter>()], declared.Modifiers)
        {
            Scope = declared.Scope,
            SequenceLengthOperation = declared.SequenceLengthOperation,
            ReturnOwnership = declared.ReturnOwnership,
            ReturnedLoanParameter = declared.ReturnedLoanParameter,
            ConstraintOverloadName = declared.ConstraintOverloadName,
            DeclaredThisTier = declared.DeclaredThisTier,
            DeclaringType = declared.DeclaringType,
            DeclarationNode = declared.DeclarationNode,
            ClrHidesAttribute = declared.ClrHidesAttribute,
        };

        closed.EnclosingConditions.AddRange(declared.EnclosingConditions);
        closed.EmptyStorageConditions.AddRange(declared.EmptyStorageConditions);
        closed.TypeParametersList.AddRange(declared.TypeParametersList);
        closed.ContextBindingsList.AddRange(declared.ContextBindingsList);
        closed.AttributesList.AddRange(declared.AttributesList);
        closed.DeclaredAttributesList.AddRange(declared.DeclaredAttributesList);
        return closed;
    }

    public IParameter CopyParameter(IParameter parameter, IMistType closed)
    {
        var declared = (Parameter)parameter;
        var copy = new Parameter(declared.Name, closed, declared.Modifier)
        {
            IsFlattened = declared.IsFlattened,
            RetainedOwnership = declared.RetainedOwnership,
            IsFailed = declared.IsFailed,
            HasNativeDefault = declared.HasNativeDefault,
            ClrDeclaresNullable = declared.ClrDeclaresNullable,
            ClrLeavesNull = declared.ClrLeavesNull,
            ClrHidesAttribute = declared.ClrHidesAttribute,
        };

        copy.AttributesList.AddRange(declared.AttributesList);
        copy.DeclaredAttributesList.AddRange(declared.DeclaredAttributesList);
        return copy;
    }

    public IProperty CopyProperty(IProperty property, IMistType closed)
    {
        var declared = (Property)property;
        var copy = new Property(declared.Name, closed, declared.Modifiers)
        {
            DeclaringType = declared.DeclaringType,
            DeclarationNode = declared.DeclarationNode,
            Scope = declared.Scope,
            Getter = declared.Getter,
            Setter = declared.Setter,
        };

        copy.AttributesList.AddRange(declared.AttributesList);
        copy.DeclaredAttributesList.AddRange(declared.DeclaredAttributesList);
        return copy;
    }

    public IMemberMapping MapMethod(IConcreteType conformer, IMethod source, IMethod target, IMethod declared, IMistType declarer)
    {
        return new MethodMapping((Method)source, (Method)target, declarer)
        {
            DeclaredSlot = (Method)declared,
            Dispatch = NativeSlotFills.DispatchForMapping((ConcreteType)conformer, (Method)source, interner),
        };
    }

    public IMemberMapping MapProperty(IProperty source, IProperty target, IMistType declarer)
    {
        return new PropertyMapping((Property)source, (Property)target, declarer);
    }

    public IConformanceDeclaration Declare(
        IConcreteType conformer, IMistType named, IReadOnlyList<IMemberMapping> mappings, IReadOnlyList<string> unresolved)
    {
        return new ConformanceDeclaration(
            conformer, named, pending.NamespaceName, [.. mappings.Cast<MemberMapping>()], unresolved, node)
        {
            Assembly = AccessSite.Of(pending.Scope).Assembly,
        };
    }

    public void AddToConformer(IConcreteType conformer, IConformanceDeclaration conformance)
    {
        ((ConcreteType)conformer).ConformancesList.Add((ConformanceDeclaration)conformance);
    }

    public void AddToProgram(IConformanceDeclaration conformance)
    {
        context.ProgramModel.ConformancesList.Add((ConformanceDeclaration)conformance);
    }

    public void Refuse(ConformanceRefusal refusal, IMistType conforming, IMistType named, MemberMappingNode? mapping)
    {
        switch(refusal)
        {
            case ConformanceRefusal.SourceNotConcrete:
                Report(ProgramModelDiagnostics.ConformanceSourceNotConcrete, DiagnosticSnapshot.Type(conforming));
                break;
            case ConformanceRefusal.TargetNotAbstract:
                Report(ProgramModelDiagnostics.ConformanceTargetNotAbstract, DiagnosticSnapshot.Type(named), DiagnosticSnapshot.Type(conforming));
                break;
            case ConformanceRefusal.UnresolvedSlot:
                Report(ProgramModelDiagnostics.ConformanceUnresolvedSlot, DiagnosticSnapshot.Type(named), new NameValue(mapping!.TargetName.Lexeme));
                break;
            case ConformanceRefusal.UnsatisfiedMapping:
                Report(ProgramModelDiagnostics.ConformanceMappingUnsatisfied, new NameValue(mapping!.SourceName.Lexeme),
                    DiagnosticSnapshot.Type(conforming), new NameValue(mapping.TargetName.Lexeme), DiagnosticSnapshot.Type(named));
                break;
            default:
                break;
        }
    }

    private void Report(MistDiagnostic descriptor, params ReadOnlySpan<SlotValue> arguments)
    {
        context.Diagnostics.ReportAtNodeTyped(descriptor, node, null, arguments);
    }
}