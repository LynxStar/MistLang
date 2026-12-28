using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Storm.Runtime;

namespace Mist.ProgramAnalysis.Rules;

internal static partial class ReadonlyLocalReceivers
{
    public static Expression? PatternReceiver(object parent, object child, Expression? scrutinee)
    {
        if(child is not (Pattern or PropertySubpattern or ListPatternElement or SwitchArm))
        {
            return null;
        }

        return parent switch
        {
            IsPatternExpression test => test.Scrutinee,
            SwitchExpression match => match.Scrutinee,
            PropertySubpattern { IsMemberFailed: true } => null,
            _ => scrutinee,
        };
    }

    public static ReadonlyCall? MutableImplicitCall(FlowGraphs flowGraphs,
        object site, Expression? scrutinee, Func<Method, bool> methodIsReadonly,
        Func<Property, bool> propertyIsReadonly, Func<Indexer, bool> indexerIsReadonly, bool includeDirectParameters = false,
        CloneDerivation? clones = null, Func<Expression, string?>? describe = null)
    {
        ReadonlyCall? check(Expression? receiver, object? member)
        {
            return member switch
            {
                Method { Modifiers.IsStatic: false } method
                    => MutableMember(flowGraphs, receiver, method, method => KeepsReceiver(receiver, method, methodIsReadonly), method.Name, includeDirectParameters: includeDirectParameters, clones: clones, includeConstrained: site is not (Pattern or PropertySubpattern), describe: describe),
                Property { Getter: not null } property
                    => MutableMember(flowGraphs, receiver, property, propertyIsReadonly, property.Name, includeDirectParameters: includeDirectParameters, clones: clones, includeConstrained: site is not (Pattern or PropertySubpattern), describe: describe),
                Indexer { Getter: not null } indexer
                    => MutableMember(flowGraphs, receiver, indexer, indexerIsReadonly, "this[]", includeDirectParameters: includeDirectParameters, clones: clones, includeConstrained: site is not (Pattern or PropertySubpattern), describe: describe),
                _ => null,
            };
        }

        return site switch
        {
            PropertySubpattern property => check(scrutinee, PatternCalls.GetterOf(property)),
            ListPattern list => PatternCalls.Of(list).Select(member => check(scrutinee, member)).FirstOrDefault(call => call.HasValue),
            FunctionReferenceExpression bound => check(bound.Receiver, bound.Method),
            ForEachStatement loop when new IterationCalls(loop) is { Open: { } get } calls => check(loop.Collection, get)
                ?? (get.Modifiers.IsRef ? calls.OnEnumerator().Select(member => check(loop.Collection, member)).FirstOrDefault(call => call.HasValue) : null),
            _ => null,
        };
    }

    public static IEnumerable<(SyntaxNode At, ReadonlyCall Call)> MutableConstrainedReads(FlowGraphs flowGraphs,
        object site, Func<Method, bool> methodIsReadonly, Func<Property, bool> propertyIsReadonly, Func<Indexer, bool> indexerIsReadonly)
    {
        var scrutinee = site switch
        {
            IsPatternExpression test => test.Scrutinee,
            SwitchExpression match => match.Scrutinee,
            _ => null,
        };

        if(scrutinee is null || HeldBy(flowGraphs, scrutinee, includeDirectParameters: true, includeConstrained: false) is not null)
        {
            yield break;
        }

        var patterns = site is SwitchExpression { Arms: var arms } ? arms.Select(arm => arm.Pattern) : [((IsPatternExpression)site).Pattern];

        foreach(var read in patterns.SelectMany(pattern => ReadonlyConstrainedReceivers.ReadsOf(flowGraphs, pattern, scrutinee)))
        {
            var name = read.Members.Where(member => ValueWrites.By(flowGraphs, member)).Select(member => member switch
            {
                Property { Getter: not null } property when !propertyIsReadonly(property) => property.Name,
                Indexer { Getter: not null } indexer when !indexerIsReadonly(indexer) => "this[]",
                Method { Modifiers.IsStatic: false } method when !methodIsReadonly(method) => method.Name,
                _ => null,
            }).FirstOrDefault(mutable => mutable is not null);

            if(name is not null)
            {
                yield return (read.At, new ReadonlyCall(
                    ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, name, ReadonlyConstrainedReceivers.Describe(read.Parameter)));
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