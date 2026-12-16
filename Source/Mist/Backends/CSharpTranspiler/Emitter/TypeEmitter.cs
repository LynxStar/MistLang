using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class TypeEmitter
{
    /// <summary>
    /// Narrows a file's declarations to the ones this backend writes, at the boundary where it takes
    /// its input. The model holds every declared kind on purpose, including the ones erased here, so
    /// the filtering belongs to the backend rather than to the model. Not a general question about a
    /// type -- <see cref="Emit"/> is total, and anything walking declarations should call that.
    /// </summary>
    public static bool ProducesDeclaration(DeclaredType type)
    {
        return type is MemberType or EnumType or Newtype && !SuppliedByBackend(type);
    }

    /// <summary>
    /// The declarations whose C# the target already has, so that emitting one would collide with it
    /// rather than add anything: an intrinsic type, whose implementation is the backend's by
    /// declaration and whose Mist-bodied members <see cref="IntrinsicMemberEmitter"/> carries
    /// elsewhere; Standard.Void, whose shape needs members Mist cannot spell (see
    /// <see cref="VoidStandIn"/>); and an abstract that IS a CLR interface, where a structurally
    /// identical duplicate would satisfy no framework API (see <see cref="ClrProjection"/>).
    /// </summary>
    private static bool SuppliedByBackend(DeclaredType type)
    {
        return type is ConcreteType { IsIntrinsic: true, CloneSource: null }
            || OptionalUnion.IsVoid(type)
            || (type is AbstractType && ClrProjection.Projects(type));
    }

    /// <summary>
    /// Total over every declaration kind, and it OWNS the blank line that precedes what it writes --
    /// so a kind that writes nothing leaves no separator behind and no caller has to ask first. A
    /// declaration <see cref="SuppliedByBackend"/> answers for is skipped, and an alias because it
    /// names an existing type and its uses emit as that type.
    /// <para>
    /// The arms that write must agree with <see cref="ProducesDeclaration"/>; the throwing default is
    /// what keeps that agreement honest, failing the first program that declares a kind only one of
    /// them knows.
    /// </para>
    /// </summary>
    public static void Emit(
        DeclaredType type,
        ConstraintClosureMap closures,
        VariadicUseRegistry uses,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        ref bool anyEmitted,
        ILookup<MistType, IReadOnlyList<int>>? nestedWidths = null)
    {
        using var emission = EmissionDiagnostics.Enter(diagnostics, Declarations.NodeOf(type));
        using var emitting = DelegateCeiling.Emitting(Declarations.NodeOf(type), MistType.StripArity(type.Name), DiagnosticSnapshot.Type(type).Identity);

        switch(type)
        {
            case TypeAlias:
                break;

            case DeclaredType when SuppliedByBackend(type):
                break;

            case Newtype newtype:
                SeparateMember(writer, ref anyEmitted);
                NewtypeEmitter.Emit(newtype, writer, diagnostics);
                break;

            case EnumType enumType:
                SeparateMember(writer, ref anyEmitted);
                EnumEmitter.Emit(enumType, writer, diagnostics);
                break;

            case MemberType memberType:
                SeparateMember(writer, ref anyEmitted);
                UnspellableTypeGuard.Report(memberType, diagnostics);
                EmitTypeBody(memberType, closures, uses, writer, diagnostics, nestedWidths);
                break;

            default:
                throw new InvalidOperationException(
                    $"ICE: unexpected DeclaredType kind '{type.GetType().Name}' in TypeEmitter.Emit");
        }
    }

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
            TupleNewtypeEmitter.Emit(tupleNewtype, writer);
            return;
        }

        using var emission = EmissionDiagnostics.Enter(diagnostics, type.DeclarationNode);
        var closedConstraints = ClosingWitnesses.NeedsConstructionFactory(type) ? [] : closures.For(type);

        if(type.DeclaringType is null)
        {
            AccessorHolder.Forget();
        }

        var typeKeyword = type switch
        {
            AbstractType => "interface",
            StructType => "struct",
            ClassType => "class",
            _ => throw new InvalidOperationException($"ICE: unexpected MemberType kind '{type.GetType().Name}' in TypeEmitter"),
        };
        var instance = UnionSpecialization.Current();
        var accessibility = MemberModifierEmitter.Spell(CarrierVisibility.Restrict(type.Modifiers.Accessibility,
            ReferenceEquals(instance?.Definition, type) ? instance : null));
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
            // Half of the offset guarantee FlattenedStruct.Fields describes; the field order is the
            // other half. Named through TypeNames rather than importing InteropServices, which would
            // add a using to every emitted file for the sake of the ones declaring a struct.
            writer.WriteLine(
                $"[{TypeNames.Attribute("System.Runtime.InteropServices.StructLayout")}({TypeNames.Of("System.Runtime.InteropServices.LayoutKind")}.Sequential)]");
        }

        AttributeEmitter.EmitLines(type.DeclaredAttributesList, writer, diagnostics);

        SlotLift.ReportUnboundedParameterized(type, diagnostics);

        var reimplemented = type is ClassType implementingClass ? InheritedDefaultConformances.ReimplementedBy(implementingClass).ToList() : [];
        writer.WriteLine(
            $"{accessibility}{sealedModifier}{readonlyModifier}{refModifier}{typeKeyword} {typeName}{TypeBaseList.Emit(type, typeName, closedConstraints, reimplemented)}");
        ConstraintEmitter.Emit(Parameters(type), writer);
        using var holding = type is ConcreteType holder
            ? FieldReceiver.Holding(holder, typeName, flattened?.Fields.Select(field => field.Field) ?? holder.FieldsList)
            : null;
        using(writer.Block())
        {
            var concrete = type as ConcreteType;
            var anyEmitted = false;
            var inStruct = type is StructType;
            var readonlyMembers = ReadonlyEmission.For(type);
            var inheritedSlots = InheritedSlots.Of(type, diagnostics);
            using var inheritedReach = SlotReach.OfInherited(inheritedSlots);
            var nativeStaticConstructor = flattened is not null && !StaticHolders.Keeps(type)
                && StaticHolders.HasAbsorbedConstructor(flattened.Ancestors);

            if(concrete is not null)
            {
                DefaultWitnesses.EmitStorage(concrete, writer);
                anyEmitted = DefaultWitnesses.Stored(concrete).Count > 0 || ConstructorWitnesses.Stored(concrete).Count > 0;
            }

            if(flattened is not null)
            {
                if(!StaticHolders.Keeps(type))
                {
                    StaticHolderEmitter.EmitNativeStructStorage((StructType)type, flattened, nativeStaticConstructor, inheritedSlots,
                        readonlyMembers, type.IsReadonly, writer, diagnostics, ref anyEmitted);
                }
                else
                {
                    foreach(var field in flattened.Fields.Where(field => !StaticHolders.IsHeld(field.Field, type)))
                    {
                        using var statics = field.Field.Modifiers.IsStatic ? SlotReach.OfInheritedStatics(inheritedSlots) : null;
                        FieldEmitter.Emit(field, type.IsReadonly, writer, diagnostics);
                        anyEmitted = true;
                    }
                }
            }
            else if(type is ClassType classOwner)
            {
                ClassStorageEmitter.Emit(classOwner, writer, diagnostics, ref anyEmitted);
            }

            var explicitDispatchers = new HashSet<(Method Slot, string Signature)>();
            anyEmitted |= ValueRouteEmitter.EmitMembers(type, inheritedSlots, explicitDispatchers, writer, diagnostics);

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

            foreach(var ancestor in flattened?.Ancestors ?? [])
            {
                StructInitEmitter.EmitFor(ancestor, initNames!, writer, diagnostics, ref anyEmitted);
            }

            if(flattened is not null)
            {
                EmitAncestorFactory((StructType)type, flattened, writer, ref anyEmitted);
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
                SeparateMember(writer, ref anyEmitted);
                PropertyEmitter.Emit(
                    property, readonlyMembers.OnProperty(property), readonlyMembers.OnGetterOf(property),
                    writer, diagnostics, type is AbstractType abstractType && InterfaceHiding.Hides(property, abstractType), self: type as StructType);
            }

            SpreadProjectionEmitter.Emit(type, flattened, writer, ref anyEmitted);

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

                if(UnionSpecialization.Specializes(method))
                {
                    foreach(var arguments in UnionSpecialization.InstancesOf(method))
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

            foreach(var castOperator in concrete?.CastOperatorsList.Where(castOperator => castOperator is not { ClonesThrough: not null, IsCalled: false }) ?? [])
            {
                SeparateMember(writer, ref anyEmitted);
                CastOperatorEmitter.Emit(castOperator, writer, diagnostics);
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

            var restated = concrete is null ? [] : DefaultMemberDuplication.For(concrete, methods).FindAll(entry => !entry.NeedsAsyncStorage);

            foreach(var inherited in restated)
            {
                using var through = Substituting(inherited.Path);
                using var qualified = inherited.Explicit ? null : QualifiedCall.Restating(concrete!, inherited.Method, inherited.Path);
                using var answering = SlotReach.OfRestated(inherited.Method, inherited.Path, diagnostics);
                using var restating = DefaultMemberDuplication.Writing(inherited);
                SeparateMember(writer, ref anyEmitted);
                if(inherited.RoutedClosing)
                {
                    EmitClosingRestatedDefault(inherited.Method, inherited.Closing, concrete!, explicitDispatchers, writer, diagnostics);
                }
                else
                {
                    EmitRestatedDefault(inherited.Method, writer, diagnostics, owner: type,
                        explicitClosing: inherited.Explicit ? inherited.Closing : null, generatedName: inherited.GeneratedName);
                }
            }

            if(concrete is not null)
            {
                ConformanceEmitter.Emit(concrete, writer, diagnostics, ref anyEmitted);
                if(concrete is ClassType conformer)
                {
                    InheritedDefaultBridges.EmitRelays(conformer, writer, diagnostics, ref anyEmitted);
                    InheritedDefaultBridges.EmitInherited(conformer, reimplemented, writer, diagnostics, ref anyEmitted);
                }

                AsyncSlotBridgeEmitter.Emit(concrete, writer, diagnostics, ref anyEmitted);
                ConstraintSlotBridgeEmitter.Emit(concrete, writer, diagnostics, ref anyEmitted, explicitDispatchers);
                SlotBridgeEmitter.Emit(concrete, writer, diagnostics, ref anyEmitted);
                PackSlotBridgeEmitter.Emit(concrete, writer, diagnostics, ref anyEmitted);
                DistinctAnswerEmitter.Emit(concrete, writer, diagnostics, ref anyEmitted);
                IteratorBoilerplateEmitter.Emit(
                    concrete, [.. methods, .. restated.Where(entry => !entry.Explicit && !entry.RoutedClosing && entry.GeneratedName is null).Select(entry => entry.Method)],
                    writer, ref anyEmitted);
            }

            foreach(var (witness, i) in closedConstraints.Select((witness, i) => (witness, i)))
            {
                if(closedConstraints.Take(i).Any(earlier => ConstraintClosureMap.Same(earlier.Factory, witness.Factory)))
                {
                    continue;
                }

                SeparateMember(writer, ref anyEmitted);
                EmitConstraintFactory(type, witness, writer);
            }

            foreach(var nested in type.NestedTypes.OfType<DeclaredType>())
            {
                MonomorphEmitter.EmitNested(nested, closures, uses, writer, diagnostics, ref anyEmitted, nestedWidths);
            }

            AccessorHolder.WritePending(type, writer);
        }

        if(declaresEquality)
        {
            writer.WriteLine("#pragma warning restore CS0660, CS0661");
        }

        if(type.DeclaringType is null)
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
        var defaults = DefaultWitnesses.Stored(type);
        var constructors = ConstructorWitnesses.Stored(type);
        var routed = SlotRoutes.Carried(type);
        var parameters = string.Join(", ", SlotRoutes.HiddenParameters(routed).Concat(defaults.Select(DefaultConstraintWitness.Parameter))
            .Concat(ConstructorWitnesses.Parameters(constructors)).Append(StructAncestorFactory.Parameters(members)));
        var arguments = string.Join(", ", SlotRoutes.HiddenNames(routed).Concat(defaults.Select(DefaultConstraintWitness.Name))
            .Concat(ConstructorWitnesses.Names(constructors)).Append(StructAncestorFactory.Arguments(members)));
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
        writer.WriteLine($"internal static {self} {name}({parameters})");
        using(writer.Block())
        {
            writer.WriteLine($"return new {self}({arguments});");
        }
    }

    /// <summary>
    /// The static abstract member that satisfies a synthesized constructor constraint interface: an
    /// ordinary constructor call, which is what lets the constraint be granted without the CLR
    /// needing a way to invoke a type parameter's constructor.
    /// </summary>
    private static void EmitConstraintFactory(
        MemberType type, ConstructorWitness witness, CSharpWriter writer)
    {
        var self = EmitTypeName(type);
        var parameters = ConstructorConstraintInterfaces.Parameters(witness.Factory);
        var arguments = ConstructorConstraintInterfaces.Arguments(witness);

        writer.WriteLine($"public static {self} {ConstructorConstraintInterfaces.MemberName}({parameters})");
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

        var accessibility = explicitClosing is null ? "public " : "";
        if(generatedName is not null)
        {
            var access = MethodEmitter.ClosedSignatureAccessibility(method);
            accessibility = MemberModifierEmitter.Spell(access == Accessibility.Protected ? Accessibility.Private : access);
        }

        var interfaceName = explicitClosing is null ? null : TypeNameEmitter.Emit(
            (owner is null ? null : SlotLift.Base(explicitClosing, owner)) ?? explicitClosing);
        var name = interfaceName is null
            ? generatedName ?? routedName ?? (owner is ConcreteType ? AbstractDispatch.RestatedName(method) : null)
            : $"{interfaceName}.{OverloadNames.Spelled(method)}";
        using var receiver = interfaceName is null ? null : ReceiverSpelling.EnterAbstractDefault(interfaceName);
        EmitSlot(method, writer, diagnostics, accessibility, name, owner, constraints: explicitClosing is null,
            abstractSignature: explicitClosing is not null || routedName is not null);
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
        var spelled = TypeNameEmitter.Emit(SlotLift.Base(closing, owner) ?? closing);
        string signature;
        using(TypeNameEmitter.Substituting(TypeSubstitution.Empty, abstractSignature: true))
        {
            signature = MethodEmitter.EmitSignature(method, diagnostics, $"{spelled}.{OverloadNames.Spelled(method)}");
        }

        if(!explicitDispatchers.Contains((method, signature)))
        {
            writer.WriteLine($"{signature} => {GenericReadonlyLoan.RefPrefix(method)}this.{name}{MethodEmitter.ForwardingTypeArguments(method)}({MethodEmitter.ForwardingArguments(method)});");
            writer.WriteBlankLine();
        }

        EmitRestatedDefault(method, writer, diagnostics, owner, routedName: name);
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
        using var holderSlots = holder is null ? null : SlotReach.OfAbsorbingHolder(holder);
        using var absorbed = holder is null ? SlotReach.OfAbsorbedStatic(method, type) : SlotReach.OfInheritedStatics(InheritedSlots.Of(holder, diagnostics));

        if(type is AbstractType abstractType)
        {
            EmitInterfaceMethod(method, writer, diagnostics, InterfaceHiding.Hides(method, abstractType));
        }
        else
        {
            MethodEmitter.Emit(method, emitReadonly, writer, diagnostics, type);
        }
    }

    /// <summary>
    /// No accessibility modifier: C# interface members are implicitly public. A body makes this a
    /// default implementation rather than a slot, and needs no lowering: a C# default interface method
    /// is reachable on exactly the abstract-typed references Mist expects it on. A concrete-typed
    /// reference reaches it through <see cref="DefaultMemberDuplication"/>. A default of a member that differs
    /// by value keeps its body in a non-virtual copy the virtual member forwards to, so an implementing type's
    /// dispatcher can reach it for the closings the default answers.
    /// </summary>
    internal static void EmitInterfaceMethod(Method method, CSharpWriter writer, DiagnosticBag diagnostics, bool hides = false)
    {
        var prefix = hides ? "new " : "";
        if(method.Body is not null && AbstractDispatch.Dispatched(method))
        {
            var signature = MethodEmitter.EmitSignature(method, diagnostics);
            WriteHeader(prefix + signature, MethodEmitter.ConstraintLines(method), writer);
            using(writer.Block())
            {
                writer.WriteLine($"{AbstractDispatch.Returning(signature)}{AbstractDispatch.DefaultName(method)}{MethodEmitter.ForwardingTypeArguments(method)}({AbstractDispatch.DefaultArguments(method)});");
            }

            writer.WriteBlankLine();
            EmitSlot(method, writer, diagnostics, prefix + "sealed ", AbstractDispatch.DefaultName(method));
            return;
        }

        EmitSlot(method, writer, diagnostics, prefix);
    }

    private static void EmitSlot(Method method, CSharpWriter writer, DiagnosticBag diagnostics, string prefix,
        string? name = null, MemberType? owner = null, bool constraints = true, bool abstractSignature = false)
    {
        var released = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        string signature;
        List<string> lines;
        using(abstractSignature ? TypeNameEmitter.Substituting(TypeSubstitution.Empty, abstractSignature: true) : null)
        {
            signature = MethodEmitter.EmitSignature(method, diagnostics, name);
            lines = constraints ? MethodEmitter.ConstraintLines(method, released) : [];
        }

        var asynchronous = method.Body is not null && method.Modifiers.IsAsync ? "async " : "";
        var end = method.Body is null && lines.Count == 0 ? ";" : "";
        writer.WriteLine($"{prefix}{asynchronous}{signature}{end}");
        writer.Indent();
        for(var i = 0; i < lines.Count; i++)
        {
            writer.WriteLine(method.Body is null && i == lines.Count - 1 ? $"{lines[i]};" : lines[i]);
        }

        writer.Dedent();
        if(method.Body is null)
        {
            return;
        }

        using(writer.Block())
        using(BodyEmitter.Releasing(released))
        {
            EmitDefaultBody(method, writer, diagnostics, owner);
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

    internal static void EmitDefaultBody(Method method, CSharpWriter writer, DiagnosticBag diagnostics, MemberType? owner = null)
    {
        // A copied body must preserve the generic instantiations of the open default.
        using var closing = owner is null ? null : TypeNameEmitter.Substituting(TypeSubstitution.Empty, abstractSignature: true);
        if(method.Modifiers.IsAsync)
        {
            BodyEmitter.EmitMethodBody(method, method.Body!, writer, diagnostics, owner: owner);
        }
        else
        {
            BodyEmitter.EmitSynchronousMethodBody(method, method.Body!, writer, diagnostics, owner: owner);
        }
    }

    internal static string EmitTypeName(MemberType type)
    {
        var parameters = Parameters(type);

        if(parameters.Count == 0)
        {
            return CleanName(type);
        }

        var baseName = CleanName(type);
        var typeParams = string.Join(", ", parameters.Select(DependentCarrierNames.Parameter));
        return $"{baseName}<{typeParams}>";
    }

    /// <summary>
    /// The type parameters the C# declaration carries: those written in Mist, then the ones
    /// <see cref="SlotLift"/> adds. Appending keeps a written argument at the position it was
    /// written, so lifting a slot onto an already-generic abstract does not move <c>TIn</c>.
    /// </summary>
    internal static IReadOnlyList<TypeParameter> Parameters(MemberType type)
    {
        var lifted = SlotLift.Lifted(type);

        // A specialization declares the pack's expansion in the pack's place, which is what makes
        // it a C# generic of a definite width.
        var declared = Monomorph.InScope() is { } monomorph && monomorph.Owns(type.TypeParametersList)
            ? monomorph.Parameters(type.TypeParametersList)
            : IsSpecializing(type) ? SlotAnchors.Own(type) : type.TypeParametersList;
        var carried = declared.Where(parameter => !SlotRoutes.IsValueRouted(parameter) || SlotRoutes.IsAnchored(parameter)).ToList();

        return lifted.Count == 0 ? carried : [.. carried, .. lifted];
    }

    /// <summary>
    /// The registered name is not a C# identifier, so nothing may emit it verbatim -- a
    /// declaration names its parameters instead (<see cref="EmitTypeName"/>) and a constructor
    /// names neither.
    /// </summary>
    internal static string CleanName(MemberType type)
    {
        return IdentifierSpelling.Of(DeclaredName(type));
    }

    internal static string DeclaredName(MemberType type)
    {
        // A specialization's name carries its arity, and every member that WRITES the type name
        // rather than referring to it -- a constructor above all -- has to use the same one.
        if(Monomorph.InScope() is { } monomorph && monomorph.Owns(type.TypeParametersList))
        {
            return MonomorphSet.SpecializedName(type.Name, monomorph.Widths);
        }

        if(IsSpecializing(type))
        {
            return UnionSpecialization.Name(UnionSpecialization.Current()!);
        }

        return MistType.StripArity(type.Name);
    }

    internal static IDisposable Specializing(ConstructedType instance)
    {
        var (substitution, reach) = SlotReach.OfSpecialized(instance);
        return new Both(UnionSpecialization.For(instance), TypeNameEmitter.Substituting(substitution), reach);
    }

    internal static IDisposable Specializing(Method method, IReadOnlyList<IMistType> arguments)
    {
        var (substitution, reach) = SlotReach.OfSpecialized(method, arguments);
        return new Both(UnionSpecialization.For(method, arguments), TypeNameEmitter.Substituting(substitution), reach);
    }

    private static bool IsSpecializing(MemberType type)
    {
        return ReferenceEquals(UnionSpecialization.Current()?.Definition, type);
    }

    private sealed class Both(IDisposable first, IDisposable second, IDisposable? third = null) : IDisposable
    {
        public void Dispose()
        {
            third?.Dispose();
            second.Dispose();
            first.Dispose();
        }
    }
}