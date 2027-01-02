namespace Mist.ProgramModel.Contracts;

public interface IPendingMembers
{
    int Pending { get; set; }
    void Supply(int part);
}