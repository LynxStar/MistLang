using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Content;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Facts;

internal sealed partial class BodyContent(FlowContent content, CompoundAssignments compounds, IEmittedConversions emitted,
    SlotRefinements? refinements = null, LocalAssignmentSlots? assignments = null)
{
    public List<(ValueConversion Kind, IMistType To)> Route(CloneDerivation clones, IMistType from, IMistType to,
        object? origin, bool explicitCast)
    {
        var route = ValueConversions.Route(from, to, origin, explicitCast, emitted.Unions)
            ?? throw new UnsupportedConstructException("conversion: analysis gives no route");
        foreach(var step in route)
        {
            if(TypeClasses.Of(step.To, clones, owned: true).Refusal is { } refusal)
            {
                throw new UnsupportedConstructException($"conversion: {step.Kind} with unsupported storage ({refusal})");
            }
        }

        return route;
    }

    public IAssignmentStorage? StorageOf(LocalVariable local)
    {
        return assignments?.StorageOf(local);
    }

    public IReadOnlyList<SlotTest>? SlotTests(IMistType subject, PatternSuccess match)
    {
        return content.SlotTests(subject, match, refinements);
    }

    public IReadOnlyList<SlotTest>? SlotTests(IMistType subject, IMistType target)
    {
        return RuntimeValues.Tests(subject, target, refinements);
    }

    public IReadOnlyList<SlotTest>? PatternTests(IMistType carrier, IMistType target, IMistType written)
    {
        return RuntimeValues.PatternTests(carrier, target, written, refinements);
    }

    public IMistType? Entry(object? origin, IMistType stored)
    {
        return origin is Expression expression ? content.Entry(expression, stored, refinements) : null;
    }

    public StepContent Of(object site)
    {
        return content.Of(site);
    }

    private readonly Dictionary<Block, RefLocalScopes> scopes = new(ReferenceEqualityComparer.Instance);

    private RefLocalScopes Scopes(Block body)
    {
        if(!scopes.TryGetValue(body, out var reading))
        {
            reading = RefLocalScopes.Of(emitted, body, compounds);
            scopes.Add(body, reading);
        }

        return reading;
    }

    public bool Scoped(Block body, LocalVariable local)
    {
        return Scopes(body).RequiresScoped(local);
    }

    public int? PackLength(MemberAccessExpression access)
    {
        return content.PackLength(access);
    }

    public InputPack? Pack(MemberRun run)
    {
        return content.Pack(run);
    }

    public FlowWrite Introduction(TupleDeconstructionStatement tuple, LocalVariable target)
    {
        return content.At(new FlowStep(FlowStepKind.Introduce, tuple, target)).Writes.Single();
    }

    public MemberRun Call(object site)
    {
        return Of(site).Runs.FirstOrDefault() ?? throw new UnsupportedConstructException($"unresolved call at {site.GetType().Name}");
    }

    public MemberRun? Operator(Expression site)
    {
        return content.At(new FlowStep(FlowStepKind.Evaluate, site)).Runs is [{ Kind: RunKind.Operator or RunKind.Conversion } run, ..] ? run : null;
    }

    public Property? Getter(object site)
    {
        return Of(site).Runs.FirstOrDefault(run => run.Kind == RunKind.Get)?.Member as Property;
    }

    public (IEnumerable<IGrouping<object, PropertySubpattern>> Members, IEnumerable<IEnumerable<Pattern>> Parts, IEnumerable<Property> Counts) SharedPaths(IEnumerable<Pattern> patterns)
    {
        return content.SharedPaths(patterns);
    }

    public static int? TuplePosition(PropertySubpattern sub, IMistType subject)
    {
        return FlowContent.DeclarationOf(sub) is Field field ? FlowContent.TupleField(subject, field)?.Index : null;
    }

    public TupleRead Tuple(TuplePattern pattern, IMistType subject)
    {
        return content.Tuple(pattern, subject);
    }

    public PatternSuccess Match(Pattern pattern, IMistType subject)
    {
        return content.Success(pattern, subject);
    }

    public GuardedValue? Formatting(Expression site)
    {
        return content.Formatting(site);
    }

    public IMistType? ProjectedValue(Expression access)
    {
        return content.ProjectedValue(access);
    }

    public DependentValue ValueOf(TypeParameter slot, Method owner)
    {
        return content.ValueOf(slot, owner);
    }

    public AccessorUse Accessors(FlowPlace place, FlowWrite? write = null)
    {
        return content.Accessors(place, write);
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