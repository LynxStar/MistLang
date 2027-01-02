using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramModel.Construction.Resolution;

internal sealed class ConformanceClosing(TypeSubstitution substitution, TypeInterner interner) : IConformanceClosing
{
    public TypeSubstitution Substitution => substitution;

    public IMistType Apply(IMistType written)
    {
        return substitution.Apply(written, interner);
    }

    public IReadOnlyList<IParameter>? Expand(IParameter parameter)
    {
        var declared = (Parameter)parameter;

        return ValuePack.PackParameterOf(declared) is null ? null : ValuePack.Expand([declared], substitution, interner);
    }
}