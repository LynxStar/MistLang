using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class ConstructorEmitter
{
    /// <param name="structInitNames">
    /// The per-ancestor initializer names when the declaring type is a struct, which turns a chain
    /// clause C# cannot express into a call at the top of the body. A same-type chain keeps its
    /// native clause so C# runs declaration initializers only in the target constructor.
    /// Null for a class, which keeps its real chain clause.
    /// </param>
    /// <param name="nameOverride">
    /// The emitted constructor name when the constructor is written into a type other than the
    /// one that declared it -- a newtype duplicating its source's members emits them under its
    /// own name.
    /// </param>
    public static void Emit(
        Constructor constructor,
        MemberType declaringType,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        IReadOnlyDictionary<StructType, string>? structInitNames = null,
        string? nameOverride = null)
    {
        if(IntrinsicCloneEmitter.Forwards(constructor.Modifiers, declaringType))
        {
            IntrinsicCloneEmitter.EmitConstructor(constructor, writer, diagnostics);
            return;
        }

        if(UnionSpecialization.IsSharedBase(declaringType))
        {
            SharedBases.EmitConstructor(constructor, writer, diagnostics);
            return;
        }

        if(AsyncConstruction.Applies(constructor))
        {
            AsyncConstructorEmitter.Emit(constructor, (ConcreteType)declaringType, writer, diagnostics);
            return;
        }

        using var borrowedCarriers = BodyEmitter.EnterBorrowedCarriers(constructor);
        using var constructionScope = constructor.Modifiers.IsStatic ? ConstructorWitnesses.NativeScope() : null;
        var modifiers = ResolveModifiers(constructor, declaringType);
        var parameters = ParameterEmitter.Emit(constructor.ParametersList, diagnostics, method: constructor);
        var concrete = declaringType as ConcreteType;
        using var defaults = !constructor.Modifiers.IsStatic && concrete is not null ? DefaultWitnesses.UsingStored(concrete) : null;
        var witnesses = constructor.Modifiers.IsStatic || concrete is null ? [] : DefaultWitnesses.Stored(concrete);
        var constructionWitnesses = constructor.Modifiers.IsStatic || concrete is null ? [] : ConstructorWitnesses.Stored(concrete);
        var routed = constructor.Modifiers.IsStatic || concrete is null ? [] : SlotRoutes.Carried(concrete);
        var parts = SlotRoutes.HiddenParameters(routed)
            .Concat(witnesses.Select(DefaultConstraintWitness.Parameter)).Concat(ConstructorWitnesses.Parameters(constructionWitnesses)).ToList();
        parts.AddRange(ContextKeyWitnesses.Parameters(constructor));
        var hidden = parts.ToList();
        using var contextScope = ContextKeyWitnesses.Entering(constructor);
        var marker = OverloadNames.Marker(constructor);

        if(marker is not null)
        {
            parts.Insert(0, OverloadNames.MarkerParameter(marker));
        }

        if(parameters.Length > 0)
        {
            parts.Add(parameters);
        }

        var passed = constructor.ParametersList.Select(parameter => DynamicOperands.Forwarded(parameter, constructor)).ToList();

        var twinned = routed.Count > 0 && ContextKeyWitnesses.Parameters(constructor).Count == 0 && ClosingWitnesses.ConstructsPlain(concrete);

        if(twinned)
        {
            UnwitnessedConstructor.Emit(concrete, modifiers, nameOverride ?? TypeEmitter.CleanName(declaringType),
                new[] { marker is null ? "" : OverloadNames.MarkerParameter(marker), parameters }.Where(part => part.Length > 0), passed, writer, diagnostics,
                marker is null ? null : OverloadNames.MarkerArgument(marker), constructor.DeclaredAttributesList);
            modifiers = UnwitnessedConstructor.Hidden(concrete, modifiers);
        }

        if((witnesses.Count > 0 || constructionWitnesses.Count > 0) && concrete is not null)
        {
            var supplied = SlotRoutes.HiddenNames(routed).Concat(DefaultWitnesses.CompatibilityArguments(concrete, factory: false)).ToList();
            supplied.AddRange(ContextKeyWitnesses.Erased(constructor));
            supplied.AddRange(passed);
            var compatible = string.Join(", ", SlotRoutes.HiddenParameters(routed).Append(parameters).Where(part => part.Length > 0));

            if(marker is not null)
            {
                supplied.Insert(0, OverloadNames.MarkerArgument(marker));
                compatible = string.Join(", ", new[] { OverloadNames.MarkerParameter(marker), compatible }.Where(part => part.Length > 0));
            }

            writer.WriteLine($"{modifiers}{nameOverride ?? TypeEmitter.CleanName(declaringType)}({compatible}) : this({string.Join(", ", supplied)})");
            using(writer.Block())
            {
            }

            writer.WriteBlankLine();
        }

        var name = nameOverride ?? TypeEmitter.CleanName(declaringType);
        var construction = ConstructionLowering.TracksConstructor(constructor) ? ConstructionLowering.CallParameter : null;
        var trackedReceiver = construction is not null && concrete is not null && ConstructionLowering.TracksStructFields(concrete);
        var loweredToCall = declaringType is StructType && structInitNames is not null
            && constructor.ChainKind != ConstructorChainKind.This;
        var trackedChain = construction is not null && ConstructionLowering.TracksConstructorChain(constructor);
        var chainConstruction = trackedChain && !loweredToCall
            ? $"{construction}.Chained" : null;
        AttributeEmitter.EmitLines(twinned ? UnwitnessedConstructor.CompilerRead(constructor.DeclaredAttributesList) : constructor.DeclaredAttributesList, writer, diagnostics);
        if(construction is not null)
        {
            var runtime = ConstructionLowering.Runtime();
            var supplied = passed.ToList();
            if(marker is not null)
            {
                supplied.Insert(0, OverloadNames.MarkerArgument(marker));
            }

            supplied.Insert(0, UntrackedCall(constructor)!);
            writer.WriteLine($"{modifiers}{name}({string.Join(", ", parts)}) : this({string.Join(", ", supplied)})");
            using(writer.Block())
            {
            }

            writer.WriteBlankLine();
            parts.Insert(0, $"{runtime}.Call {construction}");
            modifiers = "internal ";
        }

        var guarded = ChainGuards.Guards(constructor);
        var handed = new[] { construction, marker is null ? null : OverloadNames.MarkerArgument(marker) }.OfType<string>()
            .Concat(hidden.Select(part => part[(part.LastIndexOf(' ') + 1)..])).Concat(passed).ToList();
        var own = parts.Count - 1;
        var (creating, created) = (string.Join(", ", parts), handed.ToList());
        foreach(var (added, value, accessibility) in ChainGuards.Overloads(constructor))
        {
            writer.WriteLine($"{modifiers}{name}({string.Join(", ", parts)}) : this({string.Join(", ", handed.Append(value))})");
            using(writer.Block())
            {
            }

            writer.WriteBlankLine();
            if(constructor.ParametersList is [.., { IsFlattened: true }])
            {
                parts[own] = ParameterEmitter.Emit(constructor.ParametersList, diagnostics, method: constructor, collects: false);
            }

            parts.Add($"{ChainGuards.Type} {added}");
            handed.Add(added);
            modifiers = accessibility;
        }

        writer.Write($"{modifiers}{name}({string.Join(", ", parts)})");

        var hosted = new List<StatementHost.Hosted>();
        List<ChainOperands.Captured> captured = [];
        List<ChainOperands.Owed>? heldAtBody = null;

        if(!loweredToCall && constructor.ChainKind != ConstructorChainKind.None)
        {
            var target = constructor.ChainKind == ConstructorChainKind.This ? "this" : "base";
            writer.Append($" : {target}(");
            var targetType = constructor.ChainKind == ConstructorChainKind.This ? concrete : concrete?.BaseType;
            var targetDeclaration = targetType is null ? null : ProgramModel.Construction.Defaultability.DeclarationOf(targetType);
            var forwarded = targetDeclaration is null ? [] : DefaultWitnesses.ConstructionArguments(targetDeclaration, targetType!, forBase: constructor.ChainKind == ConstructorChainKind.Base);
            var throughBase = TypeSubstitution.ForReceiver(constructor.ChainKind == ConstructorChainKind.Base ? targetType as ConstructedType : null);
            forwarded?.AddRange(constructor.ChainedConstructor is { } reached
                ? ContextKeyWitnesses.Arguments(reached, ContextBinding.TypesOf(reached, key => throughBase.Apply(key, interner: null)))
                : []);
            forwarded?.InsertRange(0, constructor.ChainKind == ConstructorChainKind.This
                ? SlotRoutes.HiddenNames(routed)
                : BodyEmitter.BaseSlotValues(targetType, diagnostics));

            if(OverloadNames.Marker(constructor.ChainedConstructor) is { } chainedMarker)
            {
                forwarded ??= [];
                forwarded.Insert(0, OverloadNames.MarkerArgument(chainedMarker));
            }

            if(chainConstruction is not null)
            {
                forwarded ??= [];
                forwarded.Insert(0, $"{construction}.Chain()");
            }

            var chain = constructor.ChainedConstructor;
            ShiftedPackElements.Refuse(ChainCalls.Of(constructor), diagnostics);
            var inline = UnitHoisting.PlanInlineArguments(constructor.ChainArgumentsList, chain?.ParametersList, chain);
            var hostedArguments = inline is null ? constructor.ChainArgumentsList
                : constructor.ChainArgumentsList.Where(argument => !inline.DelayedClones.Contains(argument))
                    .Concat(inline.Spills.Select(step => step.Expression));
            using var substitutions = new UnitHoisting.Hoisting([], []);
            captured = ChainOperands.Of(constructor).FindAll(operand => inline?.DelayedClones.Contains(operand.Argument) != true);
            var arguments = hostedArguments.Distinct<Expression>(ReferenceEqualityComparer.Instance).ToList();
            captured = [.. arguments.SelectMany(argument => ChainOperands.Receivers(argument, constructor)).Concat(captured).OrderBy(operand => operand.Index)];
            var held = ChainLifetimes.Of(EmissionFlow.Graphs, constructor);
            var leavingAt = ChainGuards.LeavingArgument(constructor);
            (Expression Value, string Text, bool Entered)? leaving = null;
            var clauseFlags = new Dictionary<Parameter, string>(ReferenceEqualityComparer.Instance);
            foreach(var argument in arguments)
            {
                var operand = captured.Find(kept => kept.Flag is null && ReferenceEquals(kept.Argument, argument));
                var leaves = captured.FindAll(kept => kept.Flag is not null && ReferenceEquals(kept.Argument, argument));
                var ending = ChainOperands.EndedBy(argument, constructor, captured);
                var value = operand?.Value ?? argument;
                var owing = ChainOperands.OwedBy(argument, value, constructor, held, clauseFlags);
                var abandons = guarded && ChainOperands.MayAbandon(argument, constructor);
                var hosts = ending.Count > 0 || owing?.Hosts == true || leaves.Count > 0 || abandons || StatementHost.NeedsStatements(value, inlineClones: true, constructor)
                    || RegistersStamps(argument, constructor);
                var leavesHere = ReferenceEquals(argument, leavingAt);
                if(!hosts && operand is null && owing is null && !leavesHere)
                {
                    continue;
                }

                var call = new CSharpWriter();
                if(!hosts && owing is not null)
                {
                    StatementHost.EmitTelling(value, owing, constructor, call, diagnostics);
                }
                else if(!hosts)
                {
                    BodyEmitter.WithInlineArgumentClones(() => BodyEmitter.EmitExpression(value, call, diagnostics));
                }
                else if(StatementHost.Emit(value, $"__ChainArgument{argument.Node.Span.Start}", value.Type,
                    constructor.ParametersList, call, diagnostics, constructor: constructor, ending: ending, owing: owing, leaves: leaves, guarded: abandons,
                    hidden: owing?.Parameters.Any(owed => owed.Construction is not null) == true ? [$"{ConstructionLowering.Runtime()}.Call {construction}", .. hidden] : hidden) is { } host)
                {
                    hosted.Add(host);
                }

                var text = operand is null ? call.ToString() : ChainOperands.Capturing(operand, call.ToString());
                substitutions.Bind(value, text, entered: !hosts && owing?.Location is not null);
                if(leavesHere)
                {
                    leaving = (value, text, !hosts && owing?.Location is not null);
                }
            }

            foreach(var (parameter, flag) in clauseFlags)
            {
                LifetimeLowering.Carry(parameter, flag);
            }

            using var trackedArguments = ConstructionLowering.EnterChainArguments(constructor, chainConstruction is null ? null : construction);
            heldAtBody = [.. ChainOperands.OwedAtCall(constructor, held?.AtBody, clauseFlags)];
            if(leaving is var (left, evaluated, entered))
            {
                substitutions.Bind(left, $"{ChainGuards.Type}.Left<{TypeNameEmitter.Emit(left.Type)}>({evaluated}, {ChainOperands.EndsAtCall(constructor, captured, held?.AtBody, clauseFlags)})", entered: entered);
            }

            var ends = ChainGuards.Guards(chain) ? ChainOperands.EndsAtCall(constructor, captured, held?.AtBody, clauseFlags) : null;
            var passes = BodyEmitter.HasArguments(constructor.ChainArgumentsList, chain?.ParametersList)
                || (ends is not null && chain!.ParametersList is [.., { IsFlattened: true }]);
            if(ends is not null && chainConstruction is null && UntrackedCall(chain!) is { } untracked)
            {
                forwarded ??= [];
                forwarded.Insert(0, untracked);
            }

            writer.Append(forwarded is not { Count: > 0 } ? "" : string.Join(", ", forwarded) + (passes ? ", " : ""));
            BodyEmitter.WithInlineArgumentClones(() => BodyEmitter.EmitArguments(constructor.ChainArgumentsList,
                chain?.ParametersList, constructor.ChainParameterTypes, writer, diagnostics, chain, chainConstruction, inline, packs: ends is not null, initializes: true));
            writer.Append(ends is null ? ")"
                : (passes ? ", " : "") + ChainGuards.Entering(ends, chain!, constructor.ChainKind == ConstructorChainKind.Base ? targetType : null) + ")");
        }

        if(!loweredToCall && constructor.ChainKind == ConstructorChainKind.None && !constructor.Modifiers.IsStatic
            && concrete?.BaseType is { } baseType)
        {
            var ends = ImplicitChains.Of(concrete) is Constructor implied && ChainGuards.Guards(implied)
                ? ChainOperands.EndsAtCall(constructor, [], held: null, []) : null;
            EmitImplicitChain(concrete, baseType, writer, diagnostics, ends);
        }

        writer.AppendLine();

        var deferInstanceInitializers = nameOverride is null && StructFieldInitializers.Deferred(concrete);
        using(writer.Block())
        {
            if(ChainGuards.Leaves(constructor))
            {
                writer.WriteLine($"{ChainGuards.Ends}.Arrived();");
            }

            ChainOperands.EmitAbandoned([], [], writer, () => ChainOperands.EmitScoped(captured.FindAll(operand => operand.IsScoped), writer, emitConstructor), guarded);
        }

        void emitConstructor()
        {
            ChainOperands.EmitEnds(captured.FindAll(operand => operand is { Lent: true, IsScoped: false }), [], writer);
            if(trackedReceiver)
            {
                var initial = chainConstruction is not null ? $"{chainConstruction}.ReturnConstructed"
                    : (!loweredToCall && concrete!.BaseType is not null) || constructor.ChainKind == ConstructorChainKind.This ? "true"
                    : $"{ConstructionLowering.Runtime()}.State.NewValue()";
                BodyEmitter.EmitConstructionReceiver(concrete!, construction!, initial,
                    initializeFields: constructor.ChainKind != ConstructorChainKind.This && !deferInstanceInitializers,
                    writer, emitBody);
            }
            else
            {
                emitBody(null);
            }
        }

        void emitBody(string? state)
        {
            if(concrete is not null && !constructor.Modifiers.IsStatic && constructor.ChainKind != ConstructorChainKind.This)
            {
                var owed = ChainGuards.DefersThrowing(concrete, deferInstanceInitializers)
                    ? heldAtBody ?? [.. ChainOperands.OwedAtEntry(constructor)] : [];
                ChainOperands.EmitAbandoned([], owed, writer, () =>
                {
                    if(deferInstanceInitializers)
                    {
                        StructFieldInitializers.Emit(concrete, state, writer, diagnostics);
                    }

                    ValueRouteEmitter.EmitAssignments(concrete, writer);
                    DefaultWitnesses.EmitAssignments(concrete, writer);
                    DefaultWitnesses.EmitInitializers(concrete, writer, diagnostics);
                });
            }

            var receivers = loweredToCall ? ChainOperands.DeclareReceivers(constructor, writer) : [];
            ChainOperands.EmitScoped(receivers, writer, () =>
            {
                if(loweredToCall)
                {
                    StructInitEmitter.EmitChainCall(
                        constructor, (StructType)declaringType, structInitNames!, writer, diagnostics, construction, receivers);
                }

                if(constructor.Body is not null)
                {
                    BodyEmitter.EmitConstructorBody(constructor, declaringType, writer, diagnostics, construction);
                }
            });
        }

        StatementHost.EmitMethods(hosted, writer, diagnostics);
        if(nameOverride is null && ChainGuards.Factory(constructor) is not null)
        {
            ChainGuards.EmitFactory(constructor, creating, created, writer);
        }
    }

    /// <summary>
    /// The clause an omitted chain stands for, written only where C#'s own implicit <c>base()</c>
    /// would pass too little: the base's witnesses, and the empty tuple that a value-pack parameter
    /// closed to no elements still receives, C# having no convention that packs nothing into it.
    /// </summary>
    internal static void EmitImplicitChain(ConcreteType derived, MistType baseType, CSharpWriter writer, DiagnosticBag diagnostics, string? ends = null)
    {
        var reached = ImplicitChains.Of(derived) as Constructor;
        var closing = TypeSubstitution.ForReceiver(baseType as ConstructedType);
        var forwarded = ProgramModel.Construction.Defaultability.DeclarationOf(baseType) is { } baseDeclaration
            ? DefaultWitnesses.ConstructionArguments(baseDeclaration, baseType, forBase: true) ?? []
            : [];
        forwarded.AddRange(reached is null
            ? []
            : ContextKeyWitnesses.Arguments(reached, ContextBinding.TypesOf(reached, key => closing.Apply(key, interner: null))));
        var packs = reached?.ParametersList is [{ IsFlattened: true, Type: var pack }] && (ends is not null || pack is TupleType or NamedTupleType);
        forwarded.InsertRange(0, BodyEmitter.BaseSlotValues(baseType, diagnostics));
        if(ends is not null && UntrackedCall(reached!) is { } untracked)
        {
            forwarded.Insert(0, untracked);
        }

        if(forwarded.Count == 0 && !packs && ends is null)
        {
            return;
        }

        writer.Append($" : base({string.Join(", ", forwarded)}");

        if(packs)
        {
            writer.Append(forwarded.Count > 0 ? ", " : "");
            BodyEmitter.EmitArguments([], reached!.ParametersList,
                reached.ParametersList.ConvertAll(parameter => closing.Apply(parameter.Type, interner: null)), writer, diagnostics, reached, packs: ends is not null);
        }

        writer.Append(ends is null ? ")" : (packs || forwarded.Count > 0 ? ", " : "") + ChainGuards.Entering(ends, reached!, baseType) + ")");
    }

    private static string? UntrackedCall(Constructor constructor)
    {
        return !ConstructionLowering.TracksConstructor(constructor) ? null
            : ConstructionLowering.TracksStructFields((ConcreteType)constructor.DeclaringType!) || ConstructionLowering.TracksConstructorChain(constructor)
                ? $"{ConstructionLowering.Runtime()}.Call.Create()" : $"default({ConstructionLowering.Runtime()}.Call)";
    }

    private static string ResolveModifiers(Constructor constructor, MemberType declaringType)
    {

        if(constructor.Modifiers.IsStatic)
        {
            return "static ";
        }


        var accessibility = declaringType is StructType && constructor.ParametersList.Count == 0
            ? Accessibility.Public
            : MemberAccessibility.Of(constructor.Modifiers.Accessibility, declaringType, constructor)
            ;


        return MemberAccessibility.Spell(accessibility, declaringType, constructor);
    }

    /// <summary>
    /// Hosting moves an argument out of the constructor, so it is asked for only where the hosted method can still
    /// read everything the argument reads and hand its value back.
    /// </summary>
    private static bool RegistersStamps(Expression argument, Constructor constructor)
    {
        var position = constructor.ChainArgumentsList.FindIndex(candidate => ReferenceEquals(candidate, argument));
        var lent = position >= 0 && constructor.ChainedConstructor?.ParametersList.ElementAtOrDefault(position)?.Modifier.IsRef == true;
        return !lent && !RefStructs.Is(argument.Type) && !BodyEmitter.ReadsHiddenValues(argument)
            && BodyEmitter.StampRegistrations(argument).Count > 0;
    }
}