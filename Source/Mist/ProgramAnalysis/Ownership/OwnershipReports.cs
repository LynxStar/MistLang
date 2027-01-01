using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using D = Mist.Common.Diagnostics.ProgramAnalysisDiagnostics;
using SyntaxNode = Storm.Runtime.SyntaxNode;

namespace Mist.ProgramAnalysis.Ownership;

/// <summary>
/// Turns what the ownership check found into the diagnostics the catalogue holds (ownership-v3 design,
/// "Reports, and what the emitter reads"). It reads only the finding, the nodes the finding names, the
/// view's answers about where a node stands and the declaration of the member the body is. Facts about the
/// operation come from its row and step, including when the reporting location is only one of its operands.
/// </summary>
internal static class OwnershipReports
{
    private const string Remedy = "Take the value with ':=', which leaves the type's default behind, or replace it with '=:'.";

    private const string ForeignRemedy = "Declare the member on the owned type, or read the fields you need and pass those to .NET.";

    public static IEnumerable<Finding> Of(FlowStep step, StepRefusals refused, BodyView view, object? within = null)
    {
        return Once([.. refused.Uses.Select(refusal => Walked(step, refusal, view, within)), .. refused.Rows.Select(row => Rowed(step, row, view))]);
    }

    public static IEnumerable<Finding> NoTierFits(LocalVariable local, Refusal refusal, BodyView view)
    {
        return [Report(D.NoTierFits, refusal.Use, view, new NameValue(local.Name), new NameValue(Why(refusal)))];
    }

    public static IEnumerable<Finding> CloneReturns(object member, IReadOnlyList<Expression> unfresh, BodyView view)
    {
        if(unfresh.Count == 0 || member is not Method { Modifiers.IsStatic: false } method || method is Constructor or CastOperator
            || (method.DeclaringBlock?.ResolvedReceiverType ?? method.DeclaringType) is not { } declaring || OwnedTypes.IsOwnedType(declaring, view.Clones))
        {
            return [];
        }

        if(!CloneCalls.IsClone(method) && !(method.DeclaringType is ConcreteType concrete && concrete.ConformancesList
            .SelectMany(conformance => conformance.Mappings).OfType<MethodMapping>()
            .Any(mapping => ReferenceEquals(mapping.Source, method) && CloneCalls.IsSlot(mapping.Target))))
        {
            return [];
        }

        return unfresh.OrderBy(value => view.Order(value)).Select(value =>
            Report(D.CloneReturnNotFresh, value, view, new NameValue(method.Name), DiagnosticSnapshot.Type(declaring), new NameValue(WhyNotFresh(value))));
    }

    internal static Finding? CloneSlotLevel(ConcreteType concrete, Method slot, Method filler, Signatures signatures, SyntaxNode at)
    {
        return SlotLevel(D.CloneSlotReceiverLevel, concrete, slot.DeclaringType!, (slot.Name, filler.Name), signatures.Of(slot).Level, signatures.Of(filler).Level, at);
    }

    internal static Finding? SlotLevel(ConcreteType concrete, IMistType declaring, (string Slot, string Filler) named, ThisTier available, ThisTier required, SyntaxNode at)
    {
        return SlotLevel(D.SlotReceiverLevel, concrete, declaring, named, available, required, at);
    }

    private static Finding? SlotLevel(
        MistDiagnostic descriptor, ConcreteType concrete, IMistType declaring, (string Slot, string Filler) named, ThisTier available, ThisTier required, SyntaxNode at)
    {
        if(required <= available || available == ThisTier.None)
        {
            return null;
        }

        return new Finding(descriptor, at, [],
            [DiagnosticSnapshot.Type(concrete), new NameValue(named.Slot), DiagnosticSnapshot.Type(declaring), new NameValue(named.Filler),
                new EnumValue(Tier(BodyCheck.Held(required))), new EnumValue(Tier(BodyCheck.Held(available)))]);
    }

