using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// Where an implied default stands among a type's written static initializers: ahead of all of them, since any may read
/// the static, except that a default reading one of the type's own statics follows it. A pure default may read a
/// readonly static, which holds nothing until its initializer has run.
/// </summary>
internal static class StaticDefaultOrder
{
    public static IReadOnlyList<object> Of(IEnumerable<object> written)
    {
        var members = written.ToList();
        var stamps = members.FindAll(member => member switch
        {
            Field { Modifiers.IsStatic: true, Initializer: null } field => StaticEnumFields.Needs(field.Type),
            Property { Modifiers.IsStatic: true, Initializer: null, HasBackingStorage: true } property => StaticEnumFields.Needs(property.Type),
            _ => false,
        });
        return stamps.Count == 0 ? Order(members) : [.. stamps, .. Order([.. members.Except(stamps, ReferenceEqualityComparer.Instance)])];
    }

    private static IReadOnlyList<object> Order(List<object> members)
    {
        var pending = members.Where(StaticDefaults.IsImplied).Select(member => (Member: member, Awaited: Awaited(member, members))).ToList();
        if(pending.Count == 0)
        {
            return members;
        }

        var ordered = new List<object>();
        settle();

        foreach(var member in members.Where(member => !StaticDefaults.IsImplied(member)))
        {
            ordered.Add(member);
            settle();
        }

        return [.. pending.Select(entry => entry.Member), .. ordered];

        void settle()
        {
            while(pending.FindIndex(entry => !entry.Awaited.Except(ordered, ReferenceEqualityComparer.Instance).Any()) is >= 0 and var ready)
            {
                ordered.Add(pending[ready].Member);
                pending.RemoveAt(ready);
            }
        }
    }

    private static List<object> Awaited(object member, List<object> members)
    {
        var reads = new Reads();
        reads.Build((member as Field)?.Type ?? ((Property)member).Type);
        return [.. members.Where(other => !ReferenceEquals(other, member) && reads.Statics.Contains(other)
            && (StaticDefaults.IsImplied(other) || other is Field { Initializer: not null } or Property { Initializer: not null }))];
    }

    private sealed class Reads
    {
        private readonly HashSet<object> visiting = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<(ConcreteType, string)> built = [];

        public HashSet<object> Statics { get; } = new(ReferenceEqualityComparer.Instance);

        public void Build(IMistType written)
        {
            var type = Requirement.Unrefined(written);
            if(Defaultability.TupleStorage(type) is { } tuple)
            {
                foreach(var element in tuple.ElementTypes)
                {
                    Build(element);
                }

                return;
            }

            if(Defaultability.DeclarationOf(type) is not { } declaration || !built.Add((declaration, type.FullyQualifiedName)))
            {
                return;
            }

            var closing = TypeSubstitution.ForReceiver(type as ConstructedType);
            if(declaration.BaseType is { } parent)
            {
                Build(closing.Apply(parent, interner: null));
            }

            foreach(var assignment in DefaultSynthesis.Assignments(declaration))
            {
                if(assignment.Value is { } value)
                {
                    Visit(value, closing);
                    continue;
                }

                Build(closing.Apply(assignment.Binding?.BoundType ?? assignment.Storage.Type, interner: null));
                assignment.Binding?.NestedEntries.OfType<DefaultValueEntry>().ToList().ForEach(entry => Visit(entry.Value, closing));
            }
        }

        private void Visit(object? body, TypeSubstitution closing)
        {
            if(body is null || !visiting.Add(body))
            {
                return;
            }

            foreach(var node in PurityJudge.ScopeNodes(body))
            {
                switch(node)
                {
                    case FieldReferenceExpression { Field: var field }:
                        Read(field, closing);
                        break;
                    case PropertyReferenceExpression { Property: var property }:
                        Read(property, closing);
                        break;
                    case MemberAccessExpression { Member: FieldResult { Field: var field } }:
                        Read(field, closing);
                        break;
                    case MemberAccessExpression { Member: PropertyResult { Property: var property } }:
                        Read(property, closing);
                        break;
                    case InvocationExpression { Method.Body: { } called }:
                        Visit(called, closing);
                        break;
                    case NewExpression creation:
                        var created = closing.Apply(creation.Type, interner: null);
                        Build(created);
                        Visit(creation.Constructor?.Body, TypeSubstitution.ForReceiver(created as ConstructedType));
                        break;
                    case DefaultExpression @default:
                        Build(closing.Apply(@default.Type, interner: null));
                        break;
                }
            }

            _ = visiting.Remove(body);
        }

        private void Read(object member, TypeSubstitution closing)
        {
            _ = Statics.Add(member);
            Visit((member as Property)?.Getter?.Body, closing);
            Visit((member as Property)?.Getter?.ExpressionBody, closing);
        }
    }
}