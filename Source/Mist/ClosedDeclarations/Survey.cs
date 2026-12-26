using System.Collections;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Model = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.ClosedDeclarations;

internal static class Survey
{
    public static void Record(Model result, IEnumerable<object> declarations, SlotRefinements refinements, NodeCopies nodes)
    {
        if(Environment.GetEnvironmentVariable("MIST_SPIKE_CLOSED_REPORT") is not { } path)
        {
            return;
        }

        var types = declarations.OfType<ConcreteType>().ToHashSet();
        var methods = declarations.OfType<Method>().Concat(types.SelectMany(type => type.EnumerateDelegates())).ToHashSet();
        var oldTypes = types.Select(NodeCopies.Original).ToHashSet();
        var oldMethods = methods.Select(NodeCopies.Original).ToHashSet();
        var bodies = SourceBodies.Of(result).ToList();
        var copies = bodies.Where(body => (body.Owner is ConcreteType owner && types.Contains(owner))
            || (body.Member is Method method && methods.Contains(method))).ToList();
        var all = bodies.SelectMany(body => BodyWalker.DescendantsAndSelf(body.Root)).ToHashSet(ReferenceEqualityComparer.Instance);
        var copied = copies.SelectMany(body => BodyWalker.DescendantsAndSelf(body.Root)).ToHashSet(ReferenceEqualityComparer.Instance);
        var changed = all.Where(node => !ReferenceEquals(node, NodeCopies.Original(node))).Select(NodeCopies.Original).ToHashSet(ReferenceEqualityComparer.Instance);
        var accesses = all.OfType<MemberAccessExpression>();
        var calls = all.OfType<InvocationExpression>().Select(call => call.Method).Concat(all.OfType<FunctionReferenceExpression>().Select(reference => reference.Method))
            .Concat(all.OfType<NewExpression>().Select(creation => creation.Constructor)).OfType<Method>().ToList();
        var mentioned = methods.SelectMany(method => method.ParametersList.Select(p => p.Type).Append(method.ReturnType))
            .Concat(types.SelectMany(type => type.FieldsList.Select(field => field.Type).Concat(type.PropertiesList.Select(property => property.Type))))
            .Concat(copied.OfType<Expression>().Select(expression => expression.Type))
            .Concat(copied.OfType<LocalDeclarationStatement>().Select(local => local.Local.Type))
            .Concat(copied.OfType<Pattern>().Select(pattern => pattern.NarrowedType));

        bool old(IMistType? type)
        {
            return (type is ConstructedType construction ? construction.Definition : type) is ConcreteType concrete && oldTypes.Contains(concrete);
        }

        var rows = new List<string>
        {
            $"types {types.Count} methods including constructors {methods.Count} roots {copies.Count}",
            $"body nodes {copied.Count} without origin {copied.Count(node => ReferenceEquals(node, NodeCopies.Original(node)))}",
            $"open type positions {mentioned.Count(type => TypeParameterOccurrences.In(type).Count > 0)}",
            $"calls and constructions to copies {calls.Count(methods.Contains)} to originals {calls.Count(oldMethods.Contains)}",
            $"old expression types {all.OfType<Expression>().Count(e => old(e.Type))}",
            $"old field and property targets {accesses.Count(a => (a.Member is FieldResult f && old(f.Field.DeclaringType)) || (a.Member is PropertyResult p && old(p.Property.DeclaringType)))}",
        };

        foreach(var field in nodes.Fields(refinements))
        {
            if(field.GetValue(refinements) is IDictionary table)
            {
                var overlap = table.Keys.Cast<object>().Count(key => changed.Contains(key is ValueTuple<Expression, IMistType> pair ? pair.Item1 : key));
                rows.Add($"refinements {field.Name} {overlap} changed keys of {table.Count}");
            }
        }

        File.WriteAllLines(path + ".nodes", rows);
    }
}