    private static string WhyNotFresh(Expression value)
    {
        return Operands.Unwrapped(value) switch
        {
            ThisExpression or LocalReferenceExpression { Local.IsReceiver: true } => "the caller still holds the receiver",
            LocalReferenceExpression { Local: { Parameter: not null } parameter } => $"parameter '{parameter.Name}' holds a value from the caller",
            LocalReferenceExpression { Local: var local } => $"the return reads local '{local.Name}'",
            FieldReferenceExpression or MemberAccessExpression { Member: FieldResult } => $"the return reads field '{Value(value)}'",
            InvocationExpression { Method: { } called } => $"'{called.Name}' is not proved to return a fresh value at every return",
            _ => "the expression is not proved to create a fresh value",
        };
    }

    public static IEnumerable<Finding> Once(IEnumerable<Finding> findings)
    {
        var sites = new Dictionary<SyntaxNode, List<Finding>>(ReferenceEqualityComparer.Instance);
        foreach(var finding in findings)
        {
            if(!sites.TryGetValue(finding.At, out var kept))
            {
                sites.Add(finding.At, kept = []);
            }

            if(!kept.Exists(known => known.Descriptor == finding.Descriptor && known.Args.SequenceEqual(finding.Args) && known.Related.SequenceEqual(finding.Related)))
            {
                kept.Add(finding);
                yield return finding;
            }
        }
    }

    private static Finding Walked(FlowStep step, Refusal refusal, BodyView view, object? within)
    {
        var use = refusal.Use;

        return refusal switch
        {
            { Moved: { } moved } => Moved(step, refusal, moved, view),
            { Lent: { } grant } => Report(D.LeaseViolation, use, view, ReportedPlace(nameof(D.LeaseViolation), use.Place, use.For as ReadThrough? ?? grant.Through), new EnumValue(Verb(use.Action)), new EnumValue(Tier(grant.Tier))),
            { Holder: { } holder } => Held(use, holder, view, within),
            { Beside: { } earlier } => Paired(use, earlier, view),
            _ => throw new ArgumentException("ICE: a refusal of the ownership walk names no reason.", nameof(refusal)),
        };
    }

    private static Finding Moved(FlowStep step, Refusal refusal, Place moved, BodyView view)
    {
        var use = refusal.Use;
        var name = ReportedPlace(nameof(D.UseAfterMove), moved, use.For as ReadThrough?);

        var finding = Report(D.UseAfterMove, use, view, name, new EnumValue("moved"));

        if(refusal.MovedAt is not SwitchArm { Guard: not null } origin)
        {
            return finding;
        }

        var pattern = (use.For as PatternMove?)?.Origin ?? step.Node as Pattern;
        var arm = step.Node as SwitchArm ?? (pattern is not null ? view.Taker(pattern) as SwitchArm : null);
        var at = arm is not null && view.Taker(arm) is SwitchExpression choice
            && (ReferenceEquals(use.At, choice.Scrutinee) || ReferenceEquals(use.At, arm)) ? arm.Pattern.Node : finding.At;

        return finding with
        {
            At = at,
            Related = [new RelatedLocation(RelatedRole.Move, DiagnosticHelper.ResolveLocation(origin.Node).Location)],
        };
    }

