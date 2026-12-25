using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private static void EmitForEach(ForEachStatement loop, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var located = AsyncStructReceiver.NeedsCell(loop.GetEnumerator) ? loop.GetEnumerator : loop.MoveNext;
        if(AsyncStructReceiver.NeedsCell(located))
        {
            AsyncLentLocations.Refuse(located!, loop.Collection.Node, "foreach cannot supply a storage cell to its implicit member call", diagnostics);
            return;
        }

        var conversion = loop.ElementConversion;
        var yielded = conversion is null ? EnumerableElement.OfLoop(loop.Collection.Type) : null;
        var enters = yielded is not null && EnteringRead(loop.Variable, yielded, loop.Variable.Type, "") is not null;
        var copy = BoxedTuples.CopiesBinding(loop.Variable);
        var writable = LendingConvention.Located(loop.Variable.Type);
        var name = LocalNames.Identifier(loop.Variable);
        var element = conversion is not null ? $"__element{conversion.Node.Span.Start}" : enters ? TemporaryName() : name;
        if(conversion is null && !enters && (copy || writable))
        {
            element = $"ǀ{TemporaryName()}";
        }

        EvaluateAhead(loop.Captures, writer, diagnostics);
        using var apart = EvaluateApart(loop.Collection, writer, diagnostics);

        var elementType = conversion?.Operand.Type ?? (enters ? yielded! : loop.Variable.Type);
        var opened = DynamicOperands.Is(loop.Collection) && (UnknownEntries.IsTuple(elementType) || UnknownUnions.ReadingView(elementType) is not null) ? TemporaryName() : null;

        using(EmitHoisted(loop.Collection, writer, diagnostics))
        {
            writer.Write($"foreach ({(opened is null ? TypeNameEmitter.EmitInferable(elementType) : TypeNameEmitter.Dynamic)} {opened ?? element} in ");
            EmitLoopSource(loop.Collection, writer, diagnostics);
            writer.Append(")");
            writer.AppendLine();
        }

        using(writer.Block())
        {
            if(opened is not null)
            {
                writer.WriteLine($"{TypeNameEmitter.EmitInferable(elementType)} {element} = {UnknownEntries.Read(opened, elementType)};");
            }

            if(conversion is not null)
            {
                writer.WriteLine($"{TypeNameEmitter.EmitInferable(loop.Variable.Type)} {name} = {ConvertedRead(conversion, element, diagnostics)};");
            }
            else if(enters)
            {
                writer.WriteLine($"{TypeNameEmitter.EmitInferable(loop.Variable.Type)} {name} = {EnteringRead(loop.Variable, yielded!, loop.Variable.Type, element)};");
            }
            else if(copy)
            {
                writer.WriteLine($"{TypeNameEmitter.EmitInferable(loop.Variable.Type)} {name} = {BoxedTuples.Copy(loop.Variable.Type, element, null, preserveDefault: true)};");
            }
            else if(writable)
            {
                writer.WriteLine($"{TypeNameEmitter.EmitInferable(loop.Variable.Type)} {name} = {element};");
            }

            CapturedReceivers.EmitBinding(loop.Variable, name, writer);
            LocalNames.EmitBoundCell(loop.Variable, writer);
            EmitBlock(loop.Body, writer, diagnostics);
        }
    }

    /// <summary>
    /// Writes each flag as a constant, not by its member's name: C# refuses a name marked
    /// <see cref="ObsoleteAttribute"/> as an error, and the program never wrote that name.
    /// </summary>
    private static void EmitLoopSource(Expression collection, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(EnumerableElement.FlagsOf(collection.Type) is not { } flags)
        {
            EmitExpression(collection, writer, diagnostics);
            return;
        }

        var type = TypeNameEmitter.Emit(Ancestry.Unwrap(collection.Type));
        var members = string.Join(", ", FlagSet.FlagMembers(flags).Select(member => flags.Packing is null
            ? $"({type})({EmitLiteral((LiteralExpression)member.Value!)})"
            : $"{type}.{EnumMemberSpelling.Of(flags, member.Name)}"));
        var zero = flags.Packing is null ? "0" : $"default({type})";
        var held = TemporaryName();
        var flag = TemporaryName();

        writer.Append("((");
        EmitExpression(collection, writer, diagnostics);
        writer.Append($") switch {{ var {held} => {TypeNames.Of("System.Array")}.FindAll(new {type}[] {{ {members} }}, {flag} => ({held} & {flag}) != {zero}) }})");
    }
}