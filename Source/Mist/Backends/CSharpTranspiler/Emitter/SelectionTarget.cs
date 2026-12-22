using Mist.ProgramModel.Contracts.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal readonly record struct SelectionTarget(string Name, IMistType Type, UnitHoisting.ArgumentBinding? Loan)
{
    public string Lead => Loan is null ? $"{Name} = ref " : $"{Name} = ";

    public string Store(string location, bool readOnly)
    {
        return Loan is null
            ? $"{Lead}{location}"
            : $"{Lead}new {BorrowedCarrier.Type(Loan.Type, readOnly)}({(readOnly ? "in" : "ref")} {location})";
    }
}