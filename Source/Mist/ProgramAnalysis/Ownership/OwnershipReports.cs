using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using D = Mist.Common.Diagnostics.ProgramAnalysisDiagnostics;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// Turns what the ownership check found into the diagnostics the catalogue holds (ownership-v3 design,
/// "Reports, and what the emitter reads"). It reads only the finding, the nodes the finding names and the
/// view's answers about where a node stands, and judges nothing. Where a descriptor needs a fact no finding
/// carries, such as the parameter a value is passed to, it throws <see cref="NotSupportedException"/> naming
/// the fact rather than bending another argument into that slot or finding the fact again in the body.
/// </summary>
internal static class OwnershipReports
{
    private const string Remedy = "Take the value with ':=', which leaves the type's default behind, or replace it with '=:'.";

    public static IEnumerable<Finding> Of(FlowStep step, StepRefusals refused, BodyView view)
    {
        return Once([.. refused.Uses.Select(refusal => Walked(step, refusal, view)), .. refused.Rows.Select(row => Rowed(row, view))]);
    }

    public static IEnumerable<Finding> NoTierFits(LocalVariable local, Refusal refusal, BodyView view)
    {
        return [Report(D.NoTierFits, refusal.Use, view, new NameValue(local.Name), new NameValue(Why(refusal)))];
    }

    public static IEnumerable<Finding> Once(IEnumerable<Finding> findings)
    {
        var kept = new List<Finding>();

        foreach(var finding in findings)
        {
            if(!kept.Exists(known => known.Descriptor == finding.Descriptor && Equals(known.At, finding.At) && known.Args.SequenceEqual(finding.Args)))
            {
                kept.Add(finding);
            }
        }

        return kept;
    }

    private static Finding Walked(FlowStep step, Refusal refusal, BodyView view)
    {
        var use = refusal.Use;

        return refusal switch
        {
            { Moved: not null } or { Lent: not null } when use.Role == UseRole.Installed && OwnershipTable.Granted(use.Action) is not null
                => throw Missing(refusal.Moved is null ? nameof(D.LeaseViolation) : nameof(D.UseAfterMove), "the context type and a member through which the read is reached"),
            { Moved: { } moved } => Report(D.UseAfterMove, use, view, new NameValue(Spell(moved)), new EnumValue("moved")),
            { Lent: { } grant } => Report(D.LeaseViolation, use, view, new NameValue(Spell(use.Place)), new EnumValue(Verb(use.Action)), new EnumValue(Tier(grant.Tier))),
            { Holder: { } holder } => Held(step, use, holder, view),
            { Beside: { } earlier } => Paired(use, earlier, view),
            _ => throw new ArgumentException("ICE: a refusal of the ownership walk names no reason.", nameof(refusal)),
        };
    }

    private static Finding Held(FlowStep step, Use use, Holder holder, BodyView view)
    {
        var place = use.Place;

        if(use.Action == UseAction.Move && !place.IsField && holder != Holder.BorrowedRef && step.Kind == FlowStepKind.Run && step.Node is TypeTestPattern { MovesScrutinee: true } or TuplePattern { MovesScrutinee: true })
        {
            return Report(D.MovingPatternSourceNotOwner, use, view, new OptionalValue(SlotKind.Name, new NameValue(Spell(place))), new EnumValue(Kind(place, holder, view)));
        }

        if(use.Role == UseRole.Receiver)
        {
            throw Missing(nameof(D.ThisTierInsufficient), "the member called on the receiver and the member whose level it declares");
        }

        if(use.Action == UseAction.Move && (place.IsField || holder == Holder.BorrowedRef))
        {
            return Report(D.MoveOutOfOwningSlot, use, view, new EnumValue(Verb(use.Action)), new NameValue(Spell(place)), new TextValue(Remedy));
        }

        if(!place.IsField && use.Action is UseAction.Move or UseAction.Replace or UseAction.Exchange or UseAction.End or UseAction.SlotBorrow && (use.Role == UseRole.Installed || IsInstalled(place, view)))
        {
            return Report(D.InstalledValueConsumed, use, view, new EnumValue(Verb(use.Action)), new NameValue(Spell(place)));
        }

        if(use.Action == UseAction.Write && holder is Holder.Frozen or Holder.ReadonlyRef)
        {
            return Report(D.WriteThroughReadingLease, use, view, new EnumValue(Verb(use.Action)), new NameValue(Spell(place)), new NameValue($"'{Spell(new Place(place.Root))}'"), new EnumValue(Tier(holder)));
        }

        throw use.Action == UseAction.Move
            ? Missing(nameof(D.LentReferenceEscapes), "the destination the Lease is moved to")
            : Missing(nameof(D.IncompatibleLend), "the parameter the value is lent to");
    }