    private static Finding Held(Use use, Holder holder, BodyView view, object? within)
    {
        var place = use.Place;

        if(use is { Action: UseAction.Move, For: PatternMove { LeaseDestination: null } } && !place.IsField && holder != Holder.BorrowedRef)
        {
            return Report(D.MovingPatternSourceNotOwner, use, view, new OptionalValue(SlotKind.Name, new NameValue(Spell(place))), new EnumValue(Kind(use, holder)));
        }

        if(use.For is ReadThrough read)
        {
            return Report(D.ContextReadTierInsufficient, use, view, DiagnosticSnapshot.Type(read.Context), new NameValue(ContextConsumer(read)),
                new NameValue(Spell(place)), new EnumValue(Tier(holder)), new EnumValue(Needs(use)));
        }

        if(use.Action == UseAction.Move && (place.IsField || holder == Holder.BorrowedRef))
        {
            return Report(D.MoveOutOfOwningSlot, use, view, new EnumValue(Verb(use.Action)), new NameValue(Spell(place)), new TextValue(Remedy));
        }

        if(!place.IsField && use.Action is UseAction.Move or UseAction.Replace or UseAction.Exchange or UseAction.End or UseAction.SlotBorrow && (use.Role == UseRole.Installed || use.InstalledValue))
        {
            return Report(D.InstalledValueConsumed, use, view, new EnumValue(Verb(use.Action)), new NameValue(Spell(place)));
        }

        if(use.Role == UseRole.Receiver)
        {
            return use.For is { } member
                ? Report(D.ThisTierMismatch, use, view, new NameValue(MemberName(member)), new EnumValue(Needs(use)), new NameValue(Spell(place)), new EnumValue(Tier(holder)))
                : throw Missing(nameof(D.ThisTierMismatch), "the member called on the receiver");
        }

        if(place.IsField && use.Action is UseAction.Write or UseAction.Replace or UseAction.Exchange or UseAction.SlotBorrow
            && holder is Holder.Frozen or Holder.ReadonlyRef)
        {
            return Report(D.WriteThroughReadingLease, use, view, new EnumValue(Verb(use.Action)), new NameValue(Spell(place)), new NameValue($"'{Spell(new Place(place.Root))}'"), new EnumValue(Tier(holder)));
        }

        if(use.Action == UseAction.Move)
        {
            return Escaped(use, holder, view);
        }

        if(BodyView.IsReceiver(place.Root))
        {
            if(within is Method { DeclaredThisTier: { } written } declaring)
            {
                return Report(D.ThisTierInsufficient, use, view, new NameValue(declaring.Name), new EnumValue(Tier(BodyCheck.Held(written))), new EnumValue(Needs(use)));
            }

            if(use.For is not Parameter)
            {
                return Report(D.EffectiveThisTierInsufficient, use, view, new EnumValue(Verb(use.Action)), new NameValue(Spell(place)), new NameValue(Within(within)),
                    new EnumValue(Tier(holder)), new EnumValue(Needs(use)));
            }
        }

        return use switch
        {
            { For: Parameter parameter } => Report(D.IncompatibleLend, use, view, new EnumValue(Tier(holder)), new NameValue($"'{Spell(place)}'"), new EnumValue(Needs(use)), new NameValue(parameter.Name)),
            { For: LocalVariable local } => Report(D.IncompatibleLocalLend, use, view, new EnumValue(Tier(holder)), new NameValue(Spell(place)), new EnumValue(Needs(use)), new NameValue(local.Name)),
            _ => Report(D.HolderTierInsufficient, use, view, new EnumValue(Verb(use.Action)), new NameValue(Spell(place)), new EnumValue(Tier(holder)), new EnumValue(Needs(use))),
        };
    }

    private static Finding Escaped(Use use, Holder holder, BodyView view)
    {
        var (action, destination) = use.For switch
        {
            Parameter { Name.Length: > 0 } parameter => new MoveDestination("pass", $"to parameter '{parameter.Name}'"),
            Parameter => new MoveDestination("pass", "to this parameter"),
            MoveDestination stored => stored,
            PatternMove { LeaseDestination: { } stored } => stored,
            _ => throw Missing(nameof(D.LentReferenceEscapes), "the destination the Lease is moved to"),
        };

        return Report(D.LentReferenceEscapes, use, view, new EnumValue(action), new EnumValue(Tier(holder)), new NameValue(Spell(use.Place)), new NameValue(destination));
    }

    private static Finding Paired(Use later, Use earlier, BodyView view)
    {
        var read = later.For as ReadThrough? ?? earlier.For as ReadThrough?;

        if(earlier.Action == UseAction.Move || (later.Action == UseAction.Move && OwnershipTable.Granted(earlier.Action) is null))
        {
            return Report(D.UseAfterMove, later, view, ReportedPlace(nameof(D.UseAfterMove), earlier.Action == UseAction.Move ? earlier.Place : later.Place, read), new EnumValue("moved"));
        }

        if(OwnershipTable.Granted(earlier.Action) is { } lent)
        {
            return Report(D.LeaseViolation, later, view, ReportedPlace(nameof(D.LeaseViolation), later.Place, read), new EnumValue(Verb(later.Action)), new EnumValue(Tier(lent)));
        }

        return OwnershipTable.Granted(later.Action) is { } lending
            ? Report(D.LeaseViolation, later, view, ReportedPlace(nameof(D.LeaseViolation), earlier.Place, read), new EnumValue(Verb(earlier.Action)), new EnumValue(Tier(lending)))
            : throw new ArgumentException("ICE: two uses of one call refuse each other though neither moves nor lends.", nameof(earlier));
    }

