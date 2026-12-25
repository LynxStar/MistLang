using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Ownership;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static IEnumerable<LocalVariable> WholeBindings(Pattern pattern)
    {
        if(pattern.Binding is { } binding)
        {
            yield return binding;
        }

        IEnumerable<Pattern> parts = pattern switch
        {
            NegatedPattern negated => [negated.Operand],
            ConjunctionPattern conjunction => conjunction.Operands,
            DisjunctionPattern disjunction => disjunction.Operands,
            _ => [],
        };
        foreach(var part in parts.SelectMany(WholeBindings))
        {
            yield return part;
        }
    }

    internal record PatternStorage(string Location, string? Selection = null, IMistType? Carrier = null, string? Loan = null,
        bool HeldField = false, bool Stable = false, string? AsyncOptionalLoan = null)
    {
        public string? Copy { get; init; }

        public string Tested => Copy ?? Location;

        public string? TestedLoan => Copy is null ? Loan ?? AsyncOptionalLoan : null;
    }

    private static PatternStorage? LocatePatternSource(Expression scrutinee, DiagnosticBag diagnostics, PatternLocationBinding[] bindings)
    {
        var source = LocationOperand(scrutinee);
        if(source is LocalReferenceExpression local && BorrowedCarrierName(local.Local) is { } loan)
        {
            return new PatternStorage($"{loan}.Value", Carrier: local.Local.Type, Loan: loan);
        }

        if(UnitHoisting.BorrowOf(scrutinee) is { } borrow)
        {
            return new PatternStorage($"{borrow}.Value", Loan: borrow);
        }

        if(source is LocalReferenceExpression reference && AsyncOptionalLoanName(reference.Local) is { } optional)
        {
            return AsyncOptionalPayload(reference) ? new PatternStorage($"{optional}.Member", Stable: true)
                : new PatternStorage($"{optional}.Value", Stable: true, AsyncOptionalLoan: optional);
        }

        if(source is LocalReferenceExpression { IsNarrowed: false } stable && LocalNames.StablePatternLocation(stable.Local) is { } stableLocation)
        {
            return new PatternStorage(stableLocation, Stable: true);
        }

        if(source is LocalReferenceExpression { IsNarrowed: true } narrowed)
        {
            return new PatternStorage(LocalNames.Of(narrowed.Local), Carrier: narrowed.Local.Type, HeldField: ReplaysHeldPatternLocation(source), Stable: LocalNames.HasCell(narrowed.Local));
        }

        if(OptionalPatternLender(source, bindings) is { } lender)
        {
            return SelectAsyncOptionalPatternSource(lender, diagnostics);
        }

        if(LenderStorage.Of(source, WritableField) is { } storage)
        {
            using var located = bindings.Any(binding => binding.Project is not null) ? LocatingElement(source) : null;
            return PatternLocation(source, storage, diagnostics);
        }

        if(CanSelectAsyncPatternSource(source))
        {
            var selected = TemporaryName();
            var location = new CSharpWriter();
            EmitAsyncLocationOperand(source, source.Type, location, diagnostics);
            LifetimeLowering.RequireRuntime();
            var carrier = TypeNameEmitter.EmitInferable(source.Type);
            return new PatternStorage($"{selected}()", $"(({TypeNames.Of("MistOwnership")}.LoanLocation<{carrier}>)({location})) is var {selected}", Stable: true);
        }

        if(UnionPatternLender(source, bindings) is { } union)
        {
            return SelectUnionPatternSource(union, diagnostics);
        }

        if(OptionalPatternLender(source, bindings, stack: true) is { } stack)
        {
            return SelectAsyncOptionalPatternSource(stack, diagnostics);
        }

        if(source is SwitchExpression choice
            && SelectedPatternStorage(choice, diagnostics, bindings.Any(binding => LocalNames.RequiresPatternCell(binding.Local))) is { } selectedStorage)
        {
            return selectedStorage;
        }

        if(UnionPatternLender(source, bindings, stack: true) is { } stackUnion)
        {
            return SelectUnionPatternSource(stackUnion, diagnostics);
        }

        return null;
    }

    private static PatternStorage PatternLocation(Expression source, LenderStorage storage, DiagnosticBag diagnostics)
    {
        if(!storage.RequiresSelection)
        {
            return new PatternStorage(RenderDirectLocation(source, diagnostics),
                HeldField: ReplaysHeldPatternLocation(source), Stable: source is LocalReferenceExpression local
                    && (LocalNames.HasCell(local.Local) || LocalNames.StablePatternLocation(local.Local) is not null));
        }

        var carried = UnitHoisting.CarriedRoot(source);
        var selected = carried ?? TemporaryName();
        using var substitutions = new UnitHoisting.Hoisting([], []);
        string root;
        if(storage.Element is { } item)
        {
            root = $"({Render(item.Receiver, diagnostics)}, {Render(item.Index, diagnostics)})";
            substitutions.Bind(item, $"{selected}.Item1[{selected}.Item2]", isLocation: true);
        }
        else
        {
            root = RenderAt(storage.Receiver!, RelationalPrecedence, diagnostics);
            substitutions.Bind(storage.Receiver!, selected, isLocation: true);
        }

        return new PatternStorage(RenderDirectLocation(source, diagnostics),
            carried is null ? $"{root} is var {selected}" : $"({selected} = {root}) is var _");
    }

    private static void BindPatternLocations(Pattern pattern, Expression source, object test, PatternStorage? storage, bool held = false)
    {
        if(storage is not null)
        {
            foreach(var binding in LocationBindings(pattern, source, test, held, storage.HeldField))
            {
                var slot = binding.Project?.Invoke(storage.Location) ?? storage.Location;
                var carrier = binding.Project is null ? storage.Carrier ?? source.Type : binding.Type;
                if(binding.Project is null && storage.Loan is { } loan)
                {
                    if(SameLocationType(carrier, binding.Local.Type))
                    {
                        borrowerAliases![binding.Local] = loan;
                        LocalNames.BindPatternLocation(binding.Local, storage.Location);
                    }
                    else if(BorrowedCarrier.Member(carrier, binding.Local.Type) is { } member)
                    {
                        LocalNames.BindPatternLocation(binding.Local, $"{loan}.{member}");
                    }

                    continue;
                }

                if(binding.Project is null && storage.AsyncOptionalLoan is { } optional)
                {
                    if(SameLocationType(carrier, binding.Local.Type))
                    {
                        asyncOptionalAliases![binding.Local] = optional;
                        LocalNames.BindPatternLocation(binding.Local, storage.Location, stable: true);
                    }
                    else
                    {
                        LocalNames.BindPatternLocation(binding.Local, $"{optional}.Member", stable: true);
                    }

                    continue;
                }

                var stored = StoredLocations.Of(slot, carrier, binding.Local.Type, storage.Carrier is not null)!;
                var narrowed = stored != slot;
                if(narrowed)
                {
                    LifetimeLowering.RequireRuntime();
                }

                LocalNames.BindPatternLocation(binding.Local, stored, stable: storage.Stable,
                    heldField: storage.HeldField && (narrowed || ReplaysHeldPatternLocation(source)),
                    replayNarrowing: !storage.HeldField && narrowed && LocalNames.HeldOverAwait(binding.Local));
            }
        }
    }

    private static void BindHeldPatternReborrows(SwitchArm arm, DiagnosticBag diagnostics)
    {
        // Guard planning needs the reborrow's location before the matching test is emitted.
        foreach(var (node, withinArm) in BodyWalker.DescendantsAndSelf(arm, true, (node, withinArm) => withinArm && !NestedCallable(node)))
        {
            if(!withinArm)
            {
                continue;
            }

            switch(node)
            {
                case IsPatternExpression test when ReplaysHeldPatternLocation(test.Scrutinee):
                    BindPatternLocations(test.Pattern, test.Scrutinee, test, LocatePatternSource(test.Scrutinee, diagnostics, []));
                    break;
                case SwitchExpression choice when ReplaysHeldPatternLocation(choice.Scrutinee):
                    var storage = LocatePatternSource(choice.Scrutinee, diagnostics, []);
                    foreach(var nested in choice.Arms)
                    {
                        BindPatternLocations(nested.Pattern, choice.Scrutinee, nested, storage);
                    }

                    break;
            }
        }
    }

    private static IEnumerable<PatternLocationBinding> LocationBindings(Pattern pattern, Expression source, object test, bool held, bool heldField = false)
    {
        var plan = LifetimeLowering.Active;
        var operand = LocationOperand(source);
        var carrier = StoredLocations.Carrier(operand);
        var bindings = WholeBindings(pattern).Select(local => new PatternLocationBinding(local, carrier));
        if(HasBorrowedPatternRoot(operand, plan.Tiers))
        {
            bindings = bindings.Concat(PositionalLocationBindings(pattern, carrier));
        }

        return bindings.Where(binding => !ReferenceEquals(plan.Taken(test)?.Site.Binding, binding.Local)
            && StructLeases.PatternUsesLocation(binding.Local, plan.Tiers, held)
            && (SameLocationType(binding.Type, binding.Local.Type)
                || (StoredLocations.Of("", binding.Type, binding.Local.Type) is not null
                    && (heldField || !LocalNames.HeldOverAwait(binding.Local)
                        || (test is IsPatternExpression && CanReplayPatternSource(operand, binding))))));
    }

    private static bool CanReplayPatternSource(Expression source, PatternLocationBinding binding)
    {
        return HasAsyncPatternSource(source, [binding])
            || (LocalNames.CanReplayPattern(binding.Local) && StructLeases.ResumableLender(source, LifetimeLowering.Active.Tiers) is not null);
    }

    private static PatternStorage? SwitchPatternStorage(
        SwitchExpression choice, DiagnosticBag diagnostics, bool copied, Func<Pattern, IMistType, bool>? borrows = null)
    {
        var held = LifetimeLowering.Active.HoldsScrutinee(choice);
        var owner = LifetimeLowering.Active.SwitchFieldOwner(choice);
        var heldField = owner is not null || ReplaysHeldPatternLocation(choice.Scrutinee);
        var bindings = choice.Arms.SelectMany(arm => LocationBindings(arm.Pattern, choice.Scrutinee, arm, held, heldField)).ToArray();
        if(bindings.Length == 0 && !choice.Arms.Any(arm => (borrows ?? BorrowsPatternReceiver)(arm.Pattern, choice.Scrutinee.Type)))
        {
            return null;
        }

        if(owner is not null)
        {
            var source = LocationOperand(choice.Scrutinee);
            return LenderStorage.Of(source, WritableField, held: owner) is null
                ? null
                : new PatternStorage(RenderDirectLocation(source, diagnostics), HeldField: true);
        }

        return held && LifetimeLowering.LentAt(choice.Scrutinee) is { } holder
            ? new PatternStorage(holder.Temp) : LocateTestedSource(choice.Arms.Select(arm => arm.Pattern), choice.Scrutinee, diagnostics, bindings, copied);
    }

    private static string EmitSwitchStorage(SwitchExpression choice, PatternStorage? storage, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(storage is not null && LifetimeLowering.Active.SwitchFieldOwner(choice) is null && LifetimeLowering.LentAt(choice.Scrutinee) is null)
        {
            if(storage.Selection is { } selection)
            {
                writer.WriteLine($"_ = {selection};");
            }

            return storage.Location;
        }

        var subject = storage?.Location ?? TemporaryName();
        writer.Write(storage is not null ? "_ = " : $"var {subject} = ");
        var (_, _, copyOptional, retainOptional) = SwitchPatternReceiver(choice);
        using var viewed = ThroughBound(choice.Scrutinee, choice.Arms.Select(arm => arm.Pattern));
        EmitScrutinee(choice.Scrutinee, 0, writer, diagnostics, copyOptional: copyOptional, retainOptional: retainOptional, tested: choice.Arms.Select(arm => arm.Pattern));
        writer.Append(";");
        writer.AppendLine();
        return subject;
    }

    private static bool RetestsLocation(SwitchExpression choice, PatternStorage? storage)
    {
        if(storage is null)
        {
            return false;
        }

        var guarded = false;
        foreach(var arm in choice.Arms)
        {
            if(guarded && arm.Pattern is not CatchAllPattern { Binding: null })
            {
                return true;
            }

            guarded |= arm.Guard is not null;
        }

        return false;
    }

    internal static PatternStorage? EmitSwitchSubject(SwitchExpression choice, int precedence, CSharpWriter writer, DiagnosticBag diagnostics, out bool live, bool native = false)
    {
        using var viewed = ThroughBound(choice.Scrutinee, choice.Arms.Select(arm => arm.Pattern));
        var copied = CopiesScrutinee(choice, native);
        var reads = SharedReads.Plan(choice, copied, forwards: true);
        reads = reads is { ForwardsArms: false } && TestsEachArm(choice, copied) ? null : reads;
        using var sharing = reads?.Enter();
        var storage = SwitchPatternStorage(choice, diagnostics, copied);
        var copies = TestsCopyOfLocation(choice, storage, copied);
        if(copies && choice.Arms.Any(arm => BorrowsPatternReceiver(arm.Pattern, choice.Scrutinee.Type)))
        {
            storage = storage! with { Copy = TemporaryName() };
        }

        live = storage?.Copy is not null || storage?.Selection is not null || RetestsLocation(choice, storage)
            || (storage is not null && !copies && (reads is not null || choice.Arms.Any(arm => BorrowsPatternReceiver(arm.Pattern, choice.Scrutinee.Type))));
        if(live)
        {
            var copy = storage!.Copy is null ? null : $"{RenderAt(choice.Scrutinee, RelationalPrecedence, diagnostics)} is var {storage.Copy}";
            var selected = string.Join(" && ", new[] { storage.Selection, copy, reads?.Cells(storage.Tested) }.OfType<string>());
            if(reads is null && ObserveRepeatedReads(choice, storage) is var (observations, tests))
            {
                writer.Append($"({string.Join(" && ", new[] { storage.Selection, observations.Declarations(storage.Location) }.OfType<string>())})");
                return new ObservedStorage(storage, tests);
            }

            writer.Append(selected.Length > 0 ? $"({selected})" : "true");
        }
        else
        {
            var (readReceiver, _, copyOptional, retainOptional) = SwitchPatternReceiver(choice);
            if(reads is null && !readReceiver && !copyOptional && !retainOptional && !copies && EmitOrderedSubject(choice, storage, writer, diagnostics) is { } ordered)
            {
                live = true;
                return ordered;
            }

            var held = reads is null ? null : TemporaryName();
            writer.Append(held is null ? "" : "(");
            using var elements = native && choice.Arms.All(arm => arm.Guard is null) ? CopyChangedElements(choice.Scrutinee, diagnostics) : null;
            EmitScrutinee(choice.Scrutinee, held is null ? precedence : RelationalPrecedence + 1, writer, diagnostics, readReceiver, copyOptional, retainOptional,
                choice.Arms.Select(arm => arm.Pattern));
            writer.Append(held is null ? "" : $" is var {held} && {reads!.Cells(held)} ? {held} : default!)");
        }

        return reads is null ? storage : new SharedStorage(reads, storage);
    }

    internal static void EmitArmTest(SwitchArm arm, SwitchExpression choice, PatternStorage? storage, CSharpWriter writer, DiagnosticBag diagnostics,
        bool live = false, string guardLead = " when ", bool includeGuard = true, Action<string>? emitGuard = null, bool forceGuard = false, bool alone = false)
    {
        (emitGuard, forceGuard) = FallbackGuard(arm, choice, emitGuard, forceGuard, writer);
        using var sharing = storage is SharedStorage shared ? shared.Reads.Enter() : null;
        var observed = storage as ObservedStorage;
        storage = observed?.Located ?? (storage is SharedStorage { Located: var located } ? located : storage);
        BindPatternLocations(arm.Pattern, choice.Scrutinee, arm, storage, LifetimeLowering.Active.HoldsScrutinee(choice));
        if(observed?.Tests.TryGetValue(arm, out var observation) == true)
        {
            var test = SwitchObservations.Render(observation, observed.Location, diagnostics);
            writer.Append($"var _ when {(test == "true" ? "true is var _" : test)}");
            EmitArmGuard(arm, " && ", includeGuard, emitGuard, forceGuard, writer, diagnostics);
            return;
        }

        if(storage is not null && (alone ? TestsReceiverItself(arm.Pattern, choice.Scrutinee.Type) : BorrowsTested(arm.Pattern, choice.Scrutinee, storage)))
        {
            var reads = SharedReads.Plan([arm.Pattern], inPlace: true);
            using var planned = reads?.Enter();
            using var copies = new NarrowedCopyScope(WritesPatternReceiver(arm.Pattern)
                && RepeatsNarrowedWrite(PackTuplePatterns.Reached(choice).Select(reached => reached.Pattern), choice.Scrutinee.Type));
            var condition = sharedReads?.Forwards(choice.Scrutinee.Type) == true
                ? sharedReads.RenderForwarded(arm, storage.Tested, choice.Scrutinee.Type, diagnostics)
                : RenderLocatedPattern(arm.Pattern, storage.Tested, choice.Scrutinee.Type, diagnostics, storage.TestedLoan);
            writer.Append($"var _{guardLead}{(reads is null ? "" : $"{reads.Cells(storage.Tested)} && ")}{condition}");
            if(includeGuard && emitGuard is not null && (arm.Guard is not null || forceGuard))
            {
                emitGuard(" && ");
            }
            else if(includeGuard && arm.Guard is { } guard)
            {
                writer.Append($" && {RenderCondition(guard, GetPrecedence(BinaryOperatorKind.LogicalAnd), diagnostics)}");
            }

            return;
        }

        if(live)
        {
            writer.Append($"var _ when {storage!.Tested} is ");
            guardLead = " && ";
        }

        var (_, copyBindings, copyOptional, retainOptional) = SwitchPatternReceiver(choice);
        using var kept = KeepReads(!live && !alone && choice.Arms.Count(other => ObservesMember(other.Pattern)) > 1);
        EmitArmHead(arm, choice.Scrutinee.Type, NarrowedUnion(choice), writer, diagnostics, guardLead, includeGuard,
            copyBindings: !live && (guardLead == " when " ? copyBindings : copyOptional), retainOptional: !live && retainOptional, emitGuard: emitGuard, forceGuard: forceGuard);
    }

    internal static void EmitArmHead(
        SwitchArm arm, IMistType subject, UnionType? narrowed, CSharpWriter writer, DiagnosticBag diagnostics,
        string guardLead = " when ", bool includeGuard = true, bool copyBindings = false, bool retainOptional = false, Action<string>? emitGuard = null, bool forceGuard = false)
    {
        var copyOptional = copyBindings && IsOptionalBoxedStruct(subject);
        using var scrutinee = Subject(subject, copyOptional);
        using var armed = ArmHead();
        var owned = Evaluated(arm.Pattern);
        var reads = SharedReads.Plan([arm.Pattern], SharedReads.Suspends(arm));
        using var sharing = reads?.Enter();
        var hoisted = new List<HoistedTest>();
        var tested = reads?.Hoist(hoisted);

        var evaluating = owned.Count > 0 ? TemporaryName() : null;
        var head = evaluating is null ? writer : new CSharpWriter();
        var (members, original, guardReceiver) = OptionalReceiverPatterns(arm.Pattern, subject, retainOptional);
        var optionalEnd = original is null ? "" : ")";

        if(original is not null)
        {
            writer.Append($"({original}, ");
        }

        if(evaluating is not null)
        {
            writer.Append(copyBindings && !copyOptional ? $"{{ {SlotBases.Copy}: var {evaluating} }}" : $"var {evaluating}");
            writer.Append($"{optionalEnd}{guardLead}");
        }

        using var prelude = evaluating is null ? null : EmitPrelude(owned, "", writer, diagnostics);

        if(narrowed is { } union)
        {
            EmitUnionArmPattern(arm.Pattern, union, hoisted, head, diagnostics);
        }
        else if(EnumVariantTested(arm.Pattern) is { } variant)
        {
            var bound = TemporaryName();
            head.Append($"var {bound}");
            hoisted.Add(new HoistedTest(VariantTest(bound, variant, diagnostics)));
        }
        else if(copyBindings && arm.Guard is null && arm.Pattern.Binding is { } binding && IsBoxedStruct(binding.Type)
            && arm.Pattern is CatchAllPattern or PropertyPattern { TypeTest: null, Subpatterns.Count: 0 })
        {
            head.Append($"{{ {SlotBases.Copy}: var {LocalNames.Of(binding)} }}");
        }
        else
        {
            var (patternText, nested) = RenderPattern(members, diagnostics, copyBindings: copyBindings, optionalGuardReceiver: guardReceiver);
            patternText = string.IsNullOrEmpty(tested) ? patternText : $"{tested}({patternText})";
            head.Append(original is not null && members is CatchAllPattern { Binding: null } ? "_" : patternText);
            hoisted.AddRange(nested);
        }

        if(evaluating is not null)
        {
            writer.Append($" && {evaluating} is {head}");
        }
        else if(retainOptional)
        {
            writer.Append(optionalEnd);
        }

        if(hoisted.Count > 0)
        {
            writer.Append(evaluating is null ? guardLead.TrimEnd() : "");
            EmitHoistedTests(hoisted, evaluating is null ? " " : " && ", writer, diagnostics);
        }

        EmitArmGuard(arm, hoisted.Count > 0 || evaluating is not null ? " && " : guardLead, includeGuard, emitGuard, forceGuard, writer, diagnostics);
    }

    private static void EmitArmGuard(
        SwitchArm arm, string lead, bool includeGuard, Action<string>? emitGuard, bool forceGuard, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(includeGuard && (arm.Guard is not null || forceGuard))
        {
            if(emitGuard is null)
            {
                EmitSwitchGuard(arm.Guard!, lead, writer, diagnostics);
            }
            else
            {
                emitGuard(lead);
            }
        }
    }

    private static bool RepeatableLocation(Expression source)
    {
        return LenderStorage.Of(LocationOperand(source), WritableField) is { RequiresSelection: false };
    }

    private static bool WritableField(Field field, Expression access, Expression? receiver)
    {
        if(!field.Modifiers.IsReadonly && field.DeclaringType?.Modifiers.IsReadonly != true)
        {
            return true;
        }

        return constructing is { Body: { } body } && ReferenceEquals(constructing.DeclaringType, field.DeclaringType)
            && constructing.Modifiers.IsStatic == field.Modifiers.IsStatic && receiver is null or ThisExpression or TypeReferenceExpression
            && BodyWalker.DescendantsAndSelf(body, true, (node, inside) => inside && !NestedCallable(node))
                .Any(entry => entry.State && ReferenceEquals(entry.Node, access));
    }

    private static bool NestedCallable(object node)
    {
        return node is LambdaExpression or LocalFunctionStatement or AsyncExpression { IsLift: true } or AsyncBlockExpression;
    }

    [ThreadStatic]
    private static Constructor? constructing;

    internal static void EmitConstructorBody(Constructor constructor, MemberType owner, CSharpWriter writer, DiagnosticBag diagnostics, string? construction = null)
    {
        var enclosing = constructing;
        constructing = constructor;
        try
        {
            EmitMethodBody(constructor, constructor.Body!, writer, diagnostics, owner: owner, construction: construction);
        }
        finally
        {
            constructing = enclosing;
        }
    }

    private static void EmitMatchedBlock(Expression condition, Block body, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(condition is not IsPatternExpression { Pattern.Binding: { } binding }
            || LocalNames.PatternLocation(binding) is not { } location || BorrowedCarrierName(binding) is not null || AsyncOptionalLoanName(binding) is not null
            || awaitsCleanup || blockingAwaits || ContainsAwait(body) || BodyWalker.DescendantsAndSelf(body).Any(NestedCallable))
        {
            EmitBlock(body, writer, diagnostics);
            return;
        }

        var name = LocalNames.Identifier(binding);
        writer.WriteLine($"ref {TypeNameEmitter.EmitInferable(binding.Type)} {name} = ref {location};");
        LocalNames.BindPatternLocation(binding, name);
        try
        {
            EmitBlock(body, writer, diagnostics);
        }
        finally
        {
            LocalNames.BindPatternLocation(binding, location);
        }
    }
}