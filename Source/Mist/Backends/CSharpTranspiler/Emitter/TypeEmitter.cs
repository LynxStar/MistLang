using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class TypeEmitter
{
    /// <summary>
    /// Writes no using directives or namespace: those belong to the file, and
    /// <see cref="CSharpEmitterV2"/> writes them once per compilation unit.
    /// </summary>
    internal static void EmitTypeBody(
        MemberType type,
        ConstraintClosureMap closures,
        VariadicUseRegistry uses,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        ILookup<MistType, IReadOnlyList<int>>? nestedWidths = null)
    {
        if(type is TupleNewtype tupleNewtype)
        {
            TupleNewtypeEmitter.Emit(tupleNewtype, writer, diagnostics);
            if(tupleNewtype.DeclaringType is null)
            {
                AccessorHolder.WritePending(home: null, writer);
            }

            return;
        }

        using var emission = EmissionDiagnostics.Enter(diagnostics, type.DeclarationNode);
        var closedConstraints = ClosingWitnesses.NeedsConstructionFactory(type) ? [] : closures.For(type);

        var current = UnionSpecialization.Current();
        var instance = ReferenceEquals(current?.Definition, type) ? current : null;
        var placement = instance is null ? null : NestedUnionPlacement.For(instance);
        var isTopLevel = type.DeclaringType is null && placement is null;
        if(isTopLevel)
        {
            AccessorHolder.Forget();
        }

        var typeKeyword = type switch
        {
            AbstractType => "interface",
            StructType => "struct",
            ClassType => UnionSpecialization.IsSharedBase(type) ? "abstract class" : "class",
            _ => throw new InvalidOperationException($"ICE: unexpected MemberType kind '{type.GetType().Name}' in TypeEmitter"),
        };
        var access = CarrierVisibility.Restrict(type.Modifiers.Accessibility, instance);
        var accessibility = CarrierVisibility.Spell(access, UnionSpecialization.GrantsAssemblyAccess((IMistType?)instance ?? type), placement?.Owner ?? type.DeclaringType, (IMistType?)instance ?? type,
            isAssemblyOnly: UnionSpecialization.IsAssemblyOnly((IMistType?)instance ?? type));
        var sealedModifier = type is ClassType && type.Modifiers.IsSealed ? "sealed " : "";
        var readonlyModifier = type.IsReadonly && type is StructType ? "readonly " : "";

        // C# fixes this pair's order, and a dropped `ref` is invisible downstream: the type still
        // compiles, runs and prints the same, it just stops being stack-only.
        var refModifier = type is StructType { IsRef: true } ? "ref " : "";
        var typeName = EmitTypeName(type);

        // Every struct, not only the ones with a base: flattening is also what remaps a struct's
        // own protected members, which C# rejects outright.
        FlattenedStruct? flattened = null;
        if(type is StructType structType)
        {
            StructFlattener.ReportIntrinsicBase(structType, diagnostics);
            flattened = new StructFlattener(diagnostics).Flatten(structType);
        }

        using var packed = PackedEmitter.Enter(type, flattened);

        // Mist has no object base and no `override`, so a type declaring == has no Equals or
        // GetHashCode it could keep in step, and C#'s demand for them is the target's rather than the
        // program's. Suppressed instead of synthesized.
        var declaresEquality = type is ConcreteType { OperatorsList: var declared }
            && declared.Exists(op => op.Kind is OperatorKind.EqualEqual or OperatorKind.NotEqual);

        if(declaresEquality)
        {
            writer.WriteLine("#pragma warning disable CS0660, CS0661");
        }

        if(type is StructType)
        {
            // A request, not an offset guarantee: see FlattenedStruct.Fields. Named through TypeNames
            // because importing InteropServices would add a using to every emitted file.
            writer.WriteLine(
                $"[{TypeNames.Attribute("System.Runtime.InteropServices.StructLayout")}({TypeNames.Of("System.Runtime.InteropServices.LayoutKind")}.Sequential)]");
        }

        if(ClosingWitnesses.Mark(type, current) is { } mark)
        {
            writer.WriteLine(mark);
        }

        AttributeEmitter.EmitLines(type.DeclaredAttributesList, writer, diagnostics, targets: EnumAttributes.Targets(type));

        SlotLift.ReportUnboundedParameterized(type, diagnostics);

        var reimplemented = type is ClassType implementingClass ? InheritedDefaultConformances.ReimplementedBy(implementingClass).ToList() : [];
        writer.WriteLine(
            $"{accessibility}{sealedModifier}{readonlyModifier}{refModifier}{typeKeyword} {typeName}{TypeBaseList.Emit(type, typeName, closedConstraints, reimplemented)}"
            + ConfinedParts.Constraints(UnionSpecialization.OpenedIn(instance), ConstraintEmitter.Types(type.TypeParametersList).Select(TypeNameEmitter.Closed)));
        ConstraintEmitter.Emit(Parameters(type), writer, inheriting: type as AbstractType);
        using var holding = type is ConcreteType holder
            ? FieldReceiver.Holding(holder, typeName, flattened?.Fields.Select(field => field.Field) ?? holder.FieldsList)
            : null;
        using var relocatedReach = instance is not null && placement is not null && type is ConcreteType relocated
            ? UnsafeReach.Enter(relocated, instance, placement.Owner, diagnostics)
            : UnsafeReach.EnterApart(type, diagnostics);
        using var absorbing = UnsafeReach.Absorbing(type, diagnostics);
        using var relaying = HiddenSlotRelays.Enter();
        using var initializing = ChainGuards.Initializing(type as ConcreteType);
        using(writer.Block())
        {
            var bodyStart = writer.Length;
            var concrete = type as ConcreteType;
            var anyEmitted = false;
            PackedEmitter.EmitStorage(typeName, writer);
            if(type is StructType && !PackedStorage.IsPacked(type))
            {
                PackedCodecEmitter.EmitOwn((IMistType?)instance ?? type, writer);
            }

            var inStruct = type is StructType;
            var readonlyMembers = ReadonlyEmission.For(type);
            var inheritedSlots = InheritedSlots.Of(type, diagnostics);
            using var inheritedReach = SlotReach.OfInherited(inheritedSlots);
            var nativeStaticConstructor = flattened is not null && !StaticHolders.Keeps(type)
                && StaticHolders.HasAbsorbedConstructor(flattened.Ancestors);

            if(concrete is not null && !HeldFactories.Keeps(concrete))
            {
                DefaultWitnesses.EmitStorage(concrete, writer);
                anyEmitted = DefaultWitnesses.HasStorage(concrete);
            }

            var deferInstanceInitializers = StructFieldInitializers.Deferred(concrete);
            if(flattened is not null)
            {
                if(!StaticHolders.Keeps(type))
                {
                    StaticHolderEmitter.EmitNativeStructStorage((StructType)type, flattened, nativeStaticConstructor, inheritedSlots,
                        readonlyMembers, type.IsReadonly, writer, diagnostics, ref anyEmitted, deferInstanceInitializers);
                }
                else
                {
                    foreach(var field in flattened.Fields.Where(field => !StaticHolders.IsHeld(field.Field, type)))
                    {
                        using var statics = field.Field.Modifiers.IsStatic ? SlotReach.OfInheritedStatics(inheritedSlots) : null;
                        FieldEmitter.Emit(field, (StructType)type, type.IsReadonly, writer, diagnostics,
                            deferInitializer: deferInstanceInitializers && !field.Field.Modifiers.IsStatic);
                        anyEmitted = true;
                    }
                }
            }
            else if(type is ClassType classOwner)
            {
                ClassStorageEmitter.Emit(classOwner, writer, diagnostics, ref anyEmitted);
            }

            var explicitDispatchers = new HashSet<(Method Slot, string Signature)>();
            anyEmitted |= ValueRouteEmitter.EmitMembers(type, inheritedSlots, explicitDispatchers, writer, diagnostics, uses);

            if(concrete is not null)
            {
                using var statics = SlotReach.OfInheritedStatics(inheritedSlots);
                StaticHolderEmitter.Emit(concrete, flattened, type.IsReadonly, writer, diagnostics, ref anyEmitted);
            }

            var projectedParameters = IsSpecializing(type)
                ? type.TypeParametersList.Where(parameter => TypeNameEmitter.Closed(parameter) is LiftedType)
                : Parameters(type);

            foreach(var parameter in projectedParameters)
            {
                if(!SlotRoutes.IsValueRouted(parameter) && DependentCarrierNames.ValueProperty(parameter) is { } projection)
                {
                    writer.WriteLine(projection);
                    anyEmitted = true;
                }
            }

            SlotBaseEmitter.EmitAnswers(type, writer, diagnostics, ref anyEmitted);
            UnknownPlaceRelays.EmitAnswers(type, writer, ref anyEmitted);
            AbstractFactoryEmitter.Emit(type, writer, ref anyEmitted);
            AbstractDefaultEmitter.Emit(type, writer, ref anyEmitted);

            // Named before any constructor is emitted, because a constructor's chain call has to
            // name an initializer that is only emitted further down.
            var initNames = flattened is not null
                ? StructInitEmitter.BuildNames(flattened)
                : null;

            if(IntrinsicCloneEmitter.Wraps(type))
            {
                SeparateMember(writer, ref anyEmitted);
                IntrinsicCloneEmitter.EmitWrapper(concrete!, writer);
            }

            foreach(var constructor in concrete?.ConstructorsList.Where(constructor => !StaticHolders.IsHeld(constructor)
                && (!nativeStaticConstructor || !constructor.Modifiers.IsStatic)) ?? [])
            {
                SeparateMember(writer, ref anyEmitted);
                ConstructorEmitter.Emit(constructor, type, writer, diagnostics, initNames);
            }

            if(concrete is not null && ValueRouteEmitter.NeedsConstructor(concrete))
            {
                SeparateMember(writer, ref anyEmitted);
                ValueRouteEmitter.EmitConstructor(concrete, writer, diagnostics);
            }

            var absorbed = flattened is null ? null : AbsorbedStorage.Enter((StructType)type, flattened);
            if(flattened is not null)
            {
                using(absorbed)
                {
                    foreach(var ancestor in flattened.Ancestors)
                    {
                        StructInitEmitter.EmitFor(ancestor, initNames!, writer, diagnostics, ref anyEmitted, (StructType)type);
                    }

                    absorbed!.EmitAccessors(writer);
                }

                EmitAncestorFactory((StructType)type, flattened, writer, ref anyEmitted);
                StaticEnumFields.Emit((StructType)type, writer);
            }

            foreach(var ancestor in flattened?.Ancestors ?? [])
            {
                SeparateMember(writer, ref anyEmitted);
                StructConversionEmitter.Emit((StructType)type, ancestor, writer, diagnostics);
            }

            var properties = flattened?.Properties ?? (IReadOnlyList<Property>)type.PropertiesList;

            foreach(var property in properties.Where(property => !StaticHolders.IsHeld(property, type)
                && (type is not ClassType || !ClassStorageEmitter.HasStaticInitializer(property))
                && (flattened is null || StaticHolders.Keeps(type) || !StaticHolderEmitter.HasNativeStorage(property))))
            {
                using var inherited = Substituting(flattened?.PropertyPaths.GetValueOrDefault(property));
                using var statics = property.Modifiers.IsStatic ? SlotReach.OfInheritedStatics(inheritedSlots) : null;
                using var copied = property.Modifiers.IsStatic ? BodyEmitter.CopyingStatics(type, property.DeclaringType) : null;
                using var reached = UnsafeReach.Within(property.DeclaringType, UnsafeReach.Bodies(property.Getter, property.Setter).Append(StaticDefaults.Initializer(property)));
                SeparateMember(writer, ref anyEmitted);
                if(ClosingProperties.IsKeyed(property))
                {
                    ClosingProperties.EmitDeclaration(property, writer);
                    continue;
                }

                using var storing = absorbed?.Resume(property);
                PropertyEmitter.Emit(
                    property, readonlyMembers.OnProperty(property), readonlyMembers.OnGetterOf(property),
                    writer, diagnostics, type is AbstractType abstractType && InterfaceHiding.Hides(property, abstractType),
                    deferInitializer: deferInstanceInitializers && !property.Modifiers.IsStatic, self: type as StructType);
            }

            absorbed?.EmitAccessors(writer);
            SpreadProjectionEmitter.Emit(type, flattened, writer, ref anyEmitted);

            foreach(var (indexer, path) in flattened is null ? [] : AbsorbedIndexers.Of((StructType)type, flattened))
            {
                using var inherited = Substituting(path);
                using var reached = UnsafeReach.Within(indexer.DeclaringType, UnsafeReach.Bodies(indexer.Getter, indexer.Setter));
                SeparateMember(writer, ref anyEmitted);
                IndexerEmitter.Emit(
                    indexer, readonlyMembers.OnIndexer(indexer), readonlyMembers.OnGetterOf(indexer),
                    writer, diagnostics, absorbing: (StructType)type);
            }

            if(flattened is not null)
            {
                AbsorbedIndexers.EmitContestedAnswers((StructType)type, flattened, writer, diagnostics, ref anyEmitted);
            }

            foreach(var indexer in type.IndexersList)
            {
                SeparateMember(writer, ref anyEmitted);
                IndexerEmitter.Emit(
                    indexer, readonlyMembers.OnIndexer(indexer), readonlyMembers.OnGetterOf(indexer),
                    writer, diagnostics);
            }

            var methods = flattened?.Methods ?? (IReadOnlyList<Method>)type.MethodsList;

            foreach(var method in methods)
            {
                using var inherited = Substituting(flattened?.MethodPaths.GetValueOrDefault(method));
                using var writing = ReferenceEquals(method.DeclaringType, type) ? null : DependentCarrierNames.WritingInto(type);
                using var reached = UnsafeReach.Within(method.DeclaringType, method.Body);
                if(method.EnclosingConditions.Count > 0 && UnionSpecialization.Current() is { } receiver
                    && !OverloadResolution.AdmitsConstraintOverload(method, TypeSubstitution.ForReceiver(receiver), new()))
                {
                    continue;
                }

                if(UnionSpecialization.IsUnused(method) && UnionSpecialization.Current() is not null)
                {
                    continue;
                }

                if(UnionSpecialization.Specializes(method))
                {
                    foreach(var arguments in UnionSpecialization.CopiesIn(type, method))
                    {
                        using var specializing = Specializing(method, arguments);
                        SeparateMember(writer, ref anyEmitted);
                        EmitMethod(method, type, readonlyMembers.OnMethod(method), writer, diagnostics);
                    }

                    continue;
                }

                // A method declaring its OWN pack is emitted once per width it was called at, for
                // the same reason its declaring type is: C# has no pack to write it once with. The
                // widths come from the call sites, since neither the declaration nor an inferred
                // call names one.
                foreach(var monomorph in MonomorphSet.MethodSpecializations(method, uses))
                {
                    using(monomorph.Enter())
                    {
                        SeparateMember(writer, ref anyEmitted);
                        EmitMethod(method, type, readonlyMembers.OnMethod(method), writer, diagnostics);
                    }
                }

                if(Monomorph.PacksIn(method.TypeParametersList).Count > 0)
                {
                    continue;
                }

                SeparateMember(writer, ref anyEmitted);
                EmitMethod(method, type, readonlyMembers.OnMethod(method), writer, diagnostics);
            }

            foreach(var castOperator in concrete?.CastOperatorsList.Where(castOperator => castOperator.IsWritten) ?? [])
            {
                SeparateMember(writer, ref anyEmitted);
                CastOperatorEmitter.Emit(castOperator, writer, diagnostics);
                CoincidingConversions.Emit(castOperator, writer);
                ViewConversions.Emit(castOperator, writer);
            }

            foreach(var op in concrete?.OperatorsList ?? [])
            {
                if(UnionSpecialization.Specializes(op))
                {
                    foreach(var arguments in UnionSpecialization.InstancesOf(op))
                    {
                        using var specializing = Specializing(op, arguments);
                        SeparateMember(writer, ref anyEmitted);
                        CarriedOperator.Emit(op, writer, diagnostics);
                    }
                }
                else
                {
                    SeparateMember(writer, ref anyEmitted);
                    OperatorEmitter.Emit(op, writer, diagnostics);
                }
            }

            if(concrete is not null)
            {
                AbsorbedOperators.EmitAnswers(concrete, writer, diagnostics, ref anyEmitted);
            }

            if(concrete is not null && DefaultSynthesis.IsDefaultable(type))
            {
                DefaultEmitter.Emit(concrete, writer, diagnostics, ref anyEmitted);
            }
            else if(concrete is not null && !DefaultSynthesis.NeedsSentinel(concrete) && DefaultWitnesses.FactoryParameters(concrete).Count > 0)
            {
                DefaultEmitter.EmitImplicitConstruction(concrete, writer, diagnostics, ref anyEmitted);
            }

            if(concrete is not null)
            {
                GenericCloneEmitter.EmitUnchangeability(concrete, writer, ref anyEmitted);
                DropEmitter.ReportUnshared(concrete, diagnostics);
            }

            if(concrete is not null && HeldFactories.Keeps(concrete) && DefaultWitnesses.HasStorage(concrete))
            {
                SeparateMember(writer, ref anyEmitted);
                HeldFactories.EmitStorage(DefaultWitnesses.StoredFactories(concrete), writer);
            }

            if(concrete is StructType structure && CloneDemand.Constructs(structure))
            {
                SeparateMember(writer, ref anyEmitted);
                StructCopyEmitter.Emit(structure, writer, diagnostics);
            }

            if(concrete is { DerivedClone: not null } && DerivedCloneEmitter.IsEmitted(concrete))
            {
                SeparateMember(writer, ref anyEmitted);
                DerivedCloneEmitter.Emit(concrete, writer, diagnostics);
            }

            if(type is ClassType classType && CloneDemand.Clones is not null && CloneDemand.CopiesSlotsOf(classType) && DerivedCloneEmitter.CopyableSpecialization(classType))
            {
                SeparateMember(writer, ref anyEmitted);
                DerivedCloneEmitter.EmitSlotCopier(classType, writer);
            }

            if(concrete is not null && DropInsertion.SynthesizesDrop(concrete))
            {
                DropEmitter.Emit(concrete, writer, ref anyEmitted);
            }

            if(type is ClassType resource && DropInsertion.WithDisposalMember(resource) is { } dispose)
            {
                SeparateMember(writer, ref anyEmitted);
                writer.WriteLine(dispose);
            }

            if(DropInsertion.DispatchesStoredDrop(type))
            {
                SeparateMember(writer, ref anyEmitted);
                writer.WriteLine($"void {StoredLists.RuntimeType()}.IEnds.End() => {DropInsertion.ScopeExitChain(ReceiverSpelling.This, type)};");
            }

            if(DropInsertion.EmitsReturnStep(type))
            {
                SeparateMember(writer, ref anyEmitted);
                DropEmitter.EmitReturnStep(type, writer);
            }

            if(ConstructionLowering.NeedsTrackedRelease && concrete is StructType && ConstructionLowering.Tracks(concrete))
            {
                SeparateMember(writer, ref anyEmitted);
                ConstructionLowering.EmitTrackedRelease(concrete, writer);
            }

            var restated = concrete is null ? [] : DefaultMemberDuplication.For(concrete, methods).FindAll(entry => !entry.NeedsAsyncStorage);
            restated.AddRange(concrete is ClassType reimplementing ? DefaultMemberDuplication.Reimplemented(reimplementing, reimplemented) : []);
            if(concrete is StructType lent)
            {
                restated.AddRange(CellDefaults.For(lent));
            }

            foreach(var inherited in restated)
            {
                if(inherited.Method.EnclosingConditions.Count > 0
                    && !OverloadResolution.AdmitsConstraintOverload(inherited.Method, TypeSubstitution.ForReceiver(TypeNameEmitter.Closed(inherited.Closing) as ConstructedType), new()))
                {
                    continue;
                }

                using var through = TypeNameEmitter.Substituting(DefaultMemberDuplication.Closing(concrete!, inherited));
                using var written = DependentCarrierNames.WritingInto(type);
                using var qualified = inherited.Explicit || inherited.SelfName is not null ? null : QualifiedCall.Restating(concrete!, inherited.Method, inherited.Path);
                using var answering = SlotReach.OfRestated(inherited.Method, inherited.Path, diagnostics);
                using var restating = DefaultMemberDuplication.Writing(concrete!, inherited);
                if(inherited is { OnCell: true, GeneratedName: { } lending })
                {
                    SeparateMember(writer, ref anyEmitted);
                    EmitSlot(inherited.Method, writer, diagnostics, "private static ", lending, type, cell: RespelledGroups.OpenOwner(type));
                    continue;
                }

                if(inherited.SelfName is not null)
                {
                    SeparateMember(writer, ref anyEmitted);
                    EmitSelfRunDefault(inherited, concrete!, explicitDispatchers, writer, diagnostics);
                    ConfinedDefaultRelays.Emit(concrete!, inherited, writer, diagnostics);
                    continue;
                }

                foreach(var width in RestatedWidths(inherited.Method, uses, type))
                {
                    using var specialized = width?.Enter();
                    if(inherited.Unreached)
                    {
                        SeparateMember(writer, ref anyEmitted);
                        EmitUnreached(inherited.Method, inherited.Closing, concrete!, writer, diagnostics);
                        continue;
                    }

                    foreach(var arguments in UnionSpecialization.RestatedCopies(inherited.Method, inherited.Explicit ? inherited.Method.DeclaringType! : type))
                    {
                        using var copy = Copying(inherited.Method, answer: null, arguments);
                        if(inherited.Explicit && explicitDispatchers.Count > 0
                            && explicitDispatchers.Contains((inherited.Method, ClosingSignature(inherited.Method, inherited.Closing, concrete!, diagnostics))))
                        {
                            continue;
                        }

                        SeparateMember(writer, ref anyEmitted);
                        if(inherited.Forwarded)
                        {
                            EmitForwardedDefault(inherited.Method, inherited.Closing, concrete!, writer, diagnostics);
                        }
                        else if(inherited.RoutedClosing)
                        {
                            EmitClosingRestatedDefault(inherited.Method, inherited.Closing, concrete!, explicitDispatchers, writer, diagnostics);
                        }
                        else
                        {
                            var forwarded = inherited is { AnswersClosing: true, GeneratedName: { } generated } ? UnionSpecialization.Copied(generated, arguments)
                                : inherited is { Explicit: false, GeneratedName: null } && MemberAccessibility.Widest(inherited.Method, type) != Accessibility.Public
                                    ? AbstractDispatch.RestatedName(inherited.Method) ?? OverloadNames.Spelled(inherited.Method) : null;
                            if(forwarded is not null)
                            {
                                EmitClosingForwarder(inherited.Method, inherited.Closing, concrete!, forwarded, explicitDispatchers, writer, diagnostics);
                            }

                            EmitRestatedDefault(inherited.Method, writer, diagnostics, owner: type,
                                explicitClosing: inherited.Explicit ? inherited.Closing : null, generatedName: inherited.GeneratedName is { } own ? UnionSpecialization.Copied(own, arguments) : null);
                        }

                        ConfinedDefaultRelays.Emit(concrete!, inherited, writer, diagnostics);
                    }
                }
            }

            if(concrete is StructType { IsRef: true } confined)
            {
                EmitUnreachedDispatch(confined, uses, writer, diagnostics, ref anyEmitted);
            }

            if(concrete is not null)
            {
                ConformanceEmitter.Emit(concrete, writer, diagnostics, ref anyEmitted, uses);
                InheritedDefaultBridges.EmitRelays(concrete, writer, diagnostics, ref anyEmitted, uses);
                UnknownLocationRelays.Emit(concrete, writer, diagnostics, ref anyEmitted);
                if(concrete is ClassType conformer)
                {
                    UnknownClosingRelays.Emit(conformer, writer, diagnostics, ref anyEmitted);
                    UnknownAccessorRelays.Emit(conformer, writer, ref anyEmitted);
                    InheritedDefaultBridges.EmitInherited(conformer, reimplemented, writer, diagnostics, ref anyEmitted, uses);
                }

                AsyncSlotBridgeEmitter.Emit(concrete, writer, diagnostics, ref anyEmitted, uses);
                if(concrete is StructType structureWithSlots)
                {
                    AsyncSlotReceiver.EmitAnswers(structureWithSlots, writer, diagnostics, ref anyEmitted);
                }

                ConstraintSlotBridgeEmitter.Emit(concrete, writer, diagnostics, ref anyEmitted, explicitDispatchers, reimplemented, uses);
                SlotBridgeEmitter.Emit(concrete, writer, diagnostics, ref anyEmitted, explicitDispatchers, reimplemented, uses);
                PackSlotBridgeEmitter.Emit(concrete, writer, diagnostics, ref anyEmitted);
                DistinctAnswerEmitter.Emit(concrete, writer, diagnostics, ref anyEmitted, reimplemented);
                TupleNameBridgeEmitter.Emit(concrete, writer, diagnostics, ref anyEmitted);
                if(concrete is ClassType answering)
                {
                    ChosenAnswerEmitter.Emit(answering, bodyStart, writer, diagnostics, ref anyEmitted, explicitDispatchers, reimplemented, uses);
                }

                IteratorBoilerplateEmitter.Emit(
                    concrete, [.. methods, .. restated.Where(entry => !entry.Explicit && !entry.RoutedClosing && entry.GeneratedName is null).Select(entry => entry.Method)],
                    writer, ref anyEmitted);
            }

            foreach(var (witness, i) in closedConstraints.Select((witness, i) => (witness, i)))
            {
                // In a copy two demands can close to one C# signature, and one static member answers both interfaces.
                if(closedConstraints.Take(i).Any(earlier => (ConstraintClosureMap.SameFactory(earlier, witness)
                        || (UnionSpecialization.SpecializeAll && ConstructorConstraintInterfaces.Parameters(earlier.Factory) == ConstructorConstraintInterfaces.Parameters(witness.Factory)))
                    && ConstructorConstraintInterfaces.Member(earlier.Signature) == ConstructorConstraintInterfaces.Member(witness.Signature)))
                {
                    continue;
                }

                SeparateMember(writer, ref anyEmitted);
                EmitConstraintFactory(type, witness, writer);
            }

            EmitNestedTypes(type, closures, uses, writer, diagnostics, ref anyEmitted, nestedWidths);
            relocatedReach?.Emit(writer);
            UnsafeReach.EmitAbsorbed(writer);
            HiddenSlotRelays.Emit(writer);
            AccessorHolder.WritePending(type, writer);
        }

        if(declaresEquality)
        {
            writer.WriteLine("#pragma warning restore CS0660, CS0661");
        }

        if(isTopLevel)
        {
            AccessorHolder.WritePending(home: null, writer);
        }

        SlotBaseEmitter.EmitDeclaration(type, accessibility, writer, diagnostics);
        ValueRouteEmitter.EmitView(type, accessibility, writer);
    }

    public static IDisposable? Substituting(IReadOnlyList<ConstructedType>? path)
    {
        return path is { Count: > 0 }
            ? TypeNameEmitter.Substituting(TypeSubstitution.ForPath(receiver: null, path, interner: null))
            : null;
    }

    private static void EmitAncestorFactory(
        StructType type, FlattenedStruct flattened, CSharpWriter writer, ref bool anyEmitted)
    {
        var self = EmitTypeName(type);
        var members = StructAncestorFactory.Members(flattened);
        var confined = StructAncestorFactory.MemberTypes(flattened)
            .Select(member => !UnionSpecialization.Admits(member, Accessibility.Internal, type)).ToList();
        var defaults = DefaultWitnesses.Stored(type);
        var constructors = ConstructorWitnesses.Stored(type);
        var routed = SlotRoutes.Carried(type);
        var hidden = SlotRoutes.HiddenParameters(routed).Concat(defaults.Select(DefaultConstraintWitness.Parameter))
            .Concat(ConstructorWitnesses.Parameters(constructors)).ToList();
        var parameters = string.Join(", ", hidden.Append(StructAncestorFactory.Parameters(members)));
        var arguments = string.Join(", ", SlotRoutes.HiddenNames(routed).Concat(defaults.Select(DefaultConstraintWitness.Name))
            .Concat(ConstructorWitnesses.Names(constructors)).Append(StructAncestorFactory.Arguments(members, confined)));
        var name = StructAncestorFactory.Name(flattened);

        SeparateMember(writer, ref anyEmitted);
        writer.WriteLine($"private {CleanName(type)}({parameters})");
        using(writer.Block())
        {
            ValueRouteEmitter.EmitAssignments(type, writer);
            DefaultWitnesses.EmitAssignments(type, writer);
            for(var i = 0; i < members.Length; i++)
            {
                writer.WriteLine($"this.{IdentifierSpelling.Of(members[i].Name)} = p{i};");
            }
        }

        SeparateMember(writer, ref anyEmitted);
        writer.WriteLine($"internal static {self} {name}({string.Join(", ", hidden.Append(StructAncestorFactory.Parameters(members, confined)))})");
        using(writer.Block())
        {
            writer.WriteLine($"return new {self}({arguments});");
        }
    }

    private static void EmitConstraintFactory(
        MemberType type, ConstructorWitness witness, CSharpWriter writer)
    {
        var self = EmitTypeName(type);
        var parameters = ConstructorConstraintInterfaces.Parameters(witness.Factory);
        var arguments = ConstructorConstraintInterfaces.Arguments(witness);

        writer.WriteLine($"public static {self} {ConstructorConstraintInterfaces.Member(witness.Signature)}({parameters})");
        using(writer.Block())
        {
            writer.WriteLine($"return new {self}({arguments});");
        }
    }

    internal static void EmitRestatedDefault(
        Method method, CSharpWriter writer, DiagnosticBag diagnostics, MemberType? owner = null,
        IMistType? explicitClosing = null, string? generatedName = null, string? routedName = null)
    {
        if(method.Modifiers.IsAsync && AsyncStructReceiver.RequiresLocation(method, owner))
        {
            AsyncStructReceiver.RefuseDefault(method, method.DeclarationNode ?? method.Body!.Node, diagnostics);
            return;
        }

        var accessibility = explicitClosing is not null ? "" : MemberModifierEmitter.Spell(owner is ConcreteType ? MemberAccessibility.Widest(method, owner) : Accessibility.Public);
        if(generatedName is not null && GeneratedAccessibility(method) is { } access)
        {
            accessibility = MemberModifierEmitter.Spell(access);
        }

        var interfaceName = explicitClosing is null ? null : TypeNameEmitter.Emit(
            (owner is null ? null : SlotLift.Base(explicitClosing, owner)) ?? explicitClosing);
        var name = interfaceName is null
            ? AtWidths(method, generatedName ?? routedName ?? (owner is ConcreteType ? AbstractDispatch.RestatedName(method) : null))
            : $"{interfaceName}.{AtWidths(method, OverloadNames.Spelled(method))}";
        using var receiver = interfaceName is null ? null : ReceiverSpelling.EnterAbstractDefault(interfaceName);
        EmitSlot(method, writer, diagnostics, accessibility, name, owner, constraints: explicitClosing is null,
            abstractSignature: explicitClosing is not null || routedName is not null, stored: explicitClosing is null ? StoredDefaults.Restated(method, owner) : null);
    }

    private static Accessibility? GeneratedAccessibility(Method method)
    {
        return UnionSpecialization.CopyOf(method) is null
            && MethodEmitter.ClosedSignatureAccessibility(method) is not (Accessibility.Private or Accessibility.Protected) and var access ? access : null;
    }

    /// <summary>
    /// A default that a call on the type could not name (<see cref="AbstractDefaultCallAnalyzer"/>) answers only its own
    /// closing. An explicit dispatcher can already implement that slot. The named copy is still required for a
    /// restated default that calls it on <c>this</c>, since a cast to the closing would copy a struct.
    /// </summary>
    private static void EmitClosingRestatedDefault(Method method, IMistType closing, ConcreteType owner,
        HashSet<(Method Slot, string Signature)> explicitDispatchers, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var name = AbstractDispatch.ClosingRestatedName(method, closing);
        EmitClosingForwarder(method, closing, owner, name, explicitDispatchers, writer, diagnostics);
        EmitRestatedDefault(method, writer, diagnostics, owner, routedName: name);
    }

    private static string ClosingSignature(Method method, IMistType closing, ConcreteType owner, DiagnosticBag diagnostics)
    {
        var spelled = TypeNameEmitter.Emit(SlotLift.Base(closing, owner) ?? closing);
        using var signature = TypeNameEmitter.Substituting(TypeSubstitution.Empty, abstractSignature: true);
        return MethodEmitter.EmitSignature(method, diagnostics, $"{spelled}.{AtWidths(method, OverloadNames.Spelled(method))}");
    }

    private static void EmitClosingForwarder(Method method, IMistType closing, ConcreteType owner, string name,
        HashSet<(Method Slot, string Signature)> explicitDispatchers, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var signature = ClosingSignature(method, closing, owner, diagnostics);
        if(!explicitDispatchers.Contains((method, signature)) && InheritedAbstracts.Holds(owner, closing))
        {
            writer.WriteLine($"{signature} => {GenericReadonlyLoan.RefPrefix(method)}this.{AtWidths(method, name)}{MethodEmitter.ForwardingTypeArguments(method)}({MethodEmitter.ForwardingArguments(method)});");
            writer.WriteBlankLine();
        }
    }

    /// <summary>
    /// Called per member rather than per section, so it also supplies the break between the field
    /// block and whatever follows it.
    /// </summary>
    internal static void SeparateMember(CSharpWriter writer, ref bool anyEmitted)
    {
        if(anyEmitted)
        {
            writer.WriteBlankLine();
        }

        anyEmitted = true;
    }

    private static void EmitMethod(
        Method method, MemberType type, bool emitReadonly, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var emitting = DelegateCeiling.Emitting(method.DeclarationNode, $"{MistType.StripArity(type.Name)}.{method.Name}", DiagnosticSnapshot.Symbol(method, method.Name).Identity);
        var holder = StaticHolders.AbsorbingHolder(method, type);
        using var holderSlots = holder is null ? null : SlotReach.OfAbsorbingHolder(holder, method);
        using var absorbed = holder is null ? SlotReach.OfAbsorbedStatic(method, type) : SlotReach.OfInheritedStatics(InheritedSlots.Of(holder, diagnostics));

        if(type is AbstractType abstractType)
        {
            EmitInterfaceMethod(method, writer, diagnostics, InterfaceHiding.Hides(method, abstractType));
            if(ViewSlots.Has(method))
            {
                writer.WriteBlankLine();
                ViewSlots.EmitContract(method, writer);
            }

            if(AsyncSlotReceiver.Slot(method) is { } slot)
            {
                writer.WriteBlankLine();
                AsyncSlotReceiver.EmitContract(slot, abstractType, writer, diagnostics);
            }
        }
        else
        {
            MethodEmitter.Emit(method, emitReadonly, writer, diagnostics, type);
        }
    }

    internal static void WriteHeader(string header, List<string> constraints, CSharpWriter writer)
    {
        writer.WriteLine(header);
        writer.Indent();

        foreach(var constraint in constraints)
        {
            writer.WriteLine(constraint);
        }

        writer.Dedent();
    }
}