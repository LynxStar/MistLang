using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

internal readonly record struct UnwrittenRef(Expression Argument, Parameter Parameter, MistDiagnostic Descriptor);

/// <summary>
/// The arguments that fill a parameter the callee may write through, with no <c>ref</c> written before them
/// (ref-parameters Requirement 2.2, ownership-v3 Requirement 7.6). A <c>readonly ref</c> parameter is a tier and takes no
/// keyword, nor does a .NET <c>in</c> parameter. Only a position the author's argument list wrote is judged: an argument
/// the binder supplied has no flag recorded, and overload selection has already matched the modes where candidates compete.
/// </summary>
internal static class RefArguments
{
    public static IEnumerable<UnwrittenRef> Unwritten(object node)
    {
        return node is InvocationExpression or NewExpression ? Unwritten(ArgumentInput.Of(node)) : [];
    }

    public static UnwrittenRef? UnwrittenInChain(SourceRoot root)
    {
        if(root is not { Member: Constructor { ChainedConstructor: not null } constructor, Root: Expression argument })
        {
            return null;
        }

        return Unwritten(ArgumentInput.Of(constructor))
            .Cast<UnwrittenRef?>().FirstOrDefault(site => ReferenceEquals(site!.Value.Argument, argument));
    }

    public static MistDiagnostic? Judge(bool written, ParameterModifier parameter)
    {
        if(written || parameter is not { IsRef: true, IsReadonly: false })
        {
            return null;
        }

        return SlotBorrowArguments.NeedsRef(written, parameter) ? ProgramAnalysisDiagnostics.SlotBorrowWithoutRef : ProgramAnalysisDiagnostics.RefArgumentWithoutRef;
    }

    private static IEnumerable<UnwrittenRef> Unwritten(IEnumerable<ArgumentInput> inputs)
    {
        foreach(var input in inputs)
        {
            if(input is { Formal: { } parameter, WrittenRef: { } written } && Judge(written, input.Modifier) is { } descriptor)
            {
                yield return new UnwrittenRef(input.Source, parameter, descriptor);
            }
        }
    }
}