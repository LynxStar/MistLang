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

    public static void Emit(
        EnumType type, EnumMember member, IReadOnlySet<MemberAccessExpression> inlined, IReadOnlySet<EnumType> group, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var name = IdentifierSpelling.Of(type.Name);
        var field = $"{TypeNameEmitter.Emit(type)}.{EnumMemberSpelling.Of(type, member.Name)}";
        var busy = IdentifierSpelling.Generated(member.Name, "Busy");
        var isRepeatable = EnumMemberDemand.IsRepeatable(member);

        if(!isRepeatable)
        {
            writer.WriteLine($"[{TypeNames.Attribute("System.ThreadStatic")}] private static bool {busy};");
        }

        writer.WriteLine($"internal static {name} {Maker(member)}()");
        using(writer.Block())
        {
            if(isRepeatable)
            {
                writer.WriteLine($"if({field} is not null) return {field};");
                emitMade();
                return;
            }

            writer.WriteLine($"if({field} is not null || {busy}) return {field}!;");
            var ahead = EnumMemberDemand.Ahead(member, type, group);
            foreach(var other in ahead)
            {
                writer.WriteLine($"{TypeNames.Of("System.Runtime.CompilerServices.RuntimeHelpers")}.RunClassConstructor(typeof({TypeNameEmitter.Emit(other)}).TypeHandle);");
            }

            if(ahead.Count > 0)
            {
                writer.WriteLine($"if({field} is not null) return {field};");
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
        }

        void emitMade()
        {
            var made = IdentifierSpelling.Generated("made", "");
            writer.Write($"var {made} = new {name}(");
            BodyEmitter.EmitEnumValue(member.Value!, type.UnderlyingType, inlined, group, writer, diagnostics);
            writer.Append(");");
            writer.AppendLine();
            writer.WriteLine($"return {TypeNames.Of("System.Threading.Interlocked")}.CompareExchange(ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {field}), {made}, null!) ?? {made};");
        }
    }

    private static string Maker(EnumMember member)
    {
        return IdentifierSpelling.Generated(member.Name, "Made");
    }
}