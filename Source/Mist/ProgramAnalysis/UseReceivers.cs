using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;

namespace Mist.ProgramAnalysis;

/// <summary>
/// The type each member use reaches its member through, or null for a bare name and a static member. An
/// initializer entry and a subpattern hold no receiver, so the construction or pattern around them answers.
/// </summary>
internal sealed class UseReceivers
{
    private readonly Dictionary<object, IMistType> containers = new(ReferenceEqualityComparer.Instance);

    public UseReceivers(IEnumerable<object> nodes)
    {
        foreach(var node in nodes)
        {
            switch(node)
            {
                case NewExpression creation:
                    Contain(creation.Initializer, creation.Type);
                    break;

                case PropertyPattern pattern:
                    Contain(pattern.Subpatterns, pattern.NarrowedType);
                    break;
            }
        }
    }

    public IMistType? Of(object use)
    {
        return use switch
        {
            MemberAccessExpression access => access.BoundReceiverType ?? Through(access.Receiver),
            InvocationExpression { Receiver: MemberAccessExpression callee } => Of(callee),
            FunctionReferenceExpression { Receiver: { } receiver } => Through(receiver),
            IndexExpression index => Through(index.Receiver),
            ListPattern list => list.NarrowedType,
            _ => containers.GetValueOrDefault(use),
        };
    }

    private static IMistType? Through(Expression receiver)
    {
        return receiver is TypeReferenceExpression ? null : receiver.Type;
    }

    private void Contain(IEnumerable<object> uses, IMistType type)
    {
        foreach(var use in uses)
        {
            containers[use] = type;
        }
    }
}