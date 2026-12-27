using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Mist.ProgramModel;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Staged.Data;

public sealed class UnsupportedConstructException : NotSupportedException
{
    public UnsupportedConstructException()
    {
    }

    public UnsupportedConstructException(string message) : base(message)
    {
    }

    public UnsupportedConstructException(string message, Exception innerException) : base(message, innerException)
    {
    }
}