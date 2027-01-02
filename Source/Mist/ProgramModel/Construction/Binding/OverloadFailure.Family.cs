using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramModel.Construction.Binding;

internal static partial class OverloadFailure
{
    private sealed class Family<T>(IReadOnlyList<T> candidates) : IOverloadDescriptionFamily
        where T : class, IOverload
    {
        public int Count => candidates.Count;

        public IReadOnlyList<IParameter> Parameters(int index)
        {
            return candidates[index].ParametersList;
        }

        public IReadOnlyList<ITypeParameter> TypeParameters(int index)
        {
            return candidates[index].TypeParametersList;
        }

        public IReadOnlyList<ITypeParameter> EnclosingConditions(int index)
        {
            return (candidates[index] as Method)?.EnclosingConditions ?? [];
        }

        public bool IsMethod(int index)
        {
            return candidates[index] is Method;
        }

        public bool HasConditionName(int index)
        {
            return candidates[index] is Method { ConstraintOverloadName: not null };
        }

        public bool HasFailedParameter(int index)
        {
            return candidates[index].ParametersList.Exists(parameter => parameter.IsFailed);
        }

        public bool ConditionsSetApart()
        {
            return InheritedConditions.SetApart(candidates);
        }

        public bool InDifferentNamespaces(int left, int right)
        {
            return ExtensionRanking.InDifferentNamespaces(candidates[left], candidates[right]);
        }

        public string ExtensionName(int index)
        {
            var method = (Method)(IOverload)candidates[index];
            return $"{method.ReceiverBlock?.NamespaceName}.{method.Name}";
        }

        public string Identity(int index)
        {
            return DiagnosticSnapshot.Symbol(candidates[index], "").Identity;
        }

        public string SourceType(IMistType subject)
        {
            return TypeDisplay.Mist(subject);
        }

        public string QualifiedType(IMistType subject)
        {
            return TypeDisplay.QualifiedMist(subject, writtenArguments: null);
        }

        public string StructuralType(IMistType subject)
        {
            return TypeDisplay.Structural(subject);
        }
    }
}