using Mist.Common.Diagnostics;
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

    public static ReadonlyCall? MutableImplicitCall(
        object site, Expression? scrutinee, Func<Method, bool> methodIsReadonly,
        Func<Property, bool> propertyIsReadonly, Func<Indexer, bool> indexerIsReadonly, bool includeDirectParameters = false,
        CloneDerivation? clones = null)
    {
        ReadonlyCall? check(Expression? receiver, object? member)
        {
            return member switch
            {
                Method { Modifiers.IsStatic: false } method
                    => MutableMember(receiver, method, methodIsReadonly, method.Name, includeDirectParameters: includeDirectParameters, clones: clones, includeConstrained: site is not (Pattern or PropertySubpattern)),
                Property { Getter: not null } property
                    => MutableMember(receiver, property, propertyIsReadonly, property.Name, includeDirectParameters: includeDirectParameters, clones: clones, includeConstrained: site is not (Pattern or PropertySubpattern)),
                Indexer { Getter: not null } indexer
                    => MutableMember(receiver, indexer, indexerIsReadonly, "this[]", includeDirectParameters: includeDirectParameters, clones: clones, includeConstrained: site is not (Pattern or PropertySubpattern)),
                _ => null,
            };
        }

        return site switch
        {
            PropertySubpattern property => check(scrutinee, PatternCalls.GetterOf(property)),
            ListPattern list => PatternCalls.Of(list).Select(member => check(scrutinee, member)).FirstOrDefault(call => call.HasValue),
            FunctionReferenceExpression bound => check(bound.Receiver, bound.Method),
            ForEachStatement { GetEnumerator: { } get } loop => check(loop.Collection, get)
                ?? (get.Modifiers.IsRef ? check(loop.Collection, loop.MoveNext)
                    ?? check(loop.Collection, loop.Current)
                    ?? check(loop.Collection, ClrCallbacks.DisposeOf(loop)) : null),
            _ => null,
        };
    }

    /// <summary>
    /// A nested pattern keeps the outermost scrutinee, whose type says nothing about the value the nested members
    /// are read from, so the type parameter is taken from the pattern.
    /// </summary>
    public static IEnumerable<(SyntaxNode At, ReadonlyCall Call)> MutableConstrainedReads(
        Pattern pattern, Expression? scrutinee, Func<Method, bool> methodIsReadonly, Func<Property, bool> propertyIsReadonly, Func<Indexer, bool> indexerIsReadonly)
    {
        if(ReadonlyConstrainedReceivers.Constrained(pattern.NarrowedType) is not { } parameter
            || DescribeReceiver(scrutinee, includeDirectParameters: true, includeConstrained: false) is not null)
        {
            yield break;
        }

        IEnumerable<(SyntaxNode At, object? Member)> reads = pattern switch
        {
            PropertyPattern properties => properties.Subpatterns.Select(read => (read.Node, (object?)PatternCalls.GetterOf(read))),
            ListPattern list => PatternCalls.Of(list).Select(member => (list.Node, (object?)member)),
            _ => [],
        };

        foreach(var (at, member) in reads)
        {
            var name = member switch
            {
                Property { Getter: not null } property when !propertyIsReadonly(property) => property.Name,
                Indexer { Getter: not null } indexer when !indexerIsReadonly(indexer) => "this[]",
                Method { Modifiers.IsStatic: false } method when !methodIsReadonly(method) => method.Name,
                _ => null,
            };

            if(name is not null)
            {
                yield return (at, new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, name, ReadonlyConstrainedReceivers.Describe(parameter)));
            }
        }
    }

    public static ReadonlyCall? MutableFormatter(Expression receiver, FormattingCallbacks callbacks, Func<Method, bool> isReadonly)
    {
        return DescribeReceiver(receiver) is { } description
            && callbacks.DirectFormatters(receiver.Type).FirstOrDefault(formatter => !isReadonly(formatter)) is { } mutable
            ? new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, mutable.Name, description)
            : null;
    }
}