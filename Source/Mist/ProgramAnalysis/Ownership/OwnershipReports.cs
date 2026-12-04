using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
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
/// view's answers about where a node stands and the declaration of the member the body is, which names the
/// level a use of <c>this</c> was refused under, and judges nothing. Where a descriptor needs a fact no finding
/// carries, or no descriptor in the catalogue names what the finding is, it throws
/// <see cref="NotSupportedException"/> saying which, rather than bending another argument into that slot or
/// finding the fact again in the body.
/// </summary>
internal static class OwnershipReports
{
    private const string Remedy = "Take the value with ':=', which leaves the type's default behind, or replace it with '=:'.";

    private const string ForeignRemedy = "Declare the member on the owned type, or read the fields you need and pass those to .NET.";

    public static IEnumerable<Finding> Of(FlowStep step, StepRefusals refused, BodyView view, object? within = null)
    {
        return Once([.. refused.Uses.Select(refusal => Walked(step, refusal, view, within)), .. refused.Rows.Select(row => Rowed(row, view))]);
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

    private static Finding Walked(FlowStep step, Refusal refusal, BodyView view, object? within)
    {
        var use = refusal.Use;

        return refusal switch
        {
            { Moved: { } moved } => Report(D.UseAfterMove, use, view, ReportedPlace(nameof(D.UseAfterMove), moved, use.For as ReadThrough?), new EnumValue("moved")),
            { Lent: { } grant } => Report(D.LeaseViolation, use, view, ReportedPlace(nameof(D.LeaseViolation), use.Place, use.For as ReadThrough? ?? grant.Through), new EnumValue(Verb(use.Action)), new EnumValue(Tier(grant.Tier))),
            { Holder: { } holder } => Held(step, use, holder, view, within),
            { Beside: { } earlier } => Paired(use, earlier, view),
            _ => throw new ArgumentException("ICE: a refusal of the ownership walk names no reason.", nameof(refusal)),
        };
    }

    private static Finding Held(FlowStep step, Use use, Holder holder, BodyView view, object? within)
    {
        var place = use.Place;

        if(use.Action == UseAction.Move && !place.IsField && holder != Holder.BorrowedRef && step.Kind == FlowStepKind.Run && step.Node is TypeTestPattern { MovesScrutinee: true } or TuplePattern { MovesScrutinee: true })
        {
            return Report(D.MovingPatternSourceNotOwner, use, view, new OptionalValue(SlotKind.Name, new NameValue(Spell(place))), new EnumValue(Kind(place, holder, view)));
        }

        if(use.For is ReadThrough)
        {
            throw Unreported(nameof(D.IncompatibleLend), "a context read refused by its holder");
        }

        if(place.Root is SlotRead)
        {
            return use.Action == UseAction.Move
                ? Escaped(use, holder, view)
                : Report(D.NotAnOwningSlot, use, view, new EnumValue(Verb(use.Action)), new NameValue(Spell(place)), new EnumValue("an assignment result only reads its target"));
        }

        if(use.Action == UseAction.Move && (place.IsField || holder == Holder.BorrowedRef))
        {
            return Report(D.MoveOutOfOwningSlot, use, view, new EnumValue(Verb(use.Action)), new NameValue(Spell(place)), new TextValue(Remedy));
        }

        if(use.Role == UseRole.Receiver)
        {
            return use.For is { } member
                ? Report(D.ThisTierMismatch, use, view, new NameValue(MemberName(member)), new EnumValue(Needs(use)), new NameValue(Spell(place)), new EnumValue(Tier(holder)))
                : throw Missing(nameof(D.ThisTierMismatch), "the member called on the receiver");
        }

        if(!place.IsField && use.Action is UseAction.Move or UseAction.Replace or UseAction.Exchange or UseAction.End or UseAction.SlotBorrow && (use.Role == UseRole.Installed || IsInstalled(place, view)))
        {
            return Report(D.InstalledValueConsumed, use, view, new EnumValue(Verb(use.Action)), new NameValue(Spell(place)));
        }

        if(use.Action == UseAction.Write && holder is Holder.Frozen or Holder.ReadonlyRef)
        {
            return Report(D.WriteThroughReadingLease, use, view, new EnumValue(Verb(use.Action)), new NameValue(Spell(place)), new NameValue($"'{Spell(new Place(place.Root))}'"), new EnumValue(Tier(holder)));
        }

        if(use.Action == UseAction.Move)
        {
            return Escaped(use, holder, view);
        }

        if(ReferenceEquals(place.Root, BodyView.ThisRoot))
        {
            return within is Method { DeclaredThisTier: { } written } declaring
                ? Report(D.ThisTierInsufficient, use, view, new NameValue(declaring.Name), new EnumValue(Tier(BodyCheck.Held(written))), new EnumValue(Needs(use)))
                : throw Missing(nameof(D.ThisTierInsufficient), "a level the member writes, where the member that makes this use of 'this' writes none");
        }

        return use switch
        {
            { For: Parameter parameter } => Report(D.IncompatibleLend, use, view, new EnumValue(Tier(holder)), new NameValue($"'{Spell(place)}'"), new EnumValue(Needs(use)), new NameValue(parameter.Name)),
            { Until: LocalVariable } => throw new NotSupportedException($"ICE: {nameof(D.IncompatibleLend)} has no slot for the lease local the value is lent to, which the finding names."),
            _ => throw Missing(nameof(D.IncompatibleLend), "the parameter the value is lent to, which a use that fills none cannot give"),
        };
    }

    private static Finding Escaped(Use use, Holder holder, BodyView view)
    {
        var (action, destination) = use.For switch
        {
            Parameter parameter => ("pass", $"to parameter '{parameter.Name}'"),
            Expression target => ("store", StoreDestination(target)),
            _ => EscapedTo(view.Taker(use.At), view, use.Place.Root is SlotRead),
        };

        return Report(D.LentReferenceEscapes, use, view, new EnumValue(action), new EnumValue(Tier(holder)), new NameValue(Spell(use.Place)), new NameValue(destination));
    }

    private static (string Action, string Destination) EscapedTo(object? taker, BodyView view, bool read)
    {
        return taker switch
        {
            ReturnStatement => ("return", "from this member"),
            null when view.Returns is not null => ("return", "from this member"),
            null when view.Initializes is { } stored => ("store", $"in '{MemberName(stored)}'"),
            LocalDeclarationStatement { Local: var local } => ("store", $"in '{local.Name}'"),
            AssignmentExpression { Target: var target } => ("store", StoreDestination(target)),
            ReplaceExpression { Slot: var slot } => ("store", Named(slot) is { } name ? $"in '{name}'" : "in the slot of this exchange"),
            ObjectInitializerAssignment { MemberName: { } member } => ("store", $"in '{member}'"),
            TupleLiteralExpression => ("store", "in a tuple"),
            ResultConstructionExpression => ("store", "in a result"),
            TupleDeconstructionStatement when read => ("store", "in a deconstruction binding"),
            _ when read => ("move", "from the assignment result"),
            _ => throw Missing(nameof(D.LentReferenceEscapes), "the destination the Lease is moved to"),
        };
    }

    private static string StoreDestination(Expression target)
    {
        return Named(target) is { } name ? $"in '{name}'" : "in the target of this assignment";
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

    private static Finding Rowed(RowRefusal row, BodyView view)
    {
        return row.Reason switch
        {
            RowReason.Shared => Shared(row, view),
            RowReason.Captured => Captured(row, view),
            RowReason.NotAnOwningSlot => Report(D.NotAnOwningSlot, row.At, view, new EnumValue(Verb(UseAction.SlotBorrow)), new NameValue(Value(row.At)),
                new EnumValue(row.At is Expression slot && Operands.Unwrapped(slot) is ThisExpression ? "'this' is no location of the member" : "a temporary is held in no location")),
            RowReason.OwnedLocationAliasedByRef => Report(D.OwnedLocationAliasedByRef, row.At, view, new NameValue(ReferencePlace(row.At))),
            RowReason.PassedByRef => row.Subject is Parameter parameter && row.At is Expression passed && view.IsOwnedValue(passed.Type)
                ? Report(D.OwnedPassedByRef, passed, view, new EnumValue(Holding(passed)), new NameValue(Value(passed)), new NameValue(parameter.Name))
                : throw Unreported(nameof(D.OwnedPassedByRef), "a 'ref' to a location that is no bare 'ref' parameter or holds no owned value"),
            RowReason.RefResultOutlivesFieldGrant => row.Subject is { } called
                ? Report(D.RefResultOutlivesFieldGrant, row.At, view, new NameValue(MemberName(called)), new NameValue(ReferencePlace(row.At)))
                : throw Missing(nameof(D.RefResultOutlivesFieldGrant), "the member whose result returns by reference"),
            RowReason.MemberBoundByPattern => Report(D.OwnedMemberBoundByPattern, row.At, view,
                new NameValue(row.At is Pattern { Binding: { } name } ? name.Name : throw Missing(nameof(D.OwnedMemberBoundByPattern), "the name a pattern binds")),
                new OptionalValue(SlotKind.Name, null), new TextValue("Bind the whole value and reach the member through it, or take the member out of its slot with ':=' or '=:'.")),
            RowReason.ClrMemberOnOwnedValue => row.Subject is { } member && row.At is Expression receiver
                ? Report(D.ClrMemberOnOwnedValue, row.At, view, new NameValue(MemberName(member)), new NameValue($"'{Value(row.At)}'"), DiagnosticSnapshot.Type(receiver.Type), new TextValue(ForeignRemedy))
                : throw Missing(nameof(D.ClrMemberOnOwnedValue), "the .NET member called, which the model does not name for an interpolation hole or a list pattern the target supplies"),
            RowReason.ObligationPassedToClr => row.Subject is Passed { Member: { } member } passed && row.At is Expression value
                ? Report(D.ObligationPassedToClr, row.At, view, new NameValue($"'{Value(row.At)}'"), new EnumValue(OwnedTypes.DisciplineOf(value.Type).ToString().ToLowerInvariant()),
                    DiagnosticSnapshot.Type(value.Type), new NameValue(passed.Parameter.Name), new NameValue(MemberName(member)))
                : throw Missing(nameof(D.ObligationPassedToClr), "the .NET member and the parameter the value is passed to"),
            RowReason.ClrResultUnproven => row.Subject is { } member
                ? Report(D.ClrResultUnproven, row.At, view, new NameValue(MemberName(member)), DiagnosticSnapshot.Type(row.At is Expression result ? result.Type : ResultOf(member)))
                : throw Missing(nameof(D.ClrResultUnproven), "the .NET member whose result is taken"),
            RowReason.PendingTaskEscapes => row.Subject is Lending lending
                ? Report(D.PendingTaskEscapes, row.At, view, new EnumValue(Taking(row.At, view)), new NameValue(TaskNamed(row.At)), new NameValue(Lender(lending.Lender)),
                    new OptionalValue(SlotKind.Text, lending.Through is { } read ? new TextValue(Reading(read)) : null))
                : throw Missing(nameof(D.PendingTaskEscapes), "the lender of the Grant the task holds"),
            RowReason.LeaseOfUnownedValue => row.Subject is LocalVariable local
                ? Report(D.LeaseOfUnownedValue, row.At, view, new EnumValue(Tier(view.HolderOf(new Place(local)))), new NameValue(local.Name), new NameValue(row.At is Expression ? "the value of this expression" : "nothing"))
                : throw Missing(nameof(D.LeaseOfUnownedValue), "the Lease local declared"),
            RowReason.LeaseNameAssigned => row.At switch
            {
                LocalReferenceExpression { Local: var local } => Report(D.LeaseViolation, row.At, view, new NameValue(local.Name), new EnumValue("assign"), new EnumValue(Tier(view.HolderOf(new Place(local))))),
                ThisExpression => Report(D.LeaseViolation, row.At, view, new NameValue("this"), new EnumValue("assign"), new EnumValue(Tier(view.HolderOf(BodyView.ThisPlace)))),
                _ => throw Missing(nameof(D.LeaseViolation), "the Lease name assigned"),
            },
            _ => throw new ArgumentOutOfRangeException(nameof(row), row.Reason, "ICE: a row refused for a reason the reports do not know."),
        };
    }

    private static Finding Shared(RowRefusal row, BodyView view)
    {
        if(row.Subject is Field field)
        {
            return Report(D.OwnedValueInNonOwningField, row.At, view, new NameValue(Value(row.At)), new NameValue(field.Name));
        }

        if(row.Subject is SetterInput(var setter) && row.At is Expression value)
        {
            var owned = Operands.Selected(value).Prepend(value).FirstOrDefault(operand => view.IsOwnedValue(operand.Type));

            return Report(D.NoTierPosition, row.At, view, new EnumValue(setter is Property ? "Property" : "Indexer"),
                new NameValue(MemberName(setter)), DiagnosticSnapshot.Type(owned?.Type ?? value.Type));
        }

        var source = row.At is ElementReadExpression { OwnershipSource: { } tuple } ? tuple : row.At;

        return source is Expression expression && !UsesTable.Operand(expression, view).ReadPlaces.IsEmpty
            ? Report(D.LentReferenceEscapes, row.At, view, new EnumValue("store"), new EnumValue(Tier(Holder.Frozen)),
                new NameValue(Value(row.At)), new NameValue("as a shared value"))
            : throw Unreported(nameof(D.OwnedValueInNonOwningField), "an owned value shared with a destination that is not a field");
    }

    private static Finding Captured(RowRefusal row, BodyView view)
    {
        var (discipline, variable) = row.Subject switch
        {
            IMistType context => ("context", TypeDisplay.Mist(context)),
            { } root when root is LocalVariable or Installed or Expression || ReferenceEquals(root, BodyView.ThisRoot) => (Tier(view.HolderOf(new Place(root))), Spell(new Place(root))),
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
        if(place.Root is SlotRead read)
        {
            return Spell(read.Source);
        }

        var spelled = place.Root switch
        {
            LocalVariable local => local.Name,
            Installed { Scope: IMistType context } => $"the context value of '{TypeDisplay.Mist(context)}'",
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

    private static IMistType ResultOf(object member)
    {
        return member switch
        {
            Method method => method.ReturnType,
            Property property => property.Type,
            Indexer indexer => indexer.Type,
            _ => throw Missing(nameof(D.ClrResultUnproven), $"the result type of a {member.GetType().Name}"),
        };
    }

    private static string? Named(Expression expression)
    {
        return Operands.Unwrapped(expression) switch
        {
            LocalReferenceExpression { Local: var local } => local.Name,
            ThisExpression => "this",
            FieldReferenceExpression { Field: var field } => field.Name,
            MemberAccessExpression { Member: FieldResult { Field: var field } } access => Named(access.Receiver) is { } holder ? $"{holder}.{field.Name}" : field.Name,
            _ => null,
        };
    }

    private static string Value(object at)
    {
        return at is Expression expression && Named(expression) is { } name ? name : "the value of this expression";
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
            var named => Named(named),
        };
    }

    private static string Holding(Expression passed)
    {
        return Operands.Unwrapped(passed) switch
        {
            LocalReferenceExpression => "owned binding",
            FieldReferenceExpression or MemberAccessExpression { Member: FieldResult } => "owned field",
            _ => "owned value",
        };
    }

    private static string TaskNamed(object at)
    {
        return at switch
        {
            Expression named when Operands.Unwrapped(named) is LocalReferenceExpression { Local: var task } => $"task '{task.Name}'",
            LambdaExpression or LocalFunctionStatement => "a task it captures",
            _ => "this task",
        };
    }

    private static string Taking(object at, BodyView view)
    {
        if(at is LambdaExpression or LocalFunctionStatement)
        {
            return "capture";
        }

        var task = view.Taker(at) is AsyncExpression wrapped ? wrapped : at;

        return view.Taker(task) switch
        {
            FunctionReferenceExpression or MethodGroupExpression => "capture",
            ReturnStatement => "return",
            null when view.Returns is not null => "return",
            AssignmentExpression assignment when ReferenceEquals(assignment.Target, task) => "assign",
            SwapExpression or ReplaceExpression => "exchange",
            LocalDeclarationStatement => "alias",
            InvocationExpression or NewExpression => "pass",
            _ => "store",
        };
    }

    private static string Lender(Place lender)
    {
        return lender.Root is Installed { Scope: IMistType context } ? TypeDisplay.Mist(context) : Spell(lender);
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

    private static NotSupportedException Unreported(string closest, string finding)
    {
        return new NotSupportedException($"ICE: no descriptor in the catalogue reports {finding}; {closest}, the closest, names something else.");
    }
}