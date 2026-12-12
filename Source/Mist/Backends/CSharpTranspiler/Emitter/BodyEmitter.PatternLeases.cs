using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Scopes;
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

    internal sealed record PatternStorage(string Location, string? Selection = null, IMistType? Carrier = null);

    private static PatternStorage? LocatePatternSource(Expression scrutinee, DiagnosticBag diagnostics, LocalVariable[] bindings)
    {
        var source = LocationOperand(scrutinee);
        if(source is LocalReferenceExpression { IsNarrowed: true } narrowed)
        {
            return new PatternStorage(LocalNames.Of(narrowed.Local), Carrier: narrowed.Local.Type);
        }

        if(RepeatableLocation(source))
        {
            return new PatternStorage(RenderDirectLocation(source, diagnostics));
        }

        if(ArrayStorage(source, diagnostics) is { } element)
        {
            return element;
        }

        if(source is not SwitchExpression choice || !bindings.All(binding => SameLocationType(scrutinee.Type, binding.Type)))
        {
            return null;
        }

        return SelectedPatternStorage(choice, diagnostics, bindings.Any(LocalNames.RequiresPatternCell));
    }

    private static PatternStorage? ArrayStorage(Expression source, DiagnosticBag diagnostics)
    {
        if(LocationOperand(source) is not IndexExpression { Indexer: null, Slice: null } item
            || Indexability.ArrayElement(item.Receiver.Type) is null || Indexability.IsRange(item.Index.Type))
        {
            return null;
        }

        var pair = TemporaryName();
        var selection = $"({Render(item.Receiver, diagnostics)}, {Render(item.Index, diagnostics)}) is var {pair}";
        return new PatternStorage($"{pair}.Item1[{pair}.Item2]", selection);
    }

    private static void BindPatternLocations(Pattern pattern, Expression source, object test, PatternStorage? storage, bool held = false)
    {
        if(storage is not null)
        {
            foreach(var binding in LocationBindings(pattern, source, test, held))
            {
                var stored = StoredLocations.Of(storage.Location, storage.Carrier ?? source.Type, binding.Type, storage.Carrier is not null)!;
                if(stored != storage.Location)
                {
                    LifetimeLowering.RequireRuntime();
                }

                LocalNames.BindPatternLocation(binding, stored);
            }
        }
    }

    private static IEnumerable<LocalVariable> LocationBindings(Pattern pattern, Expression source, object test, bool held)
    {
        var plan = LifetimeLowering.Active;
        var carrier = StoredLocations.Carrier(LocationOperand(source));
        return WholeBindings(pattern).Where(binding => !ReferenceEquals(plan.Taken(test)?.Site.Binding, binding)
            && StructLeases.PatternUsesLocation(binding, plan.Tiers, held)
            && (SameLocationType(carrier, binding.Type)
                || (StoredLocations.Of("", carrier, binding.Type) is not null && !LocalNames.HeldOverAwait(binding))));
    }

    private static PatternStorage? SwitchPatternStorage(SwitchExpression choice, DiagnosticBag diagnostics)
    {
        var held = LifetimeLowering.Active.HoldsScrutinee(choice);
        var bindings = choice.Arms.SelectMany(arm => LocationBindings(arm.Pattern, choice.Scrutinee, arm, held)).ToArray();
        if(bindings.Length == 0)
        {
            return null;
        }

        return held && LifetimeLowering.LentAt(choice.Scrutinee) is { } holder
            ? new PatternStorage(holder.Temp) : LocatePatternSource(choice.Scrutinee, diagnostics, bindings);
    }

    private static string EmitSwitchStorage(SwitchExpression choice, PatternStorage? storage, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(storage is not null && LifetimeLowering.LentAt(choice.Scrutinee) is null)
        {
            if(storage.Selection is { } selection)
            {
                writer.WriteLine($"_ = {selection};");
            }

            return storage.Location;
        }

        var subject = storage?.Location ?? TemporaryName();
        writer.Write(storage is not null ? "_ = " : $"var {subject} = ");
        EmitScrutinee(choice.Scrutinee, 0, writer, diagnostics);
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

    internal static PatternStorage? EmitSwitchSubject(SwitchExpression choice, int precedence, CSharpWriter writer, DiagnosticBag diagnostics, out bool live)
    {
        var storage = SwitchPatternStorage(choice, diagnostics);
        live = storage?.Selection is not null || RetestsLocation(choice, storage);
        if(live)
        {
            writer.Append(storage!.Selection is { } selection ? $"({selection})" : "true");
        }
        else
        {
            EmitScrutinee(choice.Scrutinee, precedence, writer, diagnostics);
        }

        return storage;
    }

    internal static void EmitArmTest(SwitchArm arm, SwitchExpression choice, PatternStorage? storage, CSharpWriter writer, DiagnosticBag diagnostics,
        bool live = false, string guardLead = " when ", bool includeGuard = true)
    {
        if(live)
        {
            writer.Append($"var _ when {storage!.Location} is ");
            guardLead = " && ";
        }

        BindPatternLocations(arm.Pattern, choice.Scrutinee, arm, storage, LifetimeLowering.Active.HoldsScrutinee(choice));
        EmitArmHead(arm, NarrowedUnion(choice), writer, diagnostics, guardLead, includeGuard);
    }

    private static bool RepeatableLocation(Expression source, bool writable = true)
    {
        source = LocationOperand(source);
        return source switch
        {
            LocalReferenceExpression { IsNarrowed: false } or ThisExpression or BackingFieldReferenceExpression or TypeReferenceExpression => true,
            FieldReferenceExpression field => !writable || WritableField(field.Field, source, null),
            MemberAccessExpression { IsConditional: false, Member: FieldResult field, Receiver: var receiver } =>
                (!writable || WritableField(field.Field, source, receiver)) && RepeatableLocation(receiver, writable && !TypeNameEmitter.IsReferenceKind(receiver.Type)),
            _ => false,
        };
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

    internal static void EmitConstructorBody(Constructor constructor, MemberType owner, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var enclosing = constructing;
        constructing = constructor;
        try
        {
            EmitMethodBody(constructor, constructor.Body!, writer, diagnostics, owner: owner);
        }
        finally
        {
            constructing = enclosing;
        }
    }

    private static void EmitMatchedBlock(Expression condition, Block body, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(condition is not IsPatternExpression { Pattern.Binding: { } binding }
            || LocalNames.PatternLocation(binding) is not { } location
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