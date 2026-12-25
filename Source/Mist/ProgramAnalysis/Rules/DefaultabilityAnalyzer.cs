using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Refinements;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.ProgramAnalysis.Rules;

/// <summary>
/// Generic declarations are refused only for failures common to every closing; argument-dependent
/// defaults are checked where needed, including implicit construction of constructorless types.
/// A holder defers to a held type's own default refusal to avoid repeating it along the chain, except
/// when that type has no slot or base of its own to report (only a CLR base or type parameter), or
/// reaches the holder again in a cycle. <see cref="Defaultability"/> supplies the default decisions.
/// </summary>
internal sealed class DefaultabilityAnalyzer : IProgramAnalyzer
{
    public string Id => "declaration-shape-checks";

    public void Analyze(AnalysisContext context)
    {
        var judged = new Dictionary<ConcreteType, List<Failure>>(ReferenceEqualityComparer.Instance);

        foreach(var concrete in context.Types.OfType<ConcreteType>())
        {
            if(concrete is { IsIntrinsic: true } or { CloneSource: not null })
            {
                continue;
            }

            if(Defaultability.StatesAZero(concrete))
            {
                judged[concrete] = Failures(concrete);
            }

            if(!concrete.ConstructorsList.Exists(constructor => constructor is { Modifiers.IsStatic: true, Body: not null }))
            {
                foreach(var (_, type, node) in StorageDefaults.StaticWithoutRefinementValue(concrete))
                {
                    if((node ?? concrete.DeclarationNode) is { } at)
                    {
                        context.Report(ProgramAnalysisDiagnostics.NotDefaultable, at, [], DiagnosticSnapshot.Type(type));
                    }
                }
            }
        }

        foreach(var (type, failures) in judged)
        {
            foreach(var failure in failures.Where(failure => IsOwn(failure, type, judged)))
            {
                Report(context, type, failure);
            }
        }

        var fills = context.Nodes.OfType<ReplaceExpression>().Where(take => take.IsTake).Select(take => take.Value).ToHashSet(ReferenceEqualityComparer.Instance);

        foreach(var node in context.Nodes)
        {
            if(node is DefaultExpression { Type: not UnknownType } fill && fills.Contains(fill))
            {
                if(!Explained(Defaultability.DeclarationOf(fill.Type), judged) && !Fills(fill.Type))
                {
                    context.Report(ProgramAnalysisDiagnostics.TakeSourceNotDefaultable, fill.Node, [fill], RefinementFindings.Snapshot(fill.Type));
                }
            }
            else if(node is DefaultExpression { Type: ConcreteType { IsIntrinsic: false } or ConstructedType or TypeParameter } defaulted
                && !Explained(Defaultability.DeclarationOf(defaulted.Type), judged)
                && !StorageDefaults.Fills(defaulted.Type))
            {
                context.Report(ProgramAnalysisDiagnostics.NotDefaultable, defaulted.Node, [defaulted], DiagnosticSnapshot.Type(defaulted.Type));
            }
            else if(node is NewExpression { Constructor: null, Arguments.Count: 0, Type: ConstructedType or TupleNewtype } allocation
                && allocation.Type is var constructed
                && Defaultability.DeclarationOf(constructed) is { } declaration
                && !Defaultability.NeedsSentinel(declaration)
                && !Explained(declaration, judged)
                && (Defaultability.NewtypeShape(constructed) is not null
                    ? !StorageDefaults.Constructs(constructed, Assigned(allocation))
                    : !Defaultability.HasImplicitConstructor(constructed)
                        || (Defaultability.HasDefault(constructed) && !StorageDefaults.Constructs(constructed, Assigned(allocation)))))
            {
                context.Report(ProgramAnalysisDiagnostics.NotDefaultable, allocation.Node, [allocation], DiagnosticSnapshot.Type(constructed));
            }
        }
    }

    /// <summary>
    /// What a take's fill is judged by, which is what the emitter can build: an enum has a default only by naming
    /// a variant, although <see cref="Defaultability.HasDefault"/> answers for its synthesized instance, and a
    /// refinement has its base's zero only when the predicate admits it. A source that can hold void is filled
    /// with void and never reaches here.
    /// </summary>
    private static bool Fills(IMistType type)
    {
        return type switch
        {
            RefinedType refined => StorageDefaults.Fills(refined),
            _ when EnumClosings.Declared(type) is { MembersList: var variants } => variants.Exists(variant => variant.IsDefault),
            _ => Defaultability.HasDefault(type),
        };
    }

