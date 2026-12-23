using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Handling;

internal sealed partial class HandlingCheck
{
    private IEnumerable<HandlingUse> PassesContext(object node)
    {
        if(node is not Expression call || !values.IsOrdered)
        {
            yield break;
        }

        foreach(var called in call is FunctionReferenceExpression ? CalledMember.ClosedAt(call, null).Select(named => values.InContext(named, call)) : values.CallsAt(call))
        {
            foreach(var given in called.Context)
            {
                if(signatureOf(called) is not { } signature || (given.Value is { Type: var type } && changeability.IsGoverned(type)))
                {
                    continue;
                }

                var clause = given.Clause;
                var handed = new HandedArgument(given.Value ?? call, clause, clause.Identifier ?? "", IsByWritableReference: false);
                var held = values.HeldBy(given);
                var home = values.HomeOf(called);

                foreach(var misuse in signature.MisusesOf(clause, values.IsFollowed(home)).OrderBy(misuse => misuse.Kind))
                {
                    yield return Passed(called, handed, Closed(misuse, called, held), misuse.Kind) with
                    {
                        At = call.Node,
                        Site = call.Node,
                        IsInOwnInstance = home.Count > 0 && !signature.Misuses.Contains(misuse),
                    };
                }
            }
        }
    }

    /// <summary>
    /// The <c>Drop</c> a <c>with</c> block runs on its value when it ends. A value built around a readonly one is judged by the
    /// field that holds it, since a guard may change what is its own. One that a readonly variable names is changed by any write.
    /// </summary>
    private IEnumerable<HandlingUse> DropsContext(object node)
    {
        if(!values.IsOrdered || node is not WithBlockStatement { Value: var value } scope || HeldBy(value) is not { IsEmpty: false } held || LocalTiers.Current.IsView(scope)
            || PurityJudge.DefinitionOf(value.Type) is not ConcreteType { IsIntrinsic: false, IsDisposableDrop: false } type || OwnedTypes.DeclaredDrop(type) is not { } drop
            || CalledMember.Implied(scope, drop, value.Type) is not { } called || signatureOf(called) is not { } signature)
        {
            yield break;
        }

        var changed = signature.Misuses.SelectMany(misuse => misuse.Source is InstancePart part ? Closed(misuse, called, values.HeldIn(value, part)) : [])
            .Concat(IsNamedReadonly(values.Resolved(value)) && ValueWrites.By(drop) ? held : []);

        yield return new HandlingUse(HandlingKind.Changed, [.. changed], value.Node, value.Node, value, $"call '{drop.Name}'");
    }
}