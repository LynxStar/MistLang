using Mist.ProgramModel.Construction.Binding.Expressions;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class SlotFacts(TypeInterner interner) : ISlotFacts
{
    public IEqualityComparer<ISlotCandidate> CandidateIdentity => ReferenceEqualityComparer.Instance;

    public ITypeWalkAdapter Walk => TypeWalkAdapter.Search;

    public IMistType Top => UnknownType.Instance;

    public bool IsUnknownValue(IMistType subject)
    {
        return subject is UnknownValueType;
    }

    public bool IsDependent(ITypeParameter slot)
    {
        return ((TypeParameter)slot).IsDependent;
    }

    public bool IsPack(ITypeParameter slot)
    {
        return ((TypeParameter)slot).IsPack;
    }

    public IReadOnlyList<ITypeParameter>? SlotsOf(IMistType definition)
    {
        return (definition as IHasTypeParameters)?.TypeParametersList;
    }

    public IMistType Construct(IMistType definition, IReadOnlyList<IMistType> arguments, IConstructedType? enclosing)
    {
        return interner.GetOrCreateConstructedType(definition, arguments, (ConstructedType?)enclosing);
    }

    public IMistType Function(IReadOnlyList<IMistType> inputs, IMistType result, bool isPure)
    {
        return interner.GetOrCreateFunctionType(inputs, result, isPure);
    }
}

internal sealed class SlotArgument(Expression argument, TypeInterner interner) : ISlotArgument
{
    public SyntaxNode Node => argument.Node;

    public IMistType Held => Ancestry.Unwrap(argument.Type);

    public IMistType? Contract(ITypeParameter slot)
    {
        return InstanceSlotRead.Contract((TypeParameter)slot);
    }

    public IReadOnlyList<IConstructedType>? PathTo(IMistType held, IMemberType ancestor)
    {
        return Ancestry.PathTo((MistType)held, (MemberType)ancestor);
    }

    public string Text(SyntaxNode node)
    {
        return SlotValueBinder.Written(node, "argument");
    }

    public ITrialCapture? Capture(TypeResult read, IMistType contract, ITypeParameter parameter, string writtenName)
    {
        var access = new MemberAccessExpression(argument.Node, argument, read.Type.Name, contract, member: read);
        return SlotValueBinder.Capture(access, (TypeParameter)parameter, writtenName, interner);
    }
}

internal sealed class SlotUse : ISlotUse
{
    private readonly ExtensionBlock? block;
    private readonly TypeSubstitution? blockClosing;
    private readonly Method? method;
    private readonly TypeSubstitution methodClosing;
    private readonly Expression? receiver;
    private readonly TypeInterner interner;

    public SlotUse(Method method, TypeSubstitution closing, Expression? receiver, TypeInterner interner)
    {
        this.method = method;
        methodClosing = closing;
        block = method.ClosedBlock;
        blockClosing = method.BlockClosing;
        IsStatic = method.Modifiers.IsStatic;
        this.receiver = receiver;
        this.interner = interner;
    }

    public SlotUse(ExtensionPropertyResult found, Expression receiver, TypeInterner interner)
    {
        methodClosing = TypeSubstitution.Empty;
        block = found.Block;
        blockClosing = found.BlockClosing;
        IsStatic = found.Property.Modifiers.IsStatic;
        this.receiver = receiver;
        this.interner = interner;
    }

    public bool IsStatic { get; }

    public bool HasReceiver => receiver is not null;

    public bool NamesType => receiver is TypeReferenceExpression;

    public IMistType? BlockReceiver => blockClosing is null ? null : block?.ResolvedReceiverType;

    public IReadOnlyList<ITypeParameter> BlockSlots => block?.TypeParametersList ?? [];

    public IReadOnlyList<ITypeParameter> MethodSlots => method?.TypeParametersList ?? [];

    public IReadOnlyList<IParameter> Inputs => method?.ParametersList ?? [];

    public IMistType CloseBlock(IMistType subject)
    {
        return blockClosing?.Apply(subject, interner) ?? subject;
    }

    public IMistType CloseMethod(IMistType subject)
    {
        return methodClosing.Apply(subject, interner);
    }
}