    private static List<object> Assigned(NewExpression allocation)
    {
        return allocation.Initializer.Select(entry => entry.Member switch
        {
            FieldResult { Field: var field } => field,
            PropertyResult { Property: var property } => (object?)property,
            _ => null,
        }).OfType<object>().ToList();
    }

    private static List<Failure> Failures(ConcreteType type)
    {
        var failures = new List<Failure>();

        foreach(var slot in InstanceStorage.Of(type).Where(slot => !Defaultability.IsUndecided(slot.Type)
            && Defaultability.SpreadShape(slot.Type)?.ElementTypes.Any(element => element is SpreadType) != true))
        {
            if(!Defaultability.StorageHasDefault(type, slot))
            {
                failures.Add(new Failure(slot, Base: null, Defaultability.AnsweredThrough(type, slot) as ConcreteType, ZeroRefused: false));
            }
            else if(StorageDefaults.ZeroRefused(type, slot))
            {
                failures.Add(new Failure(slot, Base: null, Defaultability.AnsweredThrough(type, slot) as ConcreteType, ZeroRefused: true));
            }
        }

        if((Defaultability.BaseWithoutDefault(type) ?? StorageDefaults.BaseWithRefusedZero(type)) is { } baseType)
        {
            failures.Add(new Failure(Slot: null, baseType, Defaultability.DeclarationOf(baseType), ZeroRefused: false));
        }

        return failures;
    }

    private static bool IsOwn(Failure failure, ConcreteType holder, Dictionary<ConcreteType, List<Failure>> judged)
    {
        return failure.Through is not { } through
            || !Explained(through, judged)
            || Reaches(through, holder, judged, new HashSet<ConcreteType>(ReferenceEqualityComparer.Instance));
    }

    private static bool Explained(ConcreteType? type, Dictionary<ConcreteType, List<Failure>> judged)
    {
        return type is not null && judged.TryGetValue(type, out var failures)
            && failures.Exists(failure => (failure.Slot?.DeclarationNode ?? type.DeclarationNode) is not null);
    }

    private static bool Reaches(
        ConcreteType from, ConcreteType target, Dictionary<ConcreteType, List<Failure>> judged, HashSet<ConcreteType> visited)
    {
        if(ReferenceEquals(from, target))
        {
            return true;
        }

        return visited.Add(from)
            && judged.TryGetValue(from, out var failures)
            && failures.Exists(failure => failure.Through is { } next && Reaches(next, target, judged, visited));
    }

    private static void Report(AnalysisContext context, ConcreteType type, Failure failure)
    {
        var declares = type.DefaultBlock is null ? "no constructor" : "a default block";

        if(failure.Slot is not { } slot)
        {
            if(type.DeclarationNode is { } declaration && RefinementClosings.NoCreationValue(failure.Base!) is null)
            {
                context.Report(
                    ProgramAnalysisDiagnostics.BaseNotDefaultable, declaration, [],
                    DiagnosticSnapshot.Type(type), new EnumValue(declares), DiagnosticSnapshot.Type(failure.Base!));
            }

            return;
        }

        if((slot.DeclarationNode ?? type.DeclarationNode) is not { } at)
        {
            return;
        }

        if(failure.ZeroRefused)
        {
            context.Report(
                ProgramAnalysisDiagnostics.RefinementZeroNotAdmitted, at, [],
                new NameValue(slot.Name), DiagnosticSnapshot.Type(type), new EnumValue(declares), DiagnosticSnapshot.Type(slot.Type), DiagnosticSnapshot.Type(Requirement.Unrefined(slot.Type)));
            return;
        }

        var diagnostic = MissingStorageDefault(type, slot);
        if(diagnostic == ProgramAnalysisDiagnostics.NotDefaultable)
        {
            context.Report(ProgramAnalysisDiagnostics.NotDefaultable, at, [], DiagnosticSnapshot.Type(slot.Type));
            return;
        }

        context.Report(
            diagnostic, at, [],
            new NameValue(slot.Name), DiagnosticSnapshot.Type(type), new EnumValue(declares), DiagnosticSnapshot.Type(slot.Type));
    }

    internal static MistDiagnostic MissingStorageDefault(ConcreteType owner, InstanceStorage slot)
    {
        if(slot.Property is not null)
        {
            return ProgramAnalysisDiagnostics.PropertyHasNoDefault;
        }

        return Defaultability.StartsFromZero(owner, slot) && RefinementClosings.StorageNeedsValue(slot.Type)
            ? ProgramAnalysisDiagnostics.NotDefaultable
            : ProgramAnalysisDiagnostics.FieldHasNoDefault;
    }

    private readonly record struct Failure(InstanceStorage? Slot, IMistType? Base, ConcreteType? Through, bool ZeroRefused);
}