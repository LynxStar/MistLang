using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Resolution;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis;

internal sealed class AnalysisModel
{
    private readonly Lazy<IReadOnlyList<ClosedTypeUse>> closedTypes;
    private readonly Lazy<SharedBodies> sharedBodies;

    public AnalysisModel(ProgramModelClass model, AnalysisScope scope, IReadOnlySet<string> sourcePaths, Lazy<IReadOnlyList<ClosedTypeUse>>? allClosings = null)
    {
        TypeInterner = model.TypeInterner;
        TypesByFQN = model.TypesByFQN;
        Extensions = model.Namespaces.Values.SelectMany(declaring => declaring.Extensions.Values).SelectMany(blocks => blocks);
        TaskDrops = model.TaskDrops;
        Clones = model.Clones.IsEmpty ? new CloneDerivation(scope.Types) : model.Clones;

        sharedBodies = new Lazy<SharedBodies>(() => SharedBodies.Of(model));

        bool includes(SyntaxNode node, Scope? boundIn)
        {
            return scope.ContainsBinding(boundIn)
                && DiagnosticHelper.ResolveLocation(node).Location.Path is { } path && sourcePaths.Contains(path)
                && (scope.Boundary?.Contains(node) ?? true);
        }

        var registry = model.ConstructorConstraintClosures;
        ConstructorConstraintClosures = new ScopedConstraintClosures(
            [.. registry.Closings.Where(closing => includes(closing.Node, closing.BoundIn))],
            [.. registry.OpenClosings.Where(closing => includes(closing.Node, closing.BoundIn))]);
        TypeClosings = [.. registry.TypeClosings.Where(closing => includes(closing.Node, closing.BoundIn))];
        OptionalApplications = new ScopedOptionalApplications(
            [.. model.OptionalApplications.Applications.Where(application => includes(application.Node, application.BoundIn))]);
        CompositeApplications = [.. model.CompositeApplications.Applications.Where(application => includes(application.Node, application.BoundIn))];

        closedTypes = new Lazy<IReadOnlyList<ClosedTypeUse>>(() =>
        {
            var closings = allClosings?.Value ?? ClosingSurvey.Of(model, scope.Bodies, sourcePaths);
            return [.. closings.Where(use => includes(use.Node, use.BoundIn))];
        });
    }

    public TypeInterner TypeInterner { get; }

    public IReadOnlyDictionary<string, IMistType> TypesByFQN { get; }

    public IEnumerable<ExtensionBlock> Extensions { get; }

    public CloneDerivation Clones { get; }

    public TaskDropRegistry TaskDrops { get; }

    public ScopedConstraintClosures ConstructorConstraintClosures { get; }

    public IReadOnlyList<TypeClosing> TypeClosings { get; }

    public IReadOnlyList<ClosedTypeUse> ClosedTypes => closedTypes.Value;

    public ScopedOptionalApplications OptionalApplications { get; }

    public IReadOnlyList<CompositeApplication> CompositeApplications { get; }

    public bool HasSharedBody(TypeParameter parameter)
    {
        return sharedBodies.Value.Holds(parameter);
    }
}

internal sealed record ScopedConstraintClosures(IReadOnlyList<TypeArgumentClosing> Closings, IReadOnlyList<TypeArgumentClosing> OpenClosings)
{
    public IEnumerable<TypeArgumentClosing> StampableOpenClosings => OpenClosings.Where(closing =>
        closing.Parameter.ConstraintsList.Exists(constraint => constraint.Kind == TypeParameterConstraintKind.Stampable));
}

internal sealed record ScopedOptionalApplications(IReadOnlyList<OptionalApplication> Applications);