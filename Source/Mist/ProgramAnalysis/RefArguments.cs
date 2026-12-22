using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;

namespace Mist.ProgramAnalysis;

internal readonly record struct UnwrittenRef(Expression Argument, Parameter Parameter, MistDiagnostic Descriptor);

/// <summary>
/// The arguments of an invocation, a construction or a constructor chain that fill a parameter the callee may write
/// through, with no <c>ref</c> written before them (ref-parameters Requirement 2.2, ownership-v3 Requirement 7.6). A
/// <c>readonly ref</c> parameter is a tier and takes no keyword, and so does a .NET <c>in</c> parameter. Only a position
/// the author's argument list wrote is judged: an argument the binder supplied has no flag recorded, and overload
/// selection has matched the modes already wherever two candidates stood.
/// </summary>
internal static class RefArguments
{
    public static IEnumerable<UnwrittenRef> Unwritten(object node)
    {
        return node switch
        {
            InvocationExpression invocation => Unwritten(invocation.Arguments, invocation.Parameters, invocation.WrittenRef),
            NewExpression creation => Unwritten(creation.Arguments, creation.Constructor?.ParametersList, creation.WrittenRef),
            _ => [],
        };
    }

    public static UnwrittenRef? UnwrittenInChain(SourceRoot root)
    {
        if(root is not { Member: Constructor { ChainedConstructor: { } chained } constructor, Root: Expression argument })
        {
            return null;
        }

        return Unwritten(constructor.ChainArgumentsList, chained.ParametersList, constructor.ChainWrittenRef)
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

    private static IEnumerable<UnwrittenRef> Unwritten(IReadOnlyList<Expression> arguments, IReadOnlyList<Parameter>? parameters, IReadOnlyList<bool> written)
    {
        for(var i = 0; parameters is not null && i < arguments.Count && i < written.Count; i++)
        {
            var slot = ValuePack.SlotOf(parameters, arguments.Count, i);
            if(slot >= 0 && slot < parameters.Count && Judge(written[i], parameters[slot].Modifier) is { } descriptor)
            {
                yield return new UnwrittenRef(arguments[i], parameters[slot], descriptor);
            }
        }
    }
}