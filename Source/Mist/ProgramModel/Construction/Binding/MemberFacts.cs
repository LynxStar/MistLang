using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal sealed class MemberFacts : IMemberFacts
{
    public static readonly MemberFacts Instance = new();

    private MemberFacts()
    {
    }

    public bool IsModelType(IMistType subject)
    {
        return subject is MistType;
    }

    public bool IsError(IMistType subject)
    {
        return subject is ErrorType;
    }

    public bool IsNotProjected(IMistType subject)
    {
        return subject is NotProjectedType;
    }

    public bool IsRejectedNewtype(IMistType subject)
    {
        return PriorFailure.RejectedNewtype(subject);
    }

    public bool IsTupleNewtype(IMistType subject)
    {
        return subject is TupleNewtype;
    }

    public bool IsInMist(IMistType subject)
    {
        return CloneDerivation.IsInMist(subject as MistType);
    }

    public bool IsParameterlessToString(IMethod method)
    {
        return ExtensionLookup.IsParameterlessToString((Method)method);
    }
}

internal sealed class CandidateReading : ICandidateReading
{
    public static readonly CandidateReading Instance = new();

    private CandidateReading()
    {
    }

    public CandidateForm FormOf(LookupResult candidate)
    {
        return candidate switch
        {
            MethodGroupResult => CandidateForm.Methods,
            ExtensionPropertyResult => CandidateForm.ExtensionProperty,
            EnumMemberResult => CandidateForm.EnumMember,
            VariableResult { Variable.IsReceiver: true } => CandidateForm.Receiver,
            VariableResult => CandidateForm.Variable,
            _ => CandidateForm.Other,
        };
    }

    public string NameOf(LookupResult candidate)
    {
        return candidate switch
        {
            ExtensionPropertyResult extension => extension.Property.Name,
            EnumMemberResult member => member.Member.Name,
            _ => ((VariableResult)candidate).Variable.Name,
        };
    }

    public IMistType OwnerOf(LookupResult candidate)
    {
        return ((EnumMemberResult)candidate).DeclaringType;
    }

    public string CarrierOf(LookupResult candidate)
    {
        return ((ExtensionPropertyResult)candidate).Block.CarrierName;
    }

    public string NamespaceOf(LookupResult candidate)
    {
        return ((ExtensionPropertyResult)candidate).Block.NamespaceName;
    }

    public IReadOnlyList<IMethod> MethodsOf(LookupResult candidate)
    {
        return ((MethodGroupResult)candidate).Methods;
    }

    public string TypeIdentity(IMistType subject)
    {
        return DiagnosticSnapshot.Type(subject).Identity;
    }

    public string MethodIdentity(IMethod method)
    {
        return DiagnosticSnapshot.Symbol((Method)method, method.Name).Identity;
    }

    public CandidateSymbol Unnamed(LookupResult candidate)
    {
        return new CandidateSymbol(candidate.GetType().Name, candidate.ToString() ?? "");
    }
}