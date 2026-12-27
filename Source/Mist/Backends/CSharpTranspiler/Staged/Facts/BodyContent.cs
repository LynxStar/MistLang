using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Facts;

internal sealed partial class BodyContent(FlowContent content)
{
    public StepContent Of(object site)
    {
        return content.Of(site);
    }

    public MemberRun Call(object site)
    {
        return Of(site).Runs.FirstOrDefault() ?? throw new UnsupportedConstructException($"unresolved call at {site.GetType().Name}");
    }

    public MemberRun? Operator(Expression site)
    {
        return Of(site).Runs is [{ Kind: RunKind.Operator or RunKind.Conversion } run, ..] ? run : null;
    }

    public Property? Getter(object site)
    {
        return Of(site).Runs.FirstOrDefault(run => run.Kind == RunKind.Get)?.Member as Property;
    }

    public IEnumerable<(int Offset, ListPatternElement? Element, Indexer? Getter, Property? Count)> List(ListPattern list)
    {
        var reads = Of(list).Pattern!;
        if(reads.HasSlice && reads.Count)
        {
            throw new UnsupportedConstructException("list pattern with a slice or optional input");
        }

        foreach(var test in reads.Tests)
        {
            if(test is ListPosition item)
            {
                var getter = Of(item.Element).Runs.FirstOrDefault()?.Member as Indexer;
                yield return (item.Offset, item.Element, getter, null);
            }
            else
            {
                yield return (list.Elements.Count, null, null, Getter(list));
            }
        }
    }

    public (IEnumerable<IGrouping<object, PropertySubpattern>> Members, IEnumerable<IEnumerable<Pattern>> Parts) SharedPaths(IEnumerable<Pattern> patterns)
    {
        return content.SharedPaths(patterns);
    }

    public PatternSuccess Match(Pattern pattern, IMistType subject)
    {
        return content.Success(pattern, subject);
    }

    public GuardedValue? Formatting(Expression site)
    {
        return content.Formatting(site);
    }

    public DependentValue ValueOf(TypeParameter slot, Method owner)
    {
        return content.ValueOf(slot, owner);
    }

    public FlowPlace Location(Expression expression)
    {
        return content.PlaceOf(expression);
    }

    public bool Leaves(Statement statement)
    {
        return content.ExitOf(statement) is not null;
    }

    public IEnumerable<WriteAction> Stores(Expression expression)
    {
        return content.Actions(expression);
    }

    public bool IsDestination(object parent, Expression child)
    {
        return content.IsDestination(parent, child);
    }

    public object? FilledSlot(AssignmentExpression assignment)
    {
        return content.FilledSlot(assignment);
    }
}