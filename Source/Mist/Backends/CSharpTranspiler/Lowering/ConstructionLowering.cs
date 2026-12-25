using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Generated;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static partial class ConstructionLowering
{
    [ThreadStatic]
    private static Dictionary<object, string>? locals;

    [ThreadStatic]
    private static HashSet<TypeParameter>? carriedParameters;

    [ThreadStatic]
    private static HashSet<Method>? localFunctionValues;

    [ThreadStatic]
    private static HashSet<AbstractType>? boxedContracts;

    [field: ThreadStatic]
    public static bool Used { get; private set; }

    [field: ThreadStatic]
    public static bool TracksReceiverDelegateCalls { get; private set; }

    public static IDisposable Enter()
    {
        Used = false;
        return new EmissionScope();
    }

    private sealed class EmissionScope : IDisposable
    {
        public void Dispose()
        {
            locals = null;
            carriedParameters = null;
            localFunctionValues = null;
            boxedContracts = null;
            projectedParameters = null;
            projectedReturns = null;
            projectedLocals = null;
            TracksReceiverDelegateCalls = false;
            ConstructionDispatch.Reset();
            ResetAliases();
            NeedsTrackedRelease = false;
        }
    }

    public static bool Tracks(IMistType type)
    {
        return ReplacementLifetimes.TracksConstruction(type);
    }

    public static bool Carries(IMistType type)
    {
        return type switch
        {
            TypeParameter parameter => carriedParameters?.Contains(TypeParameterReach.Written(parameter)) == true,
            _ => Tracks(type) || (UnionMembers.Of(type) is { } members
                && members.OfType<TypeParameter>().Any(Carries)),
        };
    }

    public static void DiscoverCalls(ProgramModel.Model.ProgramModel model)
    {
        DiscoverAliases(model);
        if(!EmittedSources.Types(model).OfType<StructType>().Any(Tracks))
        {
            return;
        }

        var flows = new List<(TypeParameter Open, IMistType Closed)>();
        foreach(var closing in model.TypeInterner.ConstructedTypes)
        {
            if(closing.Definition is not MemberType { Assembly.HasMistSource: true } declaration
                || declaration is ConcreteType { IsSupplied: true })
            {
                continue;
            }

            foreach(var (parameter, argument) in declaration.TypeParametersList.Zip(closing.TypeArguments))
            {
                if(!parameter.IsPack && !parameter.IsDependent)
                {
                    flows.Add((parameter, argument));
                }
            }
        }

        var methodGroups = new HashSet<Method>(ReferenceEqualityComparer.Instance);
        localFunctionValues = new HashSet<Method>(ReferenceEqualityComparer.Instance);
        foreach(var source in EmittedSources.Bodies(model))
        {
            var nodes = BodyWalker.DescendantsAndSelf(source.Root).ToList();
            var direct = new HashSet<Expression>(ReferenceEqualityComparer.Instance);
            foreach(var call in nodes.OfType<InvocationExpression>())
            {
                _ = direct.Add(call.Receiver);
                if(call.Method is not { } method)
                {
                    continue;
                }

                method = AsyncPromotion.Declaration(method);
                ConstructionDispatch.Record(call, method);
                RecordFlow(method.ReturnType, call.Type, flows);

                if(call.ParameterTypes is not { } types)
                {
                    continue;
                }

                for(var i = 0; i < types.Count && i < method.ParametersList.Count; i++)
                {
                    RecordFlow(method.ParametersList[i].Type, types[i], flows);
                }
            }

            foreach(var value in nodes.OfType<FunctionReferenceExpression>())
            {
                if(direct.Contains(value))
                {
                    continue;
                }

                if(value.Method.DeclarationNode is LocalFunctionDeclarationNode)
                {
                    _ = localFunctionValues.Add(value.Method);
                }

                _ = methodGroups.Add(value.Method);
            }
        }

        carriedParameters = new HashSet<TypeParameter>(ReferenceEqualityComparer.Instance);
        int previous;
        do
        {
            previous = carriedParameters.Count;
            foreach(var (open, closed) in flows)
            {
                if(Carries(closed))
                {
                    _ = carriedParameters.Add(open);
                }
            }
        }
        while(carriedParameters.Count != previous);

        DiscoverProjections(model);
        boxedContracts = new HashSet<AbstractType>(EmittedSources.Types(model).OfType<StructType>()
            .Where(Tracks).SelectMany(AbstractClosingEmitter.Reached), ReferenceEqualityComparer.Instance);
        // The delegate can flow through any function-typed storage before invocation.
        TracksReceiverDelegateCalls = methodGroups.Any(TracksDelegateReceiver);

        NeedsTrackedRelease = EmittedSources.Types(model).OfType<ConcreteType>().Any(type => type.FieldsList.Exists(field =>
            field.Type is TypeParameter parameter && Tracks(field, parameter) && !DropInsertion.ReleasesInstalled(parameter)));
    }

    private static void RecordFlow(IMistType open, IMistType closed, List<(TypeParameter Open, IMistType Closed)> flows)
    {
        if(open is TypeParameter { IsPack: false, IsDependent: false } parameter)
        {
            flows.Add((parameter, closed));
        }
        else if(Indexability.ArrayElement(open) is { } openElement && Indexability.ArrayElement(closed) is { } closedElement)
        {
            RecordFlow(openElement, closedElement, flows);
        }
    }

    public static bool Tracks(Field field, IMistType type)
    {
        return field is { Modifiers: { IsStatic: true, IsIntrinsic: false }, DeclaringType: ConcreteType { IsSupplied: false } }
            && Carries(type);
    }

    public static bool TracksInstance(Field field, IMistType type)
    {
        return field is { Modifiers: { IsStatic: false, IsIntrinsic: false }, DeclaringType: ClassType { IsSupplied: false } }
            && Carries(type);
    }

    public static bool TracksStructField(Field field, IMistType type)
    {
        return field is
        {
            Modifiers: { IsStatic: false, IsIntrinsic: false },
            DeclaringType: StructType { IsIntrinsic: false, IsRef: false, Assembly.HasMistSource: true } owner,
        }
            && Tracks(owner) && Carries(type);
    }

    public static string? InstanceInitializerState(InstanceStorage slot)
    {
        return slot switch
        {
            { Field: { } field } when TracksInstance(field, TypeNameEmitter.Closed(slot.Type)) => $"this.{FieldName(field)}",
            { Property: { } property } when TracksPropertyStorage(property) && !TracksStructProperty(property) => $"this.{PropertyState(property)}",
            _ => null,
        };
    }

    public static string FieldKey(Field field)
    {
        return $"\"{field.DeclaringType?.FullyQualifiedName}.{field.Name}\"";
    }

    public static bool TracksStructFields(IMistType type)
    {
        if(!Tracks(type))
        {
            return false;
        }

        for(var current = type; current is not null;)
        {
            if(((current as ConstructedType)?.Definition ?? current) is not StructType structure)
            {
                break;
            }

            if(structure.FieldsList.Any(field => !field.Modifiers.IsStatic && Carries(field.Type))
                || structure.PropertiesList.Any(TracksStructProperty))
            {
                return true;
            }

            current = structure.BaseType;
        }

        return false;
    }

    public static bool CarriesFieldState(IMistType type)
    {
        return UnionMembers.Of(type) is { } members ? members.Any(CarriesFieldState)
            : type is TypeParameter ? Carries(type) : TracksStructFields(type);
    }

    public static string DropName(string name)
    {
        return $"ǀconstruction_{name}";
    }

    public static string FieldName(Field field)
    {
        return !field.Modifiers.IsStatic && field.DeclaringType is ClassType owner
            ? $"ǀconstructed_{OverloadNames.Encoded(owner.FullyQualifiedName)}ǀ{field.Name}"
            : $"ǀconstructed_{field.Name}";
    }

    public static void EmitFieldState(Field field, bool isStatic, CSharpWriter writer, string? initializer = null)
    {
        var modifier = isStatic ? "static " : "";
        var flag = FieldName(field);
        var state = Runtime() + ".State";
        writer.WriteLine($"private {modifier}{state} {flag}_state{(initializer is null ? "" : $" = {initializer}")};");
        writer.WriteLine($"internal {modifier}ref {state} {flag} => ref {flag}_state;");
    }

    public static string? FlagOf(LocalVariable local)
    {
        return FlagOf((object)local) ?? (local.Parameter is { } parameter ? FlagOf(parameter) : null);
    }

    public static string? FlagOf(object storage)
    {
        return locals?.GetValueOrDefault(storage);
    }

    public static string Guard(object storage, string value, IMistType type, bool blocking, bool dropsResult = false, bool awaitsDrop = false)
    {
        var state = FlagOf(storage);
        var release = DropInsertion.EndChain(value, type, blocking, state, dropsResult, awaitsDrop);
        return state is null ? release : $"if ({state}) {{ {release} }}";
    }

    public static void Alias(LocalVariable local, string location, CSharpWriter writer)
    {
        var flag = BindLocalState(local);
        writer.WriteLine($"ref {Runtime()}.State {flag} = ref {location};");
    }

    public static void ReplayAlias(LocalVariable alias, LocalVariable lender)
    {
        if(FlagOf(lender) is { } flag)
        {
            (locals ??= new(ReferenceEqualityComparer.Instance))[alias] = flag;
        }
    }

    public const string CallParameter = "ǀconstructionCall";

    public static bool TracksParameters(Method method)
    {
        return method.ParametersList.Any(parameter => TracksParameter(parameter) || TracksProjectedParameter(parameter));
    }

    public static bool TracksReturn(Method method)
    {
        var type = AsyncPromotion.EmitsAsync(method) ? TaskResult.Of(method.ReturnType) ?? method.ReturnType : method.ReturnType;
        return !method.Modifiers.IsRef && Carries(type);
    }

    public static bool TracksRefReturn(Method method)
    {
        return method.Modifiers.IsRef && (Carries(method.ReturnType) || projectedReturns?.Contains(method) == true)
            && !GenericReadonlyLoan.ReturnsLoan(method);
    }

    public static bool TracksConstructor(Constructor constructor)
    {
        return CanTrackConstructor(constructor)
            && (TracksParameters(constructor) || TracksStructFields(constructor.DeclaringType!) || TracksConstructorChain(constructor));
    }

    public static bool TracksConstructorChain(Constructor constructor)
    {
        if(constructor.ChainedConstructor is not { } target)
        {
            return false;
        }

        var visited = new HashSet<Constructor>(ReferenceEqualityComparer.Instance) { constructor };
        for(var current = target; current is not null && visited.Add(current) && CanTrackConstructor(current); current = current.ChainedConstructor)
        {
            if(TracksParameters(current) || TracksStructFields(current.DeclaringType!))
            {
                return true;
            }
        }

        return false;
    }

    private static bool CanTrackConstructor(Constructor constructor)
    {
        return constructor is { Body: not null, Modifiers.IsStatic: false, IsSupplied: false, DeclaringType: ConcreteType owner }
            && !AsyncConstruction.Applies(constructor)
            && SlotRoutes.Carried(owner).Count == 0
            && DefaultWitnesses.Stored(owner).Count == 0
            && ConstructorWitnesses.Stored(owner).Count == 0
            && ContextKeyWitnesses.Keys(constructor).Count == 0;
    }

    public static bool TracksReceiver(Method method)
    {
        return method is not Constructor and { DeclaringType: StructType owner, Modifiers.IsStatic: false }
            && !AsyncPromotion.EmitsAsync(method) && Tracks(owner);
    }

    public static bool TracksDeclaredDrop(IMistType type)
    {
        return DropInsertion.StructDrop(type) is { TypeParametersList.Count: 0 } drop
            && TracksCall(drop) && TracksReceiver(drop);
    }

    public static bool TracksCall(Method method)
    {
        if(TracksExtension(method))
        {
            return true;
        }

        return method is { Body: not null, DeclaringBlock: null, IsSupplied: false }
            && (method.DeclaringType is ConcreteType { IsSupplied: false, Assembly.HasMistSource: true }
                || TracksLocalFunction(method))
            && (!AsyncPromotion.EmitsAsync(method) || method.ParametersList.All(parameter => RefParameter(parameter) is null))
            && !NativeSlotFills.Fills(method)
            && !AsyncStructReceiver.NeedsCell(method)
            && (TracksReceiver(method) || TracksReturn(method) || TracksRefReturn(method) || TracksParameters(method));
    }

    public static bool TracksAbstractDispatch(Method method)
    {
        return method is { DeclaringType: AbstractType { Assembly.HasMistSource: true }, Modifiers.IsStatic: false, IsSupplied: false }
            && (TracksAbstractReceiver(method) || TracksReturn(method) || TracksRefReturn(method) || TracksParameters(method));
    }

    public static bool TracksDelegateReceiver(Method method)
    {
        return (TracksReceiver(method) && TracksCall(method)) || (TracksAbstractReceiver(method) && TracksAbstractDispatch(method));
    }

    public static bool TracksAbstractReceiver(Method method)
    {
        return method.DeclaringType is AbstractType contract && boxedContracts?.Contains(contract) == true;
    }

    public static string? RefParameter(Parameter parameter)
    {
        return parameter.Modifier.IsRef && TracksParameter(parameter) ? $"ǀconstruction_{parameter.Name}" : null;
    }

    public static bool ReferencesInCall(Method? method)
    {
        return method is Constructor || method?.DeclarationNode is LocalFunctionDeclarationNode;
    }

    public static bool TracksLocalFunction(Method method)
    {
        return method.DeclaringType is null && method.DeclarationNode is LocalFunctionDeclarationNode
            && (!AsyncPromotion.EmitsAsync(method) || method.ParametersList.All(parameter => RefParameter(parameter) is null))
            && (TracksReturn(method) || TracksRefReturn(method) || TracksParameters(method));
    }

    public static bool NeedsLocalForwarder(Method method)
    {
        return localFunctionValues?.Contains(method) ?? true;
    }

    public static IDisposable? EnterChainArguments(Constructor constructor, string? call)
    {
        if(call is null)
        {
            return null;
        }

        var previous = locals;
        locals = previous is null
            ? new Dictionary<object, string>(ReferenceEqualityComparer.Instance)
            : new Dictionary<object, string>(previous, ReferenceEqualityComparer.Instance);
        for(var index = 0; index < constructor.ParametersList.Count; index++)
        {
            var parameter = constructor.ParametersList[index];
            if(TracksParameter(parameter) || TracksProjectedParameter(parameter))
            {
                locals[parameter] = $"{call}.Fallback({index})";
            }
        }

        return new ChainArgumentScope(previous);
    }

    private sealed class ChainArgumentScope(Dictionary<object, string>? previous) : IDisposable
    {
        public void Dispose()
        {
            locals = previous;
        }
    }

    public static void DeclareParameters(Method method, string call, CSharpWriter writer)
    {
        for(var index = 0; index < method.ParametersList.Count; index++)
        {
            var parameter = method.ParametersList[index];
            var projected = TracksProjectedParameter(parameter);
            if(!TracksParameter(parameter) && !projected)
            {
                continue;
            }

            var reference = RefParameter(parameter);
            var inCall = reference is not null && ReferencesInCall(method);
            var fromCaller = inCall ? null : reference;
            var flag = fromCaller ?? "ǀconstructed_" + BodyEmitter.TemporaryName();
            (locals ??= new Dictionary<object, string>(ReferenceEqualityComparer.Instance))[parameter] = flag;
            if(fromCaller is null)
            {
                var state = projected ? $"ProjectedArgument({index})" : inCall ? $"RefArgument({index})" : HeldArgument(parameter, index);
                writer.WriteLine($"var {flag} = {call}.{state};");
            }
        }
    }

    public static void DeclareLambdaParameter(LocalVariable parameter, string call, int index, CSharpWriter writer)
    {
        if(CarriesArgument(parameter.Type))
        {
            var flag = BindLocalState(parameter);
            var state = HeldArgument(parameter.Type, LocalNames.Identifier(parameter), index);
            writer.WriteLine($"var {flag} = {call}.{state};");
        }
    }

    public static string? Declare(LocalVariable local, CSharpWriter writer)
    {
        if(local.IsRef || !Carries(local.Type))
        {
            return null;
        }

        var flag = BindLocalState(local);
        writer.WriteLine($"{Runtime()}.State {flag} = default;");
        return flag;
    }

    public static string BindLocalState(LocalVariable local)
    {
        var flag = "ǀconstructed_" + BodyEmitter.TemporaryName();
        (locals ??= new Dictionary<object, string>(ReferenceEqualityComparer.Instance))[local] = flag;
        return flag;
    }

    public static string Runtime()
    {
        Used = true;
        return TypeNames.Of("MistConstruction");
    }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine("internal static class MistConstruction");
        using(writer.Block())
        {
            EmitStorageState(writer);
            EmitPropertyState(writer);
            EmitOpenStorageRelease(writer);
            writer.WriteLine("public static (T Value, State Constructed) Read<T>(T value, State constructed) => (value, constructed.Copy());");
            writer.WriteLine($"public static (TTo Value, State Constructed) Convert<TFrom, TTo>((TFrom Value, State Constructed) value, {TypeNames.Of("System.Func")}<TFrom, TTo> convert) => Read(convert(value.Value), value.Constructed);");
            writer.WriteLine("public static T Store<T>((T Value, State Constructed) value, out State constructed)");
            using(writer.Block())
            {
                writer.WriteLine("constructed = value.Constructed.Copy();");
                writer.WriteLine("return value.Value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("internal sealed class Flag(State constructed) { public State Constructed = constructed; }");
            writer.WriteLine($"[{TypeNames.Attribute("System.ThreadStatic")}]");
            writer.WriteLine("private static State initializerState;");
            writer.WriteLine("public static T StageInitializer<T>((T Value, State Constructed) value) => Store(value, out initializerState);");
            writer.WriteLine("public static State TakeInitializerState()");
            using(writer.Block())
            {
                writer.WriteLine("var state = initializerState;");
                writer.WriteLine("initializerState = default;");
                writer.WriteLine("return state;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public readonly struct Call");
            using(writer.Block())
            {
                writer.WriteLine("private readonly CallState? state;");
                writer.WriteLine("private readonly Caller caller;");
                writer.WriteLine("private Call(CallState? state, Caller caller = default) { this.state = state; this.caller = caller; }");
                writer.WriteLine("public Call FromMist() => new(state, Caller.Mist);");
                writer.WriteLine("public Call Entered() => state is null && caller is not Caller.Mist ? new(null, Caller.Clr) : this;");
                writer.WriteLine("public static Call Create() => new(new CallState());");
                writer.WriteLine("public static Call Lend<T>()");
                using(writer.Block())
                {
                    writer.WriteLine("var state = new CallState { LendsPayload = true };");
                    writer.WriteLine("state.Fallback(0) = typeof(T).IsValueType;");
                    writer.WriteLine("return new(state);");
                }

                writer.WriteLine("public State ReturnConstructed => state is null ? (State)true : state.ReturnConstructed;");
                writer.WriteLine("public ref State ResultReference => ref state!.ReturnConstructed;");
                writer.WriteLine("public void ReturnedReference(scoped ref State slot)");
                using(writer.Block())
                {
                    writer.WriteLine("if (state is not null) { state.ReturnConstructed = State.Alias(State.Link(ref slot)); }");
                }

                writer.WriteLine("public Call Chained => state?.Chained ?? default;");
                writer.WriteLine("public Call Chain() => state is null ? default : state.Chained = Create();");
                writer.WriteLine("public State Receiver => state is null ? (State)true : state.Receiver;");
                writer.WriteLine("public Call WithReceiver(State receiver) { state!.Receiver = receiver; return this; }");
                writer.WriteLine("public Call WithBoxedReceiver(object? receiver)");
                using(writer.Block())
                {
                    writer.WriteLine("if (receiver is null || !receiver.GetType().IsValueType) { return this; }");
                    writer.WriteLine("return (state is null ? Create() : this).WithReceiver(BoxedReceiver(receiver));");
                }

                writer.WriteLine("public (T Value, State Constructed) InitializeProperty<T>((T Value, State Constructed) value, string key)");
                using(writer.Block())
                {
                    writer.WriteLine("return state is null ? value : StoreProperty(value, ref state.ReturnConstructed, key);");
                }

                writer.WriteLine("public T InitializeSetter<T>((T Value, State Constructed) value, string key)");
                using(writer.Block())
                {
                    writer.WriteLine("return StageSetter(value, key, state is null ? (State)true : State.Share(ref state.ReturnConstructed), out _);");
                }

                writer.WriteLine("public void Returned(State constructed) { if (state is not null) { state.ReturnConstructed = constructed; } }");
                writer.WriteLine("public State HasArgument(int index) => state is null ? (State)true : state.ArgumentState(index);");
                writer.WriteLine("public State HasArgument(int index, object? value) => state is null ? (State)(caller is not Caller.Clr || TakesFromClr(value)) : state.LendsPayload ? (State)(value is " + TypeNames.Of("System.ValueType") + ") : state.ArgumentState(index);");
                writer.WriteLine("public State ProjectedArgument(int index) => state is null ? default : state.Fallback(index);");
                writer.WriteLine("public State RefArgument(int index) => state is null ? (State)true : state.Fallback(index);");
                writer.WriteLine("public T Argument<T>(int index, (T Value, State Constructed) value) => state!.Argument(index, value);");
                writer.WriteLine("public void Link(int index, ref State value) => state!.Link(index, ref value);");
                writer.WriteLine("public ref State Reference(int index, ref State fallback) => ref (state?.Reference(index) is { } flag ? ref flag.Constructed : ref fallback);");
                writer.WriteLine("public ref State Fallback(int index) => ref state!.Fallback(index);");
            }

            writer.WriteBlankLine();
            writer.WriteLine("private sealed class CallState");
            using(writer.Block())
            {
                writer.WriteLine($"private readonly {TypeNames.Of("System.Collections.Generic.Dictionary")}<int, Flag> fallback = new();");
                writer.WriteLine($"private {TypeNames.Of("System.Collections.Generic.Dictionary")}<int, Flag>? references;");
                writer.WriteLine("public State ReturnConstructed = true;");
                writer.WriteLine("public State Receiver = true;");
                writer.WriteLine("public bool LendsPayload;");
                writer.WriteLine("public Call Chained;");
                writer.WriteLine("public ref State Fallback(int index)");
                using(writer.Block())
                {
                    writer.WriteLine("if (!fallback.TryGetValue(index, out var flag)) { flag = new Flag(true); fallback.Add(index, flag); }");
                    writer.WriteLine("return ref flag.Constructed;");
                }

                writer.WriteLine("public State ArgumentState(int index) => fallback.TryGetValue(index, out var flag) ? flag.Constructed.Copy() : (State)true;");
                writer.WriteLine("public void Link(int index, ref State value) => (references ??= new())[index] = State.Link(ref value);");
                writer.WriteLine("public Flag? Reference(int index) => references is not null && references.TryGetValue(index, out var flag) ? flag : null;");
                writer.WriteLine("public T Argument<T>(int index, (T Value, State Constructed) value)");
                using(writer.Block())
                {
                    writer.WriteLine("Fallback(index) = value.Constructed.Copy();");
                    writer.WriteLine("return value.Value;");
                }
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static Call Begin(out Call call) => call = Call.Create();");
            writer.WriteLine("public static (T Value, State Constructed) Result<T>(Call call, T value) => Read(value, call.ReturnConstructed);");
            writer.WriteLine("public static T Return<T>(Call call, (T Value, State Constructed) value)");
            using(writer.Block())
            {
                writer.WriteLine("call.Returned(value.Constructed);");
                writer.WriteLine("return value.Value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public ref struct Location<T>(ref T value, ref State constructed)");
            using(writer.Block())
            {
                writer.WriteLine("public ref T Value = ref value;");
                writer.WriteLine("public ref State Constructed = ref constructed;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static Location<T> Locate<T>(ref T value, ref State constructed) => new(ref value, ref constructed);");
            writer.WriteLine("public static (T Value, State Constructed) Read<T>(Location<T> slot) => Read(slot.Value, slot.Constructed);");
            EmitReadonlyLocations(writer);
            EmitArrayState(writer);
            EmitTaskState(writer);
            EmitDelegateState(writer);
            EmitClrPasses(writer);
            writer.WriteLine("public delegate void End<T>(T value, State constructed);");
            writer.WriteLine("public static (T Value, State Constructed) Assign<T>(Location<T> slot, (T Value, State Constructed) value, End<T>? end, bool knownConstructed = false)");
            using(writer.Block())
            {
                writer.WriteLine("try");
                using(writer.Block())
                {
                    writer.WriteLine("if (end is not null && (knownConstructed || slot.Constructed))");
                    using(writer.Block())
                    {
                        writer.WriteLine("var previous = slot.Constructed.Copy();");
                        writer.WriteLine("State.Write(ref slot.Constructed, default);");
                        writer.WriteLine("end(slot.Value, previous);");
                    }
                }

                writer.WriteLine("finally");
                using(writer.Block())
                {
                    writer.WriteLine("slot.Value = value.Value;");
                    writer.WriteLine("State.Install(ref slot.Constructed, value.Constructed);");
                }

                writer.WriteLine("return value;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static (T Value, State Constructed) TakeInto<T>((T Value, State Constructed) value, Location<T> slot, End<T>? end, bool knownConstructed = false)");
            using(writer.Block())
            {
                writer.WriteLine("return Assign(slot, value, end, knownConstructed);");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static (T Value, State Constructed) Replace<T>((T Value, State Constructed) value, Location<T> slot)");
            using(writer.Block())
            {
                writer.WriteLine("var old = Read(slot.Value, slot.Constructed);");
                writer.WriteLine("slot.Value = value.Value;");
                writer.WriteLine("State.Install(ref slot.Constructed, value.Constructed);");
                writer.WriteLine("return old;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static void Swap<T>(Location<T> left, Location<T> right)");
            using(writer.Block())
            {
                writer.WriteLine("var old = Read(left.Value, left.Constructed);");
                writer.WriteLine("var next = Read(right.Value, right.Constructed);");
                writer.WriteLine("left.Value = next.Value;");
                writer.WriteLine("State.Install(ref left.Constructed, next.Constructed);");
                writer.WriteLine("right.Value = old.Value;");
                writer.WriteLine("State.Install(ref right.Constructed, old.Constructed);");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static void Release<T>((T Value, State Constructed) value, End<T> end)");
            using(writer.Block())
            {
                writer.WriteLine("if (value.Constructed) { end(value.Value, value.Constructed); }");
            }
        }
    }
}