    private static Finding Rowed(FlowStep step, RowRefusal row, BodyView view)
    {
        return row.Reason switch
        {
            RowReason.Shared => (row.ReportDestination ?? row.Subject) is Field field
                ? Report(D.OwnedValueInNonOwningField, row.At, view, new NameValue(row.ValueName ?? "the value of this expression"), new NameValue(field.Name))
                : Shared(row, view),
            RowReason.AssignmentValueUsed => row is { At: Expression assignment, ValueType: { } type }
                ? Report(D.AssignmentValueUsed, assignment, view, DiagnosticSnapshot.Type(type))
                : throw Missing(nameof(D.AssignmentValueUsed), "the assignment whose result is used and its type"),
            RowReason.RetainedArrayLease => Report(D.RetainedArrayLease, row.At, view, new TextValue((string)row.Subject!)),
            RowReason.ArrayElementAccess => row.Subject is IMistType array
                ? Report(D.OwnedArrayElementAccess, row.At, view, DiagnosticSnapshot.Type(array))
                : throw Missing(nameof(D.OwnedArrayElementAccess), "the type of the owning array"),
            RowReason.Captured => Captured(step, row, view),
            RowReason.OwnedStructCopyUnavailable => row is { At: CloneExpression copy, Subject: CloneRefusal refusal }
                ? Report(D.NotClonable, copy, view, DiagnosticSnapshot.Type(copy.Type), new NameValue(CopyRefusal(copy, refusal)))
                : throw Missing(nameof(D.NotClonable), "the inserted copy and its field-copy refusal"),
            RowReason.ProjectedPropertyOverwrite => Report(D.NotAnOwningSlot, row.At, view, new EnumValue("replace"), new NameValue(Value(row.At)),
                new EnumValue("an owned projected property can only be initialized on 'this' in its constructor")),
            RowReason.NotAnOwningSlot => Report(D.NotAnOwningSlot, row.At, view, new EnumValue(Verb(UseAction.SlotBorrow)), new NameValue(Value(row.At)),
                new EnumValue(row.At is Expression slot && Operands.Unwrapped(slot) is ThisExpression ? "'this' is no location of the member" : "a temporary is held in no location")),
            RowReason.OwnedLocationAliasedByRef => Report(D.OwnedLocationAliasedByRef, row.At, view, new NameValue(ReferencePlace(row.At))),
            RowReason.PassedByRef => PassedByRef(row, view),
            RowReason.RefResultOutlivesFieldGrant => row.Subject is { } called
                ? Report(D.RefResultOutlivesFieldGrant, row.At, view, new NameValue(MemberName(called)), new NameValue(row.ValueName ?? "the location named here"))
                : throw Missing(nameof(D.RefResultOutlivesFieldGrant), "the member whose result returns by reference"),
            RowReason.MemberBoundByPattern => Report(D.OwnedMemberBoundByPattern, row.At, view,
                new NameValue(row.At is Pattern { Binding: { } name } ? name.Name : throw Missing(nameof(D.OwnedMemberBoundByPattern), "the name a pattern binds")),
                new OptionalValue(SlotKind.Name, null), new TextValue("Bind the whole value and reach the member through it, or take the member out of its slot with ':=' or '=:'.")),
            RowReason.ClrMemberOnOwnedValue => ForeignReceiver(row, view),
            RowReason.ObligationPassedToClr => row is { Subject: Passed { Member: { } member } passed, ValueType: { } type }
                ? Report(D.ObligationPassedToClr, row.At, view, new NameValue(row.ValueRole ?? $"'{row.ValueName ?? "the value of this expression"}'"), new EnumValue(OwnedTypes.DisciplineOf(type).ToString().ToLowerInvariant()),
                    DiagnosticSnapshot.Type(type), new NameValue(passed.Parameter.Name), new NameValue(MemberName(member)))
                : throw Missing(nameof(D.ObligationPassedToClr), "the obligation type, .NET member and parameter of the argument"),
            RowReason.ClrResultUnproven => row is { Subject: { } member, ValueType: { } type }
                ? Report(D.ClrResultUnproven, row.At, view, new NameValue(MemberName(member)), DiagnosticSnapshot.Type(type))
                : throw Missing(nameof(D.ClrResultUnproven), "the .NET member and its result type at the call"),
            RowReason.PendingTaskEscapes => row is { Subject: Lending lending, Escape: { } escape }
                ? Report(D.PendingTaskEscapes, row.At, view, new EnumValue(escape.Action), new NameValue(escape.Task), new NameValue(Lender(lending.Lender)),
                    new OptionalValue(SlotKind.Text, lending.Through is { } read ? new TextValue(Reading(read)) : null))
                : throw Missing(nameof(D.PendingTaskEscapes), "the escape operation and lender of the Grant the task holds"),
            RowReason.LeaseOfUnownedValue => row.Subject is LocalVariable local
                ? Report(D.LeaseOfUnownedValue, row.At, view, new EnumValue(Tier(view.HolderOf(new Place(local)))), new NameValue(local.Name), new NameValue(row.At is Expression ? "the value of this expression" : "nothing"))
                : throw Missing(nameof(D.LeaseOfUnownedValue), "the Lease local declared"),
            RowReason.LeaseNameAssigned => row is { At: LocalReferenceExpression or ThisExpression, Holder: { } holder }
                ? Report(D.LeaseNameReassigned, row.At, view, new NameValue(Value(row.At)), new EnumValue(Tier(holder)))
                : throw Missing(nameof(D.LeaseNameReassigned), "the Lease name and its tier"),
            _ => throw new ArgumentOutOfRangeException(nameof(row), row.Reason, "ICE: a row refused for a reason the reports do not know."),
        };
    }

