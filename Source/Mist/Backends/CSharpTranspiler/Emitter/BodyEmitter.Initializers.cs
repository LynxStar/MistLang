using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramAnalysis.Rules;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private const string RequiredMember = "System.Runtime.CompilerServices.RequiredMemberAttribute";
    private const string SetsRequiredMembers = "System.Diagnostics.CodeAnalysis.SetsRequiredMembersAttribute";

    internal static bool CanSequenceInitializer(NewExpression creation)
    {
        return !AsyncConstruction.Applies(creation.Constructor)
            && (!NeedsRequiredConstruction(creation) || (InitializerAccessors.Available && SuppliesRequiredMembers(creation)
                && (creation.Constructor?.DeclaringType is ConcreteType || UsesImplicitStructConstructor(creation))))
            && (InitializerAccessors.Available
                || creation.Initializer.All(entry => ReadonlySetters.InitializedBy(creation, entry) is null));
    }

    /// <summary>
    /// C# drops each field of a ref struct at an await and refuses the whole value until every one is assigned again,
    /// so entries that assign them all after the last await admit the construction.
    /// </summary>
    private static void RefuseSuspendedConstruction(NewExpression creation, DiagnosticBag diagnostics)
    {
        if(blockingAwaits || !RefStructs.Is(creation.Type) || !creation.Initializer.Any(entry => ContainsAwait(entry.Value)))
        {
            return;
        }

        if(creation.Initializer.Any(entry => ContainsAwait(entry.Value) && !UnitHoisting.AwaitsInPlace(entry.Value)))
        {
            foreach(var argument in creation.Arguments.Where(argument => RefStructs.Is(argument.Type)
                && (UnitHoisting.ReplacementOf(argument) is not null || Operands.Unwrapped(argument) is LocalReferenceExpression)))
            {
                refuse(argument, argument is StackallocExpression ? "this stackalloc span" : EscapeAnalyzer.Describe(argument),
                    "it is evaluated before the await and used after it");
            }
        }

        if(LosesConstruction(creation))
        {
            refuse(creation, $"this '{TypeDisplay.Mist(creation.Type)}'", "an entry of its initializer awaits");
        }

        void refuse(Expression at, string value, string reason)
        {
            diagnostics.ReportAtNodeTyped(BackendDiagnostics.StackValueAcrossAwait, at.Node, null, new NameValue(value), new EnumValue(reason));
        }
    }

    private static bool LosesConstruction(NewExpression creation)
    {
        var made = new LocalReferenceExpression(creation.Node, new LocalVariable("<constructed>", creation.Type));
        var slots = new LocalAssignmentSlots([made.Local], creation);
        var whole = slots.Required(new LocalStoragePath(made.Local));
        var lost = new HashSet<object>(ReferenceEqualityComparer.Instance);
        foreach(var entry in creation.Initializer)
        {
            if(UnitHoisting.AwaitsInPlace(entry.Value))
            {
                lost.UnionWith(whole.Count > 0 ? whole : [made.Local]);
            }

            if(entry.Member is FieldResult { Field: var field } found)
            {
                var written = new MemberAccessExpression(entry.Node, made, field.Name, field.Type, member: found);
                lost.ExceptWith(LocalStoragePath.Of(written) is { } path ? slots.Written(path) : []);
            }
            else if(lost.Count > 0)
            {
                return true;
            }
        }

        return lost.Count > 0;
    }

    private static bool NeedsRequiredConstruction(NewExpression creation)
    {
        return !(creation.Constructor?.AttributesList.Exists(attribute => HasName(attribute, SetsRequiredMembers)) ?? false)
            && InitializerHierarchy(creation).Any(type => type.AttributesList.Exists(attribute => HasName(attribute, RequiredMember)));
    }

    private static bool SuppliesRequiredMembers(NewExpression creation)
    {
        var supplied = creation.Initializer.Where(entry => !entry.IsTargetFailed && entry.Member is FieldResult or PropertyResult)
            .Select(entry => entry.MemberName).ToHashSet();
        return InitializerHierarchy(creation).All(type =>
            type.FieldsList.All(field => !field.AttributesList.Exists(attribute => HasName(attribute, RequiredMember)) || supplied.Contains(field.Name))
            && type.PropertiesList.All(property => !property.AttributesList.Exists(attribute => HasName(attribute, RequiredMember)) || supplied.Contains(property.Name)));
    }

    private static IEnumerable<ConcreteType> InitializerHierarchy(NewExpression creation)
    {
        for(var type = Defaultability.DeclarationOf(TypeNameEmitter.Closed(creation.Type)); type is not null;
            type = type.BaseType is { } parent ? Defaultability.DeclarationOf(parent) : null)
        {
            yield return type;
        }
    }

    private static bool AddsWithoutEnumerator(NewExpression creation)
    {
        return creation.Initializer.Any(entry => entry.Add is not null)
            && InitializerHierarchy(creation).ToList() is { Count: > 0 } declared
            && !declared.Exists(type => AbstractInheritance.Reached(SlotLift.Reached(type), interner: null).Any(reached =>
                reached.Definition.FullyQualifiedName == WellKnownTypes.IEnumerable.FullyQualifiedName
                || reached.Definition.FullyQualifiedName == "System.Collections.IEnumerable"));
    }

    private static bool HasName(AttributeData attribute, string name)
    {
        return attribute.AttributeType.FullyQualifiedName == name;
    }

    private static bool TrackedConstructor(NewExpression expression)
    {
        var tracked = expression.Constructor is { } selected
            ? ConstructionLowering.TracksConstructor(selected)
            : UsesImplicitStructConstructor(expression) && DefaultSynthesis.DeclarationWithDefault(expression.Type) is { } owner
                && !DefaultSynthesis.UsesSentinel(owner) && ConstructionLowering.TracksStructFields(owner);
        return tracked && ConstructorWitnesses.ForCreation(expression) is null && UnsafeReach.Construction(expression) is null;
    }

    private static bool UsesImplicitStructConstructor(NewExpression creation)
    {
        return creation.Constructor is null && creation.Arguments.Count == 0
            && Defaultability.DeclarationOf(TypeNameEmitter.Closed(creation.Type)) is StructType;
    }

    private static (string Target, string? Construction) EmitSequencedInitializer(NewExpression creation, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var evaluating = AtStatement(creation, writer, diagnostics);
        var target = TemporaryName();
        var construction = BeginSequencedInitializer(creation, target, writer, diagnostics);
        foreach(var entry in creation.Initializer)
        {
            EmitSequencedInitializerEntry(creation, entry, target, construction, writer, diagnostics);
        }

        return (target, SequencedInitializerConstruction(target, construction));
    }

    private static string? BeginSequencedInitializer(
        NewExpression creation, string target, CSharpWriter writer, DiagnosticBag diagnostics, bool useInitializerAccessor = true)
    {
        var needsAccessor = NeedsRequiredConstruction(creation);
        var accessor = needsAccessor && useInitializerAccessor && InitializerAccessors.Available && creation.Constructor?.DeclaringType is ConcreteType
            ? InitializerAccessors.Construct(creation) : null;
        string? construction = null;
        if(ConstructionLowering.TracksStructFields(creation.Type)
            && ((accessor is null && TrackedConstructor(creation)) || creation.Initializer.Any(ConstructorInitializers.UsesReceiverState)))
        {
            construction = TemporaryName();
            writer.WriteLine($"var {construction} = {ConstructionLowering.Runtime()}.Call.Create();");
        }

        writer.Write($"{TypeNameEmitter.EmitInferable(creation.Type)} {target} = ");
        if(needsAccessor && UsesImplicitStructConstructor(creation))
        {
            writer.Append("default");
        }
        else
        {
            EmitNew(creation, writer, diagnostics, construction, initialize: false, constructionAccessor: accessor);
        }

        writer.Append(";");
        writer.AppendLine();
        return construction;
    }

    private static string? SequencedInitializerConstruction(string target, string? construction)
    {
        return construction is null ? null : $"{ConstructionLowering.Runtime()}.Result({construction}, {target})";
    }

    private static void EmitSequencedInitializerEntry(
        NewExpression creation, ObjectInitializerAssignment entry, string target, string? construction,
        CSharpWriter writer, DiagnosticBag diagnostics, bool reflectInit = false)
    {
        using var evaluating = AtStatement(entry.Value, writer, diagnostics);
        using var hoisted = EmitHoisted(entry.Value, writer, diagnostics);
        var init = ReadonlySetters.InitializedBy(creation, entry);
        if(reflectInit)
        {
            var name = TemporaryName();
            var type = init is null && ConstructorInitializers.TrackedSetter(entry) is not null
                ? "var" : TypeNameEmitter.EmitInferable(InitializedSlot(entry) ?? entry.Value.Type);
            EmitStatementCall(entry.Value, () =>
            {
                var value = RenderInitialized(entry, diagnostics, construction, nativeInitSetter: init is not null);
                writer.WriteLine($"{type} {name} = {value};");
            }, writer);
            writer.WriteLine(InitializerWrites.Entry(creation, entry, target, name));
            return;
        }

        EmitStatementCall(entry.Value, () =>
        {
            var value = RenderInitialized(entry, diagnostics, construction, nativeInitSetter: init is not null);
            writer.WriteLine(InitializerAccessors.Entry(creation, entry, init, target, value));
        }, writer);
    }

    private static void EmitObjectInitializer(
        IReadOnlyList<ObjectInitializerAssignment> initializer, CSharpWriter writer, DiagnosticBag diagnostics, string? construction)
    {
        if(initializer.Count == 0)
        {
            return;
        }

        writer.Append(" { ");

        EmitList.Separated(initializer, ", ", writer, assignment =>
        {
            if(assignment.MemberName is { } member)
            {
                writer.Append($"{ConstructorInitializers.StoreName(assignment) ?? IdentifierSpelling.Of(member)} = ");
            }

            EmitInitializerValue(assignment, writer, diagnostics, construction);
        });

        writer.Append(" }");
    }

    /// <summary>
    /// The place an initializer entry's value enters: the member it assigns, or the parameter of the <c>Add</c> its
    /// element resolved to, or that parameter's element when <c>Add</c> collects its arguments one by one.
    /// </summary>
    internal static IMistType? InitializedSlot(ObjectInitializerAssignment entry)
    {
        if(entry.MemberName is not null || entry.Add is not { } add || entry.AddParameterTypes is not { Count: > 0 } parameterTypes)
        {
            return entry.TargetType;
        }

        return Collected([entry.Value], add.ParametersList, parameterTypes) is var (slot, element) && slot == 0 ? element : parameterTypes[0];
    }

    internal static string RenderInitialized(
        ObjectInitializerAssignment entry, DiagnosticBag diagnostics, string? construction = null, bool nativeInitSetter = false)
    {
        var scratch = new CSharpWriter();
        EmitInitializerValue(entry, scratch, diagnostics, construction, nativeInitSetter);
        return scratch.ToString();
    }

    private static void EmitInitializerValue(
        ObjectInitializerAssignment entry, CSharpWriter writer, DiagnosticBag diagnostics, string? construction, bool nativeInitSetter = false)
    {
        WithInlineArgumentClones(() =>
        {
            if(ConstructorInitializers.StoresOwner(entry) && (ConstructorInitializers.ComputedSetter(entry) is { } authored
                ? ConstructionLowering.SetterKey(authored) : ConstructorInitializers.ReceiverKey(entry)) is { } ownerKey)
            {
                EmitStagedOwner(entry.Value, entry.TargetType!, ownerKey, construction is null ? null : $"{construction}.ResultReference", writer, diagnostics);
            }
            else if(ConstructorInitializers.ComputedSetter(entry) is { } setter)
            {
                EmitInitializerSetterValue(entry, setter, writer, diagnostics, construction);
            }
            else if(ConstructorInitializers.TrackedSetter(entry) is not null)
            {
                if(nativeInitSetter && entry.Member is PropertyResult { Property: var property })
                {
                    EmitInitializerSetterValue(entry, property, writer, diagnostics, construction);
                }
                else if(construction is not null && ConstructorInitializers.ReceiverKey(entry) is { } key)
                {
                    writer.Append($"{construction}.InitializeProperty(");
                    EmitConstructionValue(entry.Value, entry.TargetType!, writer, diagnostics);
                    writer.Append($", {key})");
                }
                else
                {
                    EmitConstructionValue(entry.Value, entry.TargetType!, writer, diagnostics);
                }
            }
            else
            {
                var slot = InitializedSlot(entry);
                var bound = entry is { MemberName: null, Add: { ParametersList: [var taking, ..] } add } ? DynamicOperands.TypeInGeneric(entry.Value, taking, slot, add) : null;
                writer.Append(bound is null ? "" : $"({bound})(");
                EmitArgumentHandoff(entry.Value, slot, "", () => EmitEntering(entry.Value, slot, writer, diagnostics), writer);
                writer.Append(bound is null ? "" : ")");
            }
        });
    }

    private static void EmitInitializerSetterValue(
        ObjectInitializerAssignment entry, Property setter, CSharpWriter writer, DiagnosticBag diagnostics, string? construction)
    {
        var runtime = ConstructionLowering.Runtime();
        var withReceiver = construction is not null && ConstructionLowering.TracksSetterReceiver(setter);
        writer.Append(withReceiver ? $"{construction}.InitializeSetter(" : $"{runtime}.StageSetter(");
        EmitConstructionValue(entry.Value, entry.TargetType!, writer, diagnostics);
        writer.Append($", {ConstructionLowering.SetterKey(setter)}{(withReceiver ? ")" : ", true, out _)")}");
    }
}