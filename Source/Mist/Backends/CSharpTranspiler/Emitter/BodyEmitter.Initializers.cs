using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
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

    private static string EmitSequencedInitializer(NewExpression creation, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var evaluating = AtStatement(creation, writer, diagnostics);
        var target = TemporaryName();
        writer.Write($"{TypeNameEmitter.EmitInferable(creation.Type)} {target} = ");
        var needsAccessor = NeedsRequiredConstruction(creation);
        if(needsAccessor && UsesImplicitStructConstructor(creation))
        {
            writer.Append("default");
        }
        else
        {
            var accessor = needsAccessor ? InitializerAccessors.Construct(creation) : null;
            EmitNew(creation, writer, diagnostics, initialize: false, constructionAccessor: accessor);
        }

        writer.Append(";");
        writer.AppendLine();

        foreach(var entry in creation.Initializer)
        {
            using var entryEvaluation = AtStatement(entry.Value, writer, diagnostics);
            using var hoisted = EmitHoisted(entry.Value, writer, diagnostics);
            var value = RenderInitialized(entry, diagnostics);
            var assignment = entry.Member is PropertyResult { Property: { Setter.IsInit: true } property }
                ? InitializerAccessors.Set(creation, property, target, value)
                : UnsafeReach.InitializerEntry(creation, entry, target, value);
            writer.WriteLine(assignment);
        }

        return target;
    }
}