    private static string CopyRefusal(CloneExpression copy, CloneRefusal refusal)
    {
        var reason = CloneDerivation.Describe(copy.Type, refusal);

        return refusal.Remedied ? reason : reason + "; give that field's type a 'Clone()' of its own or move from an owned source";
    }

    private static Finding Captured(FlowStep step, RowRefusal row, BodyView view)
    {
        var closure = new EnumValue(Closure(step.Node));
        var reason = new NameValue(closure.Token is "async block" or "async operand"
            ? "an async task may use an enclosing owned value only as a lease argument, which it holds until it is awaited"
            : "a function value can be called after the value it captured has been moved or has ended");

        if(row is { HasReceiverAlternatives: false, CapturedField: null, Subject: LocalVariable local })
        {
            return Report(D.CapturedBinding, row.At, view, new EnumValue(Tier(view.HolderOf(new Place(local)))), new NameValue(local.Name), closure, reason);
        }

        (string Value, Holder? Holder) captured = row switch
        {
            { HasReceiverAlternatives: true } => ("the receiver selected by this expression", null),
            { CapturedField: { } field } => ($"the field receiver {Spell(field)}", null),
            { Subject: IMistType context } => (ContextValue(context), null),
            { Subject: Installed installed } => (Spell(new Place(installed)), installed.Tier),
            { Subject: Expression } => ("the temporary receiver", null),
            { Subject: var root } when ReferenceEquals(root, BodyView.ThisRoot) => ("the receiver 'this'", view.This),
            _ => throw Missing(nameof(D.CapturedBinding), "the captured binding or value"),
        };

        return Report(D.CapturedValue, row.At, view, new NameValue(captured.Value),
            new OptionalValue(SlotKind.Enum, captured.Holder is { } tier ? new EnumValue(Tier(tier)) : null), closure, reason);
    }

    private static string Closure(object node)
    {
        return node switch
        {
            LambdaExpression => "lambda",
            LocalFunctionStatement => "local function",
            FunctionReferenceExpression or MethodGroupExpression => "function value",
            AsyncBlockExpression => "async block",
            AsyncExpression => "async operand",
            _ => throw Missing(nameof(D.CapturedBinding), "the lambda, local function, function value or task that captures"),
        };
    }

