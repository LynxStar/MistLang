using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class UnionSpecialization
{
    private readonly HashSet<object> apart = new(ReferenceEqualityComparer.Instance);
    private readonly List<ConcreteType> clones = [];

    public static Accessibility StorageAccessibility(object member, Accessibility declared)
    {
        return declared is Accessibility.Private or Accessibility.Protected && active?.apart.Contains(member) == true ? Accessibility.Internal : declared;
    }

    internal static IReadOnlyCollection<object> ReachedApart()
    {
        return active?.apart ?? [];
    }

    internal static IReadOnlyCollection<ConcreteType> ClonesApart()
    {
        return active?.clones ?? [];
    }

    private void FindApart(ProgramModelClass model)
    {
        if(types.Count == 0)
        {
            return;
        }

        clones.AddRange(model.TypesByFQN.Values.OfType<ConcreteType>()
            .Where(type => type.Scope.Parent is CloneScope { Enclosing: not null } && IsWithinSpecialized(type)));
        apart.UnionWith(clones.SelectMany(SourceBodies.OfMembers)
            .SelectMany(body => BodyWalker.DescendantsAndSelf(body.Root))
            .Select(StaticMember)
            .OfType<object>());
    }

    private static bool IsWithinSpecialized(MistType type)
    {
        return type.DeclaringType is { } declaring && (Specializes(declaring) || IsWithinSpecialized(declaring));
    }

    private static object? StaticMember(object node)
    {
        return node switch
        {
            FieldReferenceExpression { Through: not null, Field: var field } => field,
            PropertyReferenceExpression { Through: not null, Property: var property } => property,
            MemberAccessExpression { Receiver: TypeReferenceExpression, Member: FieldResult { Field: var field } } => field,
            MemberAccessExpression { Receiver: TypeReferenceExpression, Member: PropertyResult { Property: var property } } => property,
            InvocationExpression { Method: { Modifiers.IsStatic: true } method, Receiver: MemberAccessExpression } => method,
            FunctionReferenceExpression { Method: { Modifiers.IsStatic: true } method, Receiver: TypeReferenceExpression } => method,
            _ => null,
        };
    }
}