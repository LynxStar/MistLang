using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    internal static bool CanSequenceInitializer(NewExpression creation)
    {
        return !AsyncConstruction.Applies(creation.Constructor)
            && !HasRequiredMembers(creation.Type)
            && (InitializerAccessors.Available
                || creation.Initializer.All(entry => entry.Member is not PropertyResult { Property.Setter.IsInit: true }));
    }

    private static bool HasRequiredMembers(IMistType type)
    {
        return Defaultability.DeclarationOf(TypeNameEmitter.Closed(type)) is { } declaration
            && (declaration.AttributesList.Exists(attribute =>
                attribute.AttributeType.FullyQualifiedName == "System.Runtime.CompilerServices.RequiredMemberAttribute")
                || (declaration.BaseType is { } baseType && HasRequiredMembers(baseType)));
    }

    private static string EmitSequencedInitializer(NewExpression creation, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        using var evaluating = AtStatement(creation, writer, diagnostics);
        var target = TemporaryName();
        writer.Write($"{TypeNameEmitter.EmitInferable(creation.Type)} {target} = ");
        EmitNew(creation, writer, diagnostics, initialize: false);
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