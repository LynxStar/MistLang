using Mist.ProgramAnalysis;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The abstracts' slots a call does not meet only because of a constraint C# has no form of, such as readonly. C# finds
/// such a slot as good as the one the binder chose, and a cast that names the chosen abstract would box a struct, so the
/// slot takes a distinct name (<see cref="OverloadNames"/>). A program without such a call keeps every name.
/// </summary>
internal static class ErasedConstraints
{
    public static IReadOnlyCollection<Method> Rechosen(ProgramModelClass model, IEnumerable<MemberType> types)
    {
        var rivals = new HashSet<Method>(ReferenceEqualityComparer.Instance);
        var names = types.OfType<AbstractType>().SelectMany(type => type.MethodsList)
            .Where(slot => !slot.Modifiers.IsStatic && slot.TypeParametersList.Exists(parameter => !parameter.ConstraintsList.TrueForAll(IsCarried)))
            .Select(slot => slot.Name).ToHashSet(StringComparer.Ordinal);

        if(names.Count == 0)
        {
            return rivals;
        }

        foreach(var root in SourceBodies.Of(model))
        {
            foreach(var node in BodyWalker.DescendantsAndSelf(root.Root))
            {
                if(Call(node) is ({ DeclaringType: AbstractType, TypeParametersList.Count: > 0 } selected, var receiver, var arguments)
                    && names.Contains(selected.Name) && (receiver?.Type ?? root.Owner) is { } held)
                {
                    rivals.UnionWith(BoundSlots.Rechosen(held, selected, arguments, model.TypeInterner, IsCarried)
                        .Where(slot => slot.ConstraintOverloadName == selected.ConstraintOverloadName));
                }
            }
        }

        return rivals;
    }

    private static (Method? Selected, Expression? Receiver, IReadOnlyList<IMistType> Arguments)? Call(object node)
    {
        return node switch
        {
            InvocationExpression { Receiver: MemberAccessExpression access, DefaultClosing: null } call => (call.Method, access.Receiver, access.TypeArguments ?? []),
            InvocationExpression { Receiver: MethodReferenceExpression reference, DefaultClosing: null } call => (call.Method, null, reference.TypeArguments),
            FunctionReferenceExpression { DefaultClosing: null } reference => (reference.Method, reference.Receiver, reference.TypeArguments),
            _ => null,
        };
    }

    private static bool IsCarried(TypeParameterConstraint constraint)
    {
        return constraint is not KeywordConstraint
            { Kind: not (TypeParameterConstraintKind.Class or TypeParameterConstraintKind.Struct or TypeParameterConstraintKind.Stampable) };
    }
}