    private static Finding ForeignReceiver(RowRefusal row, BodyView view)
    {
        var type = row.ValueType ?? throw Missing(nameof(D.ClrMemberOnOwnedValue), "the type the .NET operation runs on");
        var value = new NameValue($"'{row.ValueName ?? "the value of this expression"}'");

        return row.Subject switch
        {
            ImplicitClrUse.Formatting => Report(D.ImplicitClrUseOnOwnedValue, row.At, view, new EnumValue("string interpolation"), value, DiagnosticSnapshot.Type(type)),
            ImplicitClrUse.ListPattern => Report(D.ImplicitClrUseOnOwnedValue, row.At, view, new EnumValue("this list pattern"), value, DiagnosticSnapshot.Type(type)),
            { } member => Report(D.ClrMemberOnOwnedValue, row.At, view, new NameValue(MemberName(member)), value, DiagnosticSnapshot.Type(type), new TextValue(ForeignRemedy)),
            _ => throw Missing(nameof(D.ClrMemberOnOwnedValue), "the .NET member or operation"),
        };
    }

    private static Finding Report(MistDiagnostic descriptor, Use use, BodyView view, params SlotValue[] args)
    {
        var made = use.Action == UseAction.End && use.Place.Root is LocalVariable local ? Declaration(local, view) : null;

        var operand = use.At switch
        {
            Expression expression => expression,
            SwitchArm arm when view.Taker(arm) is SwitchExpression choice => choice.Scrutinee,
            _ => null,
        };

        return new Finding(descriptor, made ?? SyntaxOf(operand ?? use.At, view), operand is not null ? [operand] : [], args);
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
            Field field => field.Name,
            Property property => property.Name,
            Installed { Scope: IMistType context } => ContextValue(context),
            Installed => "the value this with scope installs",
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
                var elements when ReferenceEquals(elements, Place.ArrayElements) => $"{path}[]",
                ElementPosition position => $"{path}{position}",
                Field field => $"{path}.{field.Name}",
                Property property => $"{path}.{property.Name}",
                _ => throw new NotSupportedException($"ICE: a Place's path holds a {key.GetType().Name}, which no field spelling names."),
            };
            previous = key as Field;
        }

        return path.Length == 0 ? spelled
            : UsesTable.IsHeldByAName(place) ? spelled + path
            : $"'{path.TrimStart('.')}' of {spelled}";
    }

    private static string ContextValue(IMistType context)
    {
        return $"the context value of '{TypeDisplay.Mist(context)}'";
    }

    private static string Needs(Use use)
    {
        Holder[] least = [Holder.ReadonlyRef, Holder.Frozen, Holder.Borrowed, Holder.BorrowedRef, Holder.Owner];

        var index = Array.FindIndex(least, holder => OwnershipTable.HolderAllows(holder, use.Action, use.Place.Path.Length));

        return index >= 0
            ? Tier(least[index])
            : throw new ArgumentException($"ICE: no holder may {Verb(use.Action)} a place {use.Place.Path.Length} fields deep, so no level is what the use needs.", nameof(use));
    }

    private static string MemberName(object member)
    {
        return member switch
        {
            Constructor constructor => MistType.StripArity(constructor.Name),
            Operator op => $"operator {op.Symbol}",
            CastOperator cast => $"{(cast.IsImplicit ? "implicit" : "explicit")} operator {TypeDisplay.Mist(cast.TargetType)}",
            Method method => method.Name,
            Property property => property.Name,
            Indexer => "this[]",
            Field field => field.Name,
            ConcreteType constructed => MistType.StripArity(constructed.Name),
            _ => throw new NotSupportedException($"ICE: a report names a member, and a {member.GetType().Name} is none."),
        };
    }

    private static string Within(object? member)
    {
        return member switch
        {
            Method or Property or Indexer or Field => $"'{MemberName(member)}'",
            LambdaExpression => "this lambda",
            AsyncBlockExpression => "this async block",
            _ => "this body",
        };
    }

    private static Finding Shared(RowRefusal row, BodyView view)
    {
        if(row is not { ValueType: { } source, TargetType: { } destination })
        {
            throw Missing(nameof(D.OwnedValueShared), "the owned source and destination types");
        }

        var name = row.ValueRole ?? (row.ValueName is { } binding ? $"'{binding}'" : "the value of this expression");

        return Report(D.OwnedValueShared, row.At, view, new NameValue(name), DiagnosticSnapshot.Type(source), DiagnosticSnapshot.Type(destination));
    }

    private static string Value(object at)
    {
        return ReportOperand.Name(at) ?? "the value of this expression";
    }

    private static string ReferencePlace(object at)
    {
        return at is Expression expression && Referenced(expression) is { } name ? name : "the location named here";
    }

    private static string? Referenced(Expression expression)
    {
        return Operands.Unwrapped(expression) switch
        {
            BackingFieldReferenceExpression backing => backing.Property.Name,
            MemberAccessExpression { Member: FieldResult { Field: var field } } access when Referenced(access.Receiver) is { } holder => $"{holder}.{field.Name}",
            var named => ReportOperand.Name(named),
        };
    }

    private static Finding PassedByRef(RowRefusal row, BodyView view)
    {
        if(row is not { Subject: Parameter parameter, At: Expression passed })
        {
            throw Missing(nameof(D.OwnedPassedByRef), "the argument and the bare ref parameter it fills");
        }

        var name = row.ValueName;
        var kind = (row.RefOperand, row.Holder) switch
        {
            (RefOperandKind.Binding, Holder.Owner) => "owned binding",
            (RefOperandKind.OwningField, not (Holder.Frozen or Holder.ReadonlyRef)) => "owned field",
            _ => null,
        };

        if(kind is not null && name is not null)
        {
            return Report(D.OwnedPassedByRef, passed, view, new EnumValue(kind), new NameValue(name), new NameValue(parameter.Name));
        }

        var value = (row.RefOperand, row.Holder, name) switch
        {
            (RefOperandKind.Binding or RefOperandKind.Receiver, Holder.BorrowedRef, not null) => $"the slot borrow '{name}'",
            (RefOperandKind.Binding or RefOperandKind.Receiver, Holder.Borrowed or Holder.Frozen or Holder.ReadonlyRef, not null) => $"the {Tier(row.Holder.Value)} lease '{name}'",
            (RefOperandKind.OwningField, Holder.Frozen or Holder.ReadonlyRef, not null) => $"the owning field '{name}' reached through a {Tier(row.Holder.Value)} lease",
            (_, _, null) => "the owned value of this expression",
            _ => $"the owned value '{name}'",
        };

        return Report(D.ValuePassedByBareRef, passed, view, new NameValue(value), new NameValue(parameter.Name));
    }

    private static string Lender(Place lender)
    {
        return lender.Root is Installed { Scope: IMistType context } ? TypeDisplay.Mist(context) : Spell(lender);
    }

    private static string ContextConsumer(ReadThrough read)
    {
        return read.Member switch
        {
            AsyncBlockExpression => "the async block",
            { } member => $"'{MemberName(member)}'",
            null => throw Missing(nameof(D.ContextReadTierInsufficient), "the member through which a context read is reached"),
        };
    }

    private static NameValue ReportedPlace(string descriptor, Place place, ReadThrough? throughContext)
    {
        if(throughContext is not { } read)
        {
            return new NameValue(Spell(place));
        }

        var context = TypeDisplay.Mist(read.Context);
        var through = read.Member switch
        {
            AsyncBlockExpression => " through the async block",
            { } member => $" through {MemberName(member)}",
            null => throw Missing(descriptor, "the member through which a context read is reached"),
        };

        var reading = $"{context} from context{through}";

        return new NameValue(place is { Root: Installed { Scope: IMistType }, IsField: false } ? reading : $"{Spell(place)} ({reading})");
    }

    private static string Reading(ReadThrough read)
    {
        var context = TypeDisplay.Mist(read.Context);

        return read.Member switch
        {
            AsyncBlockExpression => $"The async block reads '{context}' from context",
            { } member => $"The call reads '{context}' from context through '{MemberName(member)}'",
            null => throw Missing(nameof(D.PendingTaskEscapes), "the member through which a context read is reached"),
        };
    }

    private static string Kind(Use use, Holder holder)
    {
        return use.InstalledValue ? "an installed value" : $"a {Tier(holder)} lease";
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