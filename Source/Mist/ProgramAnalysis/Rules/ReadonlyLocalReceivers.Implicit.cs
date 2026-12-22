using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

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
        CloneDerivation? clones = null, Func<Expression, string?>? describe = null)
    {
        ReadonlyCall? check(Expression? receiver, object? member)
        {
            return member switch
            {
                Method { Modifiers.IsStatic: false } method
                    => MutableMember(receiver, method, method => KeepsReceiver(receiver, method, methodIsReadonly), method.Name, includeDirectParameters: includeDirectParameters, clones: clones, describe: describe),
                Property { Getter: not null } property
                    => MutableMember(receiver, property, propertyIsReadonly, property.Name, includeDirectParameters: includeDirectParameters, clones: clones, describe: describe),
                Indexer { Getter: not null } indexer
                    => MutableMember(receiver, indexer, indexerIsReadonly, "this[]", includeDirectParameters: includeDirectParameters, clones: clones, describe: describe),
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

    public static ReadonlyCall? MutableFormatter(Expression receiver, FormattingCallbacks callbacks, Func<Method, bool> isReadonly)
    {
        return DescribeReceiver(receiver) is { } description
            && callbacks.DirectFormatters(receiver.Type).FirstOrDefault(formatter => !KeepsReceiver(receiver, formatter, isReadonly)) is { } mutable
            ? new ReadonlyCall(ProgramAnalysisDiagnostics.ReadonlyParameterCallsMutable, mutable.Name, description)
            : null;
    }
}