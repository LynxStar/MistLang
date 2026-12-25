using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction;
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
        private readonly HashSet<object> seen = new(ReferenceEqualityComparer.Instance);

        public HashSet<object> Statics { get; } = new(ReferenceEqualityComparer.Instance);

        public void Build(IMistType written)
        {
            var type = Requirement.Unrefined(written);
            (type as ConstructedType)?.TypeArguments.ToList().ForEach(Build);
            (type as ITupleType)?.ElementTypes.ToList().ForEach(Build);

            if(Defaultability.DeclarationOf(type) is not { } declaration || !seen.Add(declaration))
            {
                return;
            }

            if(declaration.BaseType is { } parent)
            {
                Build(parent);
            }

            foreach(var assignment in DefaultSynthesis.Assignments(declaration))
            {
                Build(assignment.Binding?.BoundType ?? assignment.Storage.Type);
                Visit(assignment.Value);
                assignment.Binding?.NestedEntries.OfType<DefaultValueEntry>().ToList().ForEach(entry => Visit(entry.Value));
            }
        }

        private void Visit(object? body)
        {
            if(body is null || !seen.Add(body))
            {
                return;
            }

            foreach(var node in BodyWalker.DescendantsAndSelf(body))
            {
                switch(node)
                {
                    case FieldReferenceExpression { Field: var field }:
                        Read(field);
                        break;
                    case PropertyReferenceExpression { Property: var property }:
                        Read(property);
                        break;
                    case MemberAccessExpression { Member: FieldResult { Field: var field } }:
                        Read(field);
                        break;
                    case MemberAccessExpression { Member: PropertyResult { Property: var property } }:
                        Read(property);
                        break;
                    case InvocationExpression { Method.Body: { } called }:
                        Visit(called);
                        break;
                    case NewExpression creation:
                        Build(creation.Type);
                        Visit(creation.Constructor?.Body);
                        break;
                    case DefaultExpression @default:
                        Build(@default.Type);
                        break;
                }
            }
        }

        private void Read(object member)
        {
            _ = Statics.Add(member);
            Visit((member as Property)?.Getter?.Body);
            Visit((member as Property)?.Getter?.ExpressionBody);
        }
    }
}