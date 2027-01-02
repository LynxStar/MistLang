using System.Collections.Immutable;

namespace Mist.ProgramModel.Contracts;

public interface ICompilationUnit
{
    string SourcePath { get; }

    string RelativePath { get; }

    ImmutableArray<string> Usings { get; }

    bool HasTopLevelStatements { get; }

    ImmutableArray<string> BlockNamespaces { get; }
}