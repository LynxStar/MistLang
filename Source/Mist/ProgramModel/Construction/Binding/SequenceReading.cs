using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class SequenceClosing(TypeSubstitution substitution, TypeInterner? interner) : ISequenceClosing
{
    public static readonly SequenceClosing Unclosed = new(TypeSubstitution.Empty, interner: null);

    public TypeSubstitution Substitution { get; } = substitution;

    public IMistType Apply(IMistType written)
    {
        return Substitution.Apply(written, interner);
    }

    public ISequenceClosing Within(IConstructedType enclosing)
    {
        return With(Substitution.ThroughPath([(ConstructedType)enclosing], interner));
    }

    public ISequenceClosing Bind(IMemberType definition, IReadOnlyList<IMistType> arguments)
    {
        return With(Substitution.Extend(TypeSubstitution.ForParameters(((MemberType)definition).TypeParametersList, arguments)));
    }

    public bool Conforms(IMemberType declaration, IMistType listed)
    {
        return CopyingMembers.Conforms((MemberType)declaration, listed, Substitution);
    }

    private SequenceClosing With(TypeSubstitution extended)
    {
        return ReferenceEquals(extended, Substitution) ? this : new SequenceClosing(extended, interner);
    }
}

internal sealed class SequenceFacts : ISequenceFacts
{
    public static readonly SequenceFacts Instance = new();

    private SequenceFacts()
    {
    }

    public IMistType Unwrap(IMistType subject)
    {
        return Ancestry.Unwrap(subject);
    }

    public IEnumType? DeclaredEnum(IMistType subject)
    {
        return EnumClosings.Declared(subject);
    }

    public IReadOnlyList<IConformanceDeclaration> ConformancesOf(IConcreteType subject)
    {
        return ((ConcreteType)subject).ConformancesList;
    }
}

internal sealed class SequenceLifting(BuilderContext context) : ISequenceLifting
{
    public IMistType Lift(IMistType element)
    {
        return RunTimeClosings.Lift(element, context.Resolver.LookupWellKnown(WellKnownTypes.Void), context.ProgramModel.TypeInterner);
    }
}

internal sealed class LoopSteps(SyntaxNode node, Scope scope, BuilderContext context) : ILoopSteps
{
    public LookupResult Find(IMistType declaring, string name)
    {
        return TypeMemberLookup.Find((MistType)declaring, LookupRequest.Member(name, MemberVisibility.InstanceOnly, null));
    }

    public IReadOnlyList<IMethod>? MethodsOf(LookupResult found)
    {
        return (found as MethodGroupResult)?.Methods;
    }

    public ISequenceClosing ClosingOfMethod(IMistType receiver, LookupResult found, IMethod method)
    {
        var path = ((MethodGroupResult)found).Paths?.GetValueOrDefault((Method)method);
        var interner = context.ProgramModel.TypeInterner;
        return new SequenceClosing(TypeSubstitution.ForPath(receiver as ConstructedType, path, interner), interner);
    }

    public ISequenceClosing ClosingOfProperty(IMistType receiver, PropertyResult found)
    {
        var interner = context.ProgramModel.TypeInterner;
        return new SequenceClosing(TypeSubstitution.ForMember(receiver as ConstructedType, found, interner), interner);
    }

    public void RecordMethod(IMethod method, ISequenceClosing closing)
    {
        context.ProgramModel.ConstructorConstraintClosures.RecordMember(((Method)method).Scope, ((SequenceClosing)closing).Substitution, node, scope);
    }

    public void RecordProperty(PropertyResult found, ISequenceClosing closing)
    {
        context.ProgramModel.ConstructorConstraintClosures.RecordStorageMember(found, ((SequenceClosing)closing).Substitution, node, scope);
    }
}