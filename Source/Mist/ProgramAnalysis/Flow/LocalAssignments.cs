using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;

namespace Mist.ProgramAnalysis.Flow;

internal sealed record LocalAssignments(
    LocalAssignmentSlots Slots,
    IReadOnlyDictionary<Method, IReadOnlySet<LocalStoragePath>> FunctionReads)
{
    public static LocalAssignments Of(object body, FlowGraph graph)
    {
        var functionReads = LocalFunctionReads.Of(graph);
        var captured = functionReads.Values.SelectMany(reads => reads).Select(read => read.Local).ToHashSet<LocalVariable>(ReferenceEqualityComparer.Instance);

        var tracked = BodyWalker.DescendantsAndSelf(body)
            .OfType<LocalDeclarationStatement>()
            .Where(declaration => declaration.Initializer is null)
            .Select(declaration => declaration.Local)
            .Concat(PatternLocals(body))
            .Concat(captured.Count == 0 ? [] : InitializedLocals(body).Where(captured.Contains))
            .Distinct<LocalVariable>(ReferenceEqualityComparer.Instance);

        return new LocalAssignments(new LocalAssignmentSlots(tracked, body), functionReads);
    }

    public static IEnumerable<LocalVariable> FunctionLocals(object body)
    {
        return PatternLocals(body).Concat(InitializedLocals(body));
    }

    private static IEnumerable<LocalVariable> PatternLocals(object body)
    {
        return BodyWalker.DescendantsAndSelf(body).OfType<Pattern>()
            .Select(pattern => pattern.Binding).OfType<LocalVariable>();
    }

    private static IEnumerable<LocalVariable> InitializedLocals(object body)
    {
        return BodyWalker.DescendantsAndSelf(body).SelectMany(node => node switch
        {
            LocalDeclarationStatement { Initializer: not null } declaration => [declaration.Local],
            TupleDeconstructionStatement deconstruction => deconstruction.Targets,
            _ => (IEnumerable<LocalVariable>)[],
        });
    }
}