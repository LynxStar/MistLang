using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal static partial class ReadonlyLocalReceivers
{
    public static ReadonlyCall? MutableImplicitCall(FlowGraphs flowGraphs,
        object site, Expression? scrutinee, Func<Method, bool> methodIsReadonly,
        Func<Property, bool> propertyIsReadonly, Func<Indexer, bool> indexerIsReadonly, bool includeDirectParameters = false,
        CloneDerivation? clones = null, Func<Expression, string?>? describe = null)
    {
        var pattern = PatternAccess.AtSite(site);

        ReadonlyCall? check(Expression? receiver, object? member)
        {
            return member switch
            {
                Method { Modifiers.IsStatic: false } method
                    => MutableMember(flowGraphs, receiver, method, method => KeepsReceiver(receiver, method, methodIsReadonly), method.Name, includeDirectParameters: includeDirectParameters, clones: clones, includeConstrained: pattern is null, describe: describe),
                Property { Getter: not null } property
                    => MutableMember(flowGraphs, receiver, property, propertyIsReadonly, property.Name, includeDirectParameters: includeDirectParameters, clones: clones, includeConstrained: pattern is null, describe: describe),
                Indexer { Getter: not null } indexer
                    => MutableMember(flowGraphs, receiver, indexer, indexerIsReadonly, "this[]", includeDirectParameters: includeDirectParameters, clones: clones, includeConstrained: pattern is null, describe: describe),
                _ => null,
            };
        }

        if(pattern is { } access)
        {
            return access.Members.Select(member => check(scrutinee, member)).FirstOrDefault(call => call.HasValue);
        }

        return SourceUse.Of(site) switch
        {
            { Deferred: { } bound } => check(bound.Receiver, bound.Method),
            { Iteration: { Open: { } get } calls } => check(calls.Loop.Collection, get)
                ?? (get.Modifiers.IsRef ? calls.OnEnumerator().Select(member => check(calls.Loop.Collection, member)).FirstOrDefault(call => call.HasValue) : null),
            _ => null,
        };
    }

    public static IEnumerable<(SyntaxNode At, ReadonlyCall Call)> MutableConstrainedReads(FlowGraphs flowGraphs,
        object site, Func<Method, bool> methodIsReadonly, Func<Property, bool> propertyIsReadonly, Func<Indexer, bool> indexerIsReadonly)
    {
        var tests = SourceUse.Of(site).Tests();
        foreach(var (pattern, scrutinee) in tests)
        {
            if(HeldBy(flowGraphs, scrutinee, includeDirectParameters: true, includeConstrained: false) is not null)
            {
                yield break;
            }

            foreach(var read in ReadonlyConstrainedReceivers.ReadsOf(flowGraphs, pattern, scrutinee))
            {
                var name = read.Access.Members.Where(member => ValueWrites.By(flowGraphs, member)).Select(member => member switch
                {
                    Property { Getter: not null } property when !propertyIsReadonly(property) => property.Name,
                    Indexer { Getter: not null } indexer when !indexerIsReadonly(indexer) => "this[]",
                    Method { Modifiers.IsStatic: false } method when !methodIsReadonly(method) => method.Name,
                    _ => null,
                }).FirstOrDefault(mutable => mutable is not null);

                if(name is not null)
                {
                    yield return (read.Access.At, new ReadonlyCall(
                        ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, name, ReadonlyConstrainedReceivers.Describe(read.Parameter)));
                }
            }
        }
    }

    public static ReadonlyCall? MutableFormatter(FlowGraphs flowGraphs, Expression receiver, FormattingCallbacks callbacks, Func<Method, bool> isReadonly)
    {
        return HeldBy(flowGraphs, receiver) is { } held
            && callbacks.DirectFormatters(flowGraphs.Clones, receiver.Type).FirstOrDefault(formatter => !KeepsReceiver(receiver, formatter, isReadonly)) is { } mutable
            ? new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, mutable.Name, held.Description)
            : null;
    }
}