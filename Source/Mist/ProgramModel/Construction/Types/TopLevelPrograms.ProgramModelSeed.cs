using System.Collections.Immutable;
using Mist.Generated;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.ProgramModel.Construction.Types;

internal interface IProgramSite
{
    IMistType ProgramType(string name, INamespaceLevel level, Accessibility accessibility, bool isStatic);
    IMistType VoidType();
    IMistType StringType();
    IMistType ArrayOf(IMistType element);
    IMethod Method(IMistType owner, string name, Accessibility accessibility, bool isStatic, IMistType returned,
        string parameter, IMistType parameterType, ImmutableArray<StatementNode> statements);
    void AddProgram(IMistType program, IMethod entry);
}

/// <summary>
/// Numbered because two files of top-level statements can share a namespace, and a type that fails to register is
/// never walked, so its statements would be emitted as nothing. No Mist identifier can spell the $.
/// </summary>
internal sealed class TopLevelPrograms
{
    private int count;

    public IMethod? Synthesize(CompilationUnitNode unit, INamespaceLevel level, IProgramSite site)
    {
        var statements = ImmutableArray.CreateBuilder<StatementNode>();
        foreach(var item in unit.Items)
        {
            if(item is StatementItemTopLevelItemNode written)
            {
                statements.Add(written.Statement);
            }
        }

        if(statements.Count == 0)
        {
            return null;
        }

        var name = "$TopLevel";
        if(count > 0)
        {
            name = $"{name}{count}";
        }

        count++;
        var program = site.ProgramType(name, level, Accessibility.Public, true);
        var returned = site.VoidType();
        var arguments = site.ArrayOf(site.StringType());
        var entry = site.Method(program, "Main", Accessibility.Public, true, returned, "args", arguments, statements.ToImmutable());
        site.AddProgram(program, entry);
        return entry;
    }
}