using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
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
                || creation.Initializer.All(entry => entry.Member is not PropertyResult { Property.Setter.IsInit: true }));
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

    private static bool HasName(AttributeData attribute, string name)
    {
        return attribute.AttributeType.FullyQualifiedName == name;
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
        var init = InitSetter(entry);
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
            var assignment = init is null
                ? UnsafeReach.InitializerEntry(creation, entry, target, value)
                : InitializerAccessors.Set(creation, init, target, value);
            writer.WriteLine(assignment);
        }, writer);
    }

    private static Property? InitSetter(ObjectInitializerAssignment entry)
    {
        return entry.Member is PropertyResult { Property: { Setter.IsInit: true } property } ? property : null;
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
                writer.Append($"{ConstructorInitializers.TrackedSetter(assignment) ?? IdentifierSpelling.Of(member)} = ");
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
            if(ConstructorInitializers.ComputedSetter(entry) is { } setter)
            {
                EmitInitializerSetterValue(entry, setter, writer, diagnostics, construction);
            }
            else if(ConstructorInitializers.TrackedSetter(entry) is not null)
            {
                if(nativeInitSetter && entry.Member is PropertyResult { Property: var property })
                {
                    EmitInitializerSetterValue(entry, property, writer, diagnostics, construction);
                }
                else if(construction is not null && ConstructorInitializers.StructProperty(entry) is { } stored)
                {
                    writer.Append($"{construction}.InitializeProperty(");
                    EmitConstructionValue(entry.Value, entry.TargetType!, writer, diagnostics);
                    writer.Append($", {ConstructionLowering.PropertyKey(stored)})");
                }
                else
                {
                    EmitConstructionValue(entry.Value, entry.TargetType!, writer, diagnostics);
                }
            }
            else
            {
                EmitEntering(entry.Value, InitializedSlot(entry), writer, diagnostics);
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