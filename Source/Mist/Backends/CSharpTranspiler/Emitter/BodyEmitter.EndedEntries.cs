using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// An initializer entry that overwrites what the constructor stored ends that value once the store is made. A C# object
/// initializer has no place for the release, so each entry becomes a call that stores into the made object by reference,
/// in the entries' order, through a lambda that captures nothing so no value outlives its entry.
/// </summary>
internal static partial class BodyEmitter
{
    private static bool EndsEntries(NewExpression creation)
    {
        return creation.Initializer.Any(entry => LifetimeLowering.Active.Overwrite(entry) is not null)
            && creation.Initializer.All(entry => entry is { Add: null, IsTargetFailed: false, MemberName: not null, Member: FieldResult or PropertyResult })
            && !AnonymousReach.Mentions(creation.Type);
    }

    private static void OpenEndedEntries(NewExpression creation, CSharpWriter writer)
    {
        _ = LifetimeLowering.Replacing(null);

        foreach(var _ in creation.Initializer)
        {
            writer.Append("MistOwnership.Initialized(");
        }
    }

    private static void CloseEndedEntries(NewExpression creation, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var made = TypeNameEmitter.Emit(creation.Type);

        foreach(var entry in creation.Initializer)
        {
            var type = TypeSubstitution.ForReceiver(creation.Type as ConstructedType).Apply(EntryType(entry), interner: null);
            var target = TemporaryName();
            var value = TemporaryName();
            var member = $"{target}.{IdentifierSpelling.Of(entry.MemberName!)}";

            writer.Append(", ");
            EmitExpression(entry.Value, writer, diagnostics);
            writer.Append($", static (ref {made} {target}, {TypeNameEmitter.Emit(type)} {value}) => ");

            if(LifetimeLowering.Active.Overwrite(entry) is { } guard && entry.Member is PropertyResult)
            {
                var old = TemporaryName();
                var ending = DropInsertion.EndChain(old, type, blocking: true);
                writer.Append($"{{ var {old} = {member}; {member} = {value}; {(guard is EndGuard.Null ? $"if ({old} is not null) {{ {ending} }}" : ending)} }})");
            }
            else if(LifetimeLowering.Active.Overwrite(entry) is not null)
            {
                var old = TemporaryName();
                writer.Append($"MistOwnership.Replaced(ref {member}, {value}, static {old} => {{ {DropInsertion.EndChain(old, type, blocking: true)} }}))");
            }
            else
            {
                writer.Append($"{member} = {value})");
            }
        }
    }

    private static IMistType EntryType(ObjectInitializerAssignment entry)
    {
        return entry.Member switch
        {
            FieldResult { Field: var field } => field.Type,
            PropertyResult { Property: var property } => property.Type,
            _ => entry.Value.Type,
        };
    }
}