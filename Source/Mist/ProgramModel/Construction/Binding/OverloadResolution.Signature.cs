using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Binding;

internal static partial class OverloadResolution
{
    internal static bool PrefersFixedTypeArity(IOverload left, IOverload right, int? statedTypeArity, int parameterCount)
    {
        return SignatureOrder.PrefersFixedTypeArity(
            new DeclaredSignature(left), new DeclaredSignature(right), statedTypeArity, parameterCount, RankingRelations.Instance);
    }

    internal static bool MoreSpecificSignature(IOverload left, IOverload right, int count)
    {
        return SignatureOrder.IsMoreSpecific(new DeclaredSignature(left), new DeclaredSignature(right), count, RankingRelations.Instance);
    }

    private static IMistType ParameterTypeAt(IOverload declared, int argumentCount, int index)
    {
        return declared.ParametersList[ValuePack.SlotOf(declared.ParametersList, argumentCount, index)].Type;
    }

    private sealed class DeclaredSignature(IOverload declared) : IRankedSignature
    {
        public int TypeParameterCount => declared.TypeParametersList.Count;

        public bool HasPack => declared.TypeParametersList.Exists(parameter => parameter.IsPack);

        public IMistType ParameterType(int argumentCount, int index)
        {
            return ParameterTypeAt(declared, argumentCount, index);
        }
    }
}