    private static Finding Paired(Use later, Use earlier, BodyView view)
    {
        if(earlier.Action == UseAction.Move || (later.Action == UseAction.Move && OwnershipTable.Granted(earlier.Action) is null))
        {
            return Report(D.UseAfterMove, later, view, new NameValue(Spell(earlier.Action == UseAction.Move ? earlier.Place : later.Place)), new EnumValue("moved"));
        }

        if(OwnershipTable.Granted(earlier.Action) is { } lent)
        {
            return Report(D.LeaseViolation, later, view, new NameValue(Spell(later.Place)), new EnumValue(Verb(later.Action)), new EnumValue(Tier(lent)));
        }

        return OwnershipTable.Granted(later.Action) is { } lending
            ? Report(D.LeaseViolation, later, view, new NameValue(Spell(earlier.Place)), new EnumValue(Verb(earlier.Action)), new EnumValue(Tier(lending)))
            : throw new ArgumentException("ICE: two uses of one call refuse each other though neither moves nor lends.", nameof(earlier));
    }

    private static Finding Rowed(RowRefusal row, BodyView view)
    {
        return row.Reason switch
        {
            RowReason.Shared => throw Missing(nameof(D.OwnedValueInNonOwningField), "the destination the value is handed to"),
            RowReason.Captured => Captured(row, view),
            RowReason.NotAnOwningSlot => throw Missing(nameof(D.NotAnOwningSlot), "the location lent and why it owns nothing"),
            RowReason.PassedByRef => throw Missing(nameof(D.OwnedPassedByRef), "the parameter the location is passed to"),
            RowReason.MemberBoundByPattern => Report(D.OwnedMemberBoundByPattern, row.At, view,
                new NameValue(row.At is Pattern { Binding: { } name } ? name.Name : throw Missing(nameof(D.OwnedMemberBoundByPattern), "the name a pattern binds")),
                new OptionalValue(SlotKind.Name, null), new TextValue("Bind the whole value and reach the member through it, or take the member out of its slot with ':=' or '=:'.")),
            RowReason.ClrMemberOnOwnedValue => throw Missing(nameof(D.ClrMemberOnOwnedValue), "the .NET member called"),
            RowReason.ObligationPassedToClr => throw Missing(nameof(D.ObligationPassedToClr), "the .NET member and the parameter the value is passed to"),
            RowReason.ClrResultUnproven => throw Missing(nameof(D.ClrResultUnproven), "the .NET member whose result is taken"),
            RowReason.PendingTaskEscapes => throw Missing(nameof(D.PendingTaskEscapes), "the lender of the Grant the task holds"),
            RowReason.LeaseOfUnownedValue => throw Missing(nameof(D.LeaseOfUnownedValue), "the Lease local declared and the value it is declared from"),
            RowReason.LeaseNameAssigned => row.At switch
            {
                LocalReferenceExpression { Local: var local } => Report(D.LeaseViolation, row.At, view, new NameValue(local.Name), new EnumValue("assign"), new EnumValue(Tier(view.HolderOf(new Place(local))))),
                ThisExpression => Report(D.LeaseViolation, row.At, view, new NameValue("this"), new EnumValue("assign"), new EnumValue(Tier(view.HolderOf(BodyView.ThisPlace)))),
                _ => throw Missing(nameof(D.LeaseViolation), "the Lease name assigned"),
            },
            _ => throw new ArgumentOutOfRangeException(nameof(row), row.Reason, "ICE: a row refused for a reason the reports do not know."),
        };
    }

    private static Finding Captured(RowRefusal row, BodyView view)
    {
        var (discipline, variable) = row.Subject switch
        {
            IMistType context => ("context", TypeDisplay.Mist(context)),
            { } root when root is LocalVariable or Installed || ReferenceEquals(root, BodyView.ThisRoot) => (Tier(view.HolderOf(new Place(root))), Spell(new Place(root))),
            _ => throw Missing(nameof(D.CapturedBinding), "the captured name"),
        };
        var closure = Closure(row.At, view);
        var reason = closure is "async block" or "async operand"
            ? "an async task may use an enclosing owned value only as a lease argument, which it holds until it is awaited"
            : "a function value can be called after the value it captured has been moved or has ended";

        return Report(D.CapturedBinding, row.At, view, new EnumValue(discipline), new NameValue(variable), new EnumValue(closure), new NameValue(reason));
    }

    private static string Closure(object at, BodyView view)
    {
        for(var node = (object?)at; node is not null; node = view.Taker(node))
        {
            switch(node)
            {
                case LambdaExpression:
                    return "lambda";
                case LocalFunctionStatement:
                    return "local function";
                case FunctionReferenceExpression or MethodGroupExpression:
                    return "function value";
                case AsyncBlockExpression:
                    return "async block";
                case AsyncExpression:
                    return "async operand";
            }
        }

        throw Missing(nameof(D.CapturedBinding), "the lambda, local function, function value or task that captures");
    }

    private static Finding Report(MistDiagnostic descriptor, Use use, BodyView view, params SlotValue[] args)
    {
        var made = use.Action == UseAction.End && use.Place.Root is LocalVariable local ? Declaration(local, view) : null;

        return new Finding(descriptor, made ?? SyntaxOf(use.At, view), use.At is Expression operand ? [operand] : [], args);
    }

    private static Finding Report(MistDiagnostic descriptor, object at, BodyView view, params SlotValue[] args)
    {
        return new Finding(descriptor, SyntaxOf(at, view), at is Expression operand ? [operand] : [], args);
    }

