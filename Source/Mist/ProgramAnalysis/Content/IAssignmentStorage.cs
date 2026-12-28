using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis.Content;

internal interface IAssignmentStorage
{
    IEnumerable<object> Leaves();

    IAssignmentStorage? Project(Field field);
}