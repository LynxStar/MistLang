using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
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

    public static Accessibility StorageAccessibility(object member, Accessibility declared)
    {
        return declared is Accessibility.Private or Accessibility.Protected && active?.apart.Contains(member) == true ? Accessibility.Internal : declared;
    }

    internal static IEnumerable<IMistType> SignaturesReachedApart()
    {
        return (active?.apart ?? []).SelectMany(member => InstancesOf(Declaring(member)).Select(TypeSubstitution.ForReceiver)
            .SelectMany(closing => NestedUnionDependencies.Written(member).Select(type => closing.Apply(type, interner: null))));
    }

    private static MemberType Declaring(object member)
    {
        return (member switch
        {
            Field field => field.DeclaringType,
            Property property => property.DeclaringType,
            _ => ((Method)member).DeclaringType,
        })!;
    }

    private static IEnumerable<object> ReachedApart(ProgramModelClass model)
    {
        return model.TypesByFQN.Values.OfType<ConcreteType>()
            .Where(type => type.Scope.Parent is CloneScope { Enclosing: not null } && IsWithinSpecialized(type))
            .SelectMany(SourceBodies.OfMembers)
            .SelectMany(body => BodyWalker.DescendantsAndSelf(body.Root))
            .Select(StaticMember)
            .OfType<object>();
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