    private static SyntaxNode? Declaration(LocalVariable local, BodyView view)
    {
        return local.DeclarationNode ?? local.Parameter?.DeclarationNode ?? (view.DeclarationOf(local) is { } declaring ? SyntaxOf(declaring, view) : null);
    }

    private static SyntaxNode SyntaxOf(object node, BodyView view)
    {
        return node switch
        {
            Expression expression => expression.Node,
            Pattern pattern => pattern.Node,
            PropertySubpattern read => read.Node,
            SwitchArm arm => arm.Node,
            ObjectInitializerAssignment entry => entry.Node,
            Block block => block.Node,
            TupleElement element => element.Tuple.Node,
            ListPatternElement element when view.Taker(element) is { } list => SyntaxOf(list, view),
            LocalVariable local when Declaration(local, view) is { } declared => declared,
            LocalDeclarationStatement { Local.DeclarationNode: { } declared } => declared,
            LocalDeclarationStatement { Initializer: { } initializer } => initializer.Node,
            WithBlockStatement scope => scope.Binding?.DeclarationNode ?? scope.Value.Node,
            Installed { Scope: WithBlockStatement scope } => SyntaxOf(scope, view),
            ForEachStatement loop => loop.Collection.Node,
            ExpressionStatement statement => statement.Expression.Node,
            ReturnStatement { Value: { } value } => value.Node,
            TupleDeconstructionStatement deconstruction => deconstruction.Initializer.Node,
            LocalFunctionStatement { Function.DeclarationNode: { } declared } => declared,
            UnsupportedStatement statement => statement.Node,
            _ => throw new NotSupportedException($"ICE: a {node.GetType().Name} carries no syntax node to report an ownership refusal at."),
        };
    }

    private static string Spell(Place place)
    {
        var spelled = place.Root switch
        {
            LocalVariable local => local.Name,
            Installed { Scope: IMistType context } => $"the context value of '{TypeDisplay.Mist(context)}'",
            Installed => "the value this 'with' installs",
            var root when ReferenceEquals(root, BodyView.ThisRoot) => "this",
            _ => "the value of this expression",
        };
        var path = "";
        Field? previous = null;

        foreach(var key in place.Path)
        {
            path = key switch
            {
                int position when previous is not null && SpreadMember.IsSpread(previous.Type) => $"{path}{position + 1}",
                int position => $"{path}.{TupleType.PositionalName(position + 1)}",
                Field field => $"{path}.{field.Name}",
                Property property => $"{path}.{property.Name}",
                _ => throw new NotSupportedException($"ICE: a Place's path holds a {key.GetType().Name}, which no field spelling names."),
            };
            previous = key as Field;
        }

        return path.Length == 0 ? spelled
            : place.Root is LocalVariable or Installed || ReferenceEquals(place.Root, BodyView.ThisRoot) ? spelled + path
            : $"'{path[1..]}' of {spelled}";
    }

    private static string Kind(Place place, Holder holder, BodyView view)
    {
        return IsInstalled(place, view) ? "an installed value" : $"a {Tier(holder)} lease";
    }

    private static bool IsInstalled(Place place, BodyView view)
    {
        return place.Root is Installed { Scope: WithBlockStatement } || (place.Root is LocalVariable local && view.DeclarationOf(local) is WithBlockStatement);
    }

    private static string Why(Refusal refusal)
    {
        var use = refusal.Use;

        return refusal switch
        {
            { Moved: { } moved } => $"'{Spell(moved)}' has been moved before this use",
            { Lent: { } grant } => $"this use would {Verb(use.Action)} it while a {Tier(grant.Tier)} lease of it is outstanding",
            { Holder: { } holder } => $"this use would {Verb(use.Action)} it, which {Tier(holder)} does not allow",
            _ => "this use conflicts with another use of the same call",
        };
    }

    private static string Verb(UseAction action)
    {
        return action switch
        {
            UseAction.Read => "read",
            UseAction.Write => "write to",
            UseAction.LiveView => "view",
            UseAction.Freeze => "freeze",
            UseAction.Borrow => "borrow",
            UseAction.SlotBorrow => "lend the slot of",
            UseAction.Move => "move",
            UseAction.Replace => "replace",
            UseAction.Exchange => "exchange",
            UseAction.End => "end",
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, "ICE: an action the reports cannot name."),
        };
    }

    private static string Tier(Holder holder)
    {
        return holder switch
        {
            Holder.Owner or Holder.Dropping => "owned",
            Holder.BorrowedRef => "borrowed ref",
            Holder.Borrowed => "borrowed",
            Holder.Frozen => "frozen",
            Holder.ReadonlyRef => "readonly ref",
            _ => throw new ArgumentOutOfRangeException(nameof(holder), holder, "ICE: a holder the reports cannot name."),
        };
    }

    private static NotSupportedException Missing(string descriptor, string fact)
    {
        return new NotSupportedException($"ICE: {descriptor} names {fact}, which no finding of the ownership check carries.");
    }
}