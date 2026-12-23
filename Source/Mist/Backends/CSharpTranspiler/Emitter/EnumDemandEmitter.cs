using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The method that makes one variant of an enum in an <see cref="EnumMemberDemand"/> group. It puts the variant
/// in the readonly field itself, before that field's initializer runs, so any code that reads the field while the
/// initializers are unfinished sees the variant it was handed. The exchange keeps one variant when the target
/// lets a second thread past an unfinished initializer, or when making it asked for it again.
/// </summary>
internal static class EnumDemandEmitter
{
    public static string Call(EnumType type, EnumMember member)
    {
        return $"{TypeNameEmitter.Emit(type)}.{Maker(member)}()";
    }

    public static void EmitState(EnumType type, EnumMemberDemand demand, CSharpWriter writer)
    {
        var members = type.MembersList.FindAll(member => member.Value is not null);
        var flags = members.SelectMany(member => Flags(member, demand)).ToList();

        if(flags.Count == 0)
        {
            return;
        }

        // Nested because touching the enum itself would run its initializer. Whether a value must wait is told
        // from the flags alone, and only a value that must reads the field, so no other enum starts early.
        writer.WriteBlankLine();
        writer.WriteLine($"internal static class {Holder}");
        using(writer.Block())
        {
            foreach(var flag in flags)
            {
                writer.WriteLine($"[{TypeNames.Attribute("System.ThreadStatic")}] internal static bool {flag};");
            }

            foreach(var member in members.Where(member => demand.Waiting(member).Count > 0))
            {
                writer.WriteBlankLine();
                EmitBlocks(type, member, demand, writer);
            }
        }
    }

    private static void EmitBlocks(EnumType type, EnumMember member, EnumMemberDemand demand, CSharpWriter writer)
    {
        var blockers = demand.Blockers(member);

        writer.WriteLine($"internal static bool {IdentifierSpelling.Generated(member.Name, "Blocks")}({Walk} {Walked})");
        using(writer.Block())
        {
            writer.WriteLine($"if({string.Join(" || ", Flags(member, demand))}) return {Field(type, member)} is null;");
            writer.WriteLine(blockers.Count == 0
                ? "return false;"
                : $"return {Walked}.Add(\"{Field(type, member)}\") && ({string.Join(" || ", blockers.Select(blocker => Blocks(blocker, demand)))});");
        }
    }

    public static void Emit(
        EnumType type, EnumMember member, IReadOnlySet<MemberAccessExpression> inlined, EnumMemberDemand demand, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var name = IdentifierSpelling.Of(type.Name);
        var field = Field(type, member);
        var busy = Flag(type, member, "Busy");
        var isRepeatable = demand.IsRepeatable(member);
        var waiting = demand.Waiting(member);
        var kept = IdentifierSpelling.Generated("kept", "");

        writer.WriteLine($"internal static {name} {Maker(member)}()");
        using(writer.Block())
        {
            if(isRepeatable)
            {
                writer.WriteLine($"if({field} is not null) return {field};");
                emitWait();
                emitMade();
                emitReleased();
                return;
            }

            writer.WriteLine($"if({field} is not null || {busy}) return {field}!;");
            var ahead = demand.Ahead(member);
            foreach(var other in ahead)
            {
                writer.WriteLine($"{TypeNames.Of("System.Runtime.CompilerServices.RuntimeHelpers")}.RunClassConstructor(typeof({TypeNameEmitter.Emit(other)}).TypeHandle);");
            }

            emitWait();

            if(ahead.Count > 0 || demand.Blockers(member).Any(blocker => !ReferenceEquals(declaring(blocker), type)))
            {
                writer.WriteLine($"if({field} is not null) return {field};");
            }

            if(waiting.Count > 0)
            {
                writer.WriteLine($"{name} {kept};");
            }

            writer.WriteLine($"{busy} = true;");
            writer.WriteLine("try");
            using(writer.Block())
            {
                emitMade();
            }

            writer.WriteLine("finally");
            using(writer.Block())
            {
                writer.WriteLine($"{busy} = false;");
            }

            emitReleased();
        }

        void emitWait()
        {
            if(demand.Blockers(member) is not { Count: > 0 } blockers)
            {
                return;
            }

            writer.WriteLine($"var {Walked} = new {Walk}();");
            writer.WriteLine($"if({string.Join(" || ", blockers.Select(isUnset))})");
            using(writer.Block())
            {
                writer.WriteLine($"{Flag(type, member, "Waits")} = true;");
                writer.WriteLine($"return {field}!;");
            }
        }

        string isUnset(EnumMember blocker)
        {
            var (isNull, blocks) = ($"{Field(declaring(blocker), blocker)} is null", Blocks(blocker, demand));
            return ReferenceEquals(declaring(blocker), type) ? $"({isNull} && {blocks})" : $"({blocks} && {isNull})";
        }

        void emitMade()
        {
            var made = IdentifierSpelling.Generated("made", "");
            writer.Write($"var {made} = new {name}(");
            BodyEmitter.EmitEnumValue(member.Value!, type.UnderlyingType, inlined, demand, writer, diagnostics);
            writer.Append(");");
            writer.AppendLine();
            var exchanged = $"{TypeNames.Of("System.Threading.Interlocked")}.CompareExchange(ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {field}), {made}, null!) ?? {made}";
            writer.WriteLine(waiting.Count == 0 ? $"return {exchanged};" : $"{(isRepeatable ? "var " : "")}{kept} = {exchanged};");
        }

        void emitReleased()
        {
            if(waiting.Count == 0)
            {
                return;
            }

            foreach(var waits in waiting)
            {
                var flag = Flag(declaring(waits), waits, "Waits");
                writer.WriteLine($"if({flag})");
                using(writer.Block())
                {
                    writer.WriteLine($"{flag} = false;");
                    writer.WriteLine($"_ = {Call(declaring(waits), waits)};");
                }
            }

            writer.WriteLine($"return {kept};");
        }

        EnumType declaring(EnumMember other)
        {
            return demand.DeclaringOf(other);
        }
    }

    private static IEnumerable<string> Flags(EnumMember member, EnumMemberDemand demand)
    {
        if(!demand.IsRepeatable(member))
        {
            yield return IdentifierSpelling.Generated(member.Name, "Busy");
        }

        if(demand.Blockers(member).Count > 0)
        {
            yield return IdentifierSpelling.Generated(member.Name, "Waits");
        }
    }

    private static string Blocks(EnumMember member, EnumMemberDemand demand)
    {
        return $"{State(demand.DeclaringOf(member))}.{IdentifierSpelling.Generated(member.Name, "Blocks")}({Walked})";
    }

    private static string Flag(EnumType type, EnumMember member, string suffix)
    {
        return $"{State(type)}.{IdentifierSpelling.Generated(member.Name, suffix)}";
    }

    private static string State(EnumType type)
    {
        return $"{TypeNameEmitter.Emit(type)}.{Holder}";
    }

    private static string Field(EnumType type, EnumMember member)
    {
        return $"{TypeNameEmitter.Emit(type)}.{EnumMemberSpelling.Of(type, member.Name)}";
    }

    private static string Maker(EnumMember member)
    {
        return IdentifierSpelling.Generated(member.Name, "Made");
    }

    private static readonly string Walk = $"{TypeNames.Of("System.Collections.Generic.HashSet")}<string>";

    private static readonly string Walked = IdentifierSpelling.Generated("walked", "");

    private static readonly string Holder = IdentifierSpelling.Generated("", "Demand");
}