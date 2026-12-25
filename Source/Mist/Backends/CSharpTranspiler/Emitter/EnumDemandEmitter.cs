using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The method that makes the value of one variant of an enum in an <see cref="EnumMemberDemand"/> group. It puts the
/// value in the readonly field itself, before that field's initializer runs, so any code that reads the field while the
/// initializers are unfinished sees the value it was handed. The exchange keeps one value when the target
/// lets a second thread past an unfinished initializer, or when making it asked for it again.
/// </summary>
internal static class EnumDemandEmitter
{
    public static EnumDemandGroups Groups { get; } = new(NativeEnum.Holds);

    public static string Call(EnumType type, EnumMember member)
    {
        return $"{TypeNameEmitter.EmitNamed(type)}.{Maker(member)}()";
    }

    public static string? Read(EnumMember member, EnumMemberDemand demand)
    {
        return Making(member, demand) is null ? null : $"{TypeNameEmitter.EmitNamed(demand.DeclaringOf(member))}.{Taking(member)}()";
    }

    public static string? Making(EnumMember member, EnumMemberDemand demand)
    {
        return demand.Declares(member) && demand.Waits is not null ? $"{TypeNameEmitter.EmitNamed(demand.DeclaringOf(member))}.{Maker(member)}(true)"
            : demand.IsMadeWhereRead(member) ? Call(demand.DeclaringOf(member), member)
            : null;
    }

    public static string? AwaitedRead(EnumType type, EnumMember member)
    {
        return Groups.MayBeLeftUnset(type, member) ? $"{TypeNameEmitter.EmitNamed(type)}.{Reading(member)}()" : null;
    }

    public static string? AwaitedHeld(EnumType type, EnumMember member)
    {
        return Groups.MayBeLeftUnset(type, member) ? $"{TypeNameEmitter.EmitNamed(type)}.{Awaiting(member)}()" : null;
    }

    public static void EmitState(EnumType type, EnumMemberDemand demand, CSharpWriter writer)
    {
        var members = type.MembersList.FindAll(member => member.Value is not null);
        var flags = members.SelectMany(member => Flags(member, demand)).ToList();

        if(demand.Waits is not null && ReferenceEquals(type, Shared(demand)))
        {
            flags.AddRange([Waited, Passed]);
        }

        if(flags.Count == 0 && demand.Waits is null)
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

            foreach(var member in members.Where(member => demand.Waits?.CanWait(member) == true))
            {
                writer.WriteLine($"internal static volatile {TypeNames.Of("System.Action")}? {IdentifierSpelling.Generated(member.Name, "Left")};");
                writer.WriteLine($"internal static volatile bool {IdentifierSpelling.Generated(member.Name, "Released")};");
            }

            if(demand.Waits is not { } waits)
            {
                return;
            }

            if(ReferenceEquals(type, Shared(demand)))
            {
                writer.WriteLine($"[{TypeNames.Attribute("System.ThreadStatic")}] internal static {TypeNames.Of("System.Action")}? {First};");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"internal static void {Start}()");
            using(writer.Block())
            {
                EmitStarted(type, writer);
            }

            foreach(var member in members.Where(member => waits.Waiting(member).Count > 0 || waits.IsLookedUp(member, type)))
            {
                writer.WriteBlankLine();
                EmitBlocks(type, member, demand, waits, writer);
            }

            if(waits.Lookers(type) is { Count: > 0 } lookers)
            {
                writer.WriteBlankLine();
                writer.WriteLine($"internal static bool {IdentifierSpelling.Generated("", "Blocks")}({Walk} {Walked})");
                using(writer.Block())
                {
                    var unset = waits.Unset(type).Select(member => IsBlocked(member, demand));
                    writer.WriteLine($"return {Walked}.Add(\"{TypeNameEmitter.Emit(type)}\") && ({string.Join(" || ", unset)});");
                }

                writer.WriteBlankLine();
                writer.WriteLine($"internal static void {Release}()");
                using(writer.Block())
                {
                    EmitReleased(lookers, demand, writer);
                }
            }
        }
    }

    private static void EmitBlocks(EnumType type, EnumMember member, EnumMemberDemand demand, EnumMemberWaits waits, CSharpWriter writer)
    {
        var certain = waits.Blockers(member).Where(blocker => blocker.Kind != EnumReadKind.Possible).Select(blocker => Stops(blocker, demand));
        var possible = Possible(member, waits).Select(blocker => Blocks(blocker, demand)).Concat(waits.Lookups(member).Select(Blocks)).ToList();
        var blocked = possible.Count == 0 ? certain : certain.Append($"({Group(demand, Waited)} && ({string.Join(" || ", possible)}) && {Field(type, member)} is null)");

        writer.WriteLine($"internal static bool {IdentifierSpelling.Generated(member.Name, "Blocks")}({Walk} {Walked})");
        using(writer.Block())
        {
            if(!demand.IsRepeatable(member))
            {
                writer.WriteLine($"if({IdentifierSpelling.Generated(member.Name, "Busy")}) return {Field(type, member)} is null;");
            }

            writer.WriteLine(waits.CanWait(member) ? $"return {Walked}.Add(\"{Field(type, member)}\") && ({string.Join(" || ", blocked)});" : "return false;");
        }
    }

    public static void Emit(
        EnumType type, EnumMember member, IReadOnlySet<MemberAccessExpression> inlined, EnumMemberDemand demand, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var name = EnumEmitter.HeldType(type);
        var field = Field(type, member);
        var busy = Flag(type, member, "Busy");
        var isRepeatable = demand.IsRepeatable(member);
        var waits = demand.Waits;
        var waiting = waits?.Waiting(member) ?? [];
        var isLookedUp = waits?.IsLookedUp(member, type) == true;
        var isAwaited = waiting.Count > 0 || isLookedUp;
        var ahead = isRepeatable ? [] : demand.Ahead(member);
        var kept = IdentifierSpelling.Generated("kept", "");
        var left = waits?.CanWait(member) == true ? Flag(type, member, "Left") : null;

        if(Making(member, demand) is { } making)
        {
            EmitVariant(type, member, Taking(member), making, writer);
        }

        if(left is not null)
        {
            EmitVariant(type, member, Reading(member), $"{Awaiting(member)}()", writer);
            writer.WriteLine($"internal static {name} {Awaiting(member)}()");
            using(writer.Block())
            {
                writer.WriteLine($"if({left} is null || {Flag(type, member, "Waits")}) return {field}!;");
                emitAwaited();
                writer.WriteLine($"return {Call(type, member)};");
            }

            writer.WriteBlankLine();
        }

        writer.WriteLine($"internal static {name} {Maker(member)}({(waits is null ? "" : $"bool {Reads} = false")})");
        using(writer.Block())
        {
            emitUnset();

            if(left is not null && !demand.IsMadeWhereRead(member))
            {
                writer.WriteLine($"if({Reads} && {left} is not null && !{Flag(type, member, "Waits")})");
                using(writer.Block())
                {
                    emitAwaited();
                }
            }

            if(waits is null)
            {
                emitValue();
                return;
            }

            writer.WriteLine($"var {Outer} = {Group(demand, First)};");
            writer.WriteLine($"{Group(demand, First)} ??= {State(type)}.{Start};");
            writer.WriteLine("try");
            using(writer.Block())
            {
                emitValue();
            }

            writer.WriteLine("finally");
            using(writer.Block())
            {
                writer.WriteLine($"{Group(demand, First)} = {Outer};");
            }
        }

        void emitValue()
        {
            emitWait();

            foreach(var other in ahead)
            {
                EmitStarted(other, writer);
            }

            if(ahead.Count > 0)
            {
                emitWait();
            }

            if(ahead.Count > 0 || waits?.CanWait(member) == true)
            {
                writer.WriteLine($"if({field} is not null) return {field};");
            }

            if(isRepeatable)
            {
                emitMade();
                emitReleased();
                return;
            }

            if(isAwaited)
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

        void emitAwaited()
        {
            writer.WriteLine("try");
            using(writer.Block())
            {
                writer.WriteLine($"{left}();");
            }

            writer.WriteLine($"catch({TypeNames.Of("System.TypeInitializationException")}) when(!{Flag(type, member, "Released")} || {field} is not null)");
            using(writer.Block())
            {
            }
        }

        void emitUnset()
        {
            var isLeft = waits is not null && !demand.IsMadeWhereRead(member) ? $"({Reads} && !{Group(demand, Waited)}{(left is null ? "" : $" && {left} is null")})" : null;

            if(waits is null || (isRepeatable && isLeft is null))
            {
                writer.WriteLine(isRepeatable ? $"if({field} is not null) return {field};" : $"if({field} is not null || {busy}) return {field}!;");
                return;
            }

            writer.WriteLine($"if({field} is not null) return {field};");
            writer.WriteLine($"if({string.Join(" || ", new[] { isRepeatable ? null : busy, isLeft }.OfType<string>())})");
            using(writer.Block())
            {
                var failure = $"throw new {TypeNames.Of("System.InvalidOperationException")}(\"{type.Name}.{member.Name} is read while its value is being computed.\");";
                writer.WriteLine($"if({Reads} && {Group(demand, Waited)}) {failure}");
                writer.WriteLine($"if({Reads}) {Group(demand, Passed)} = true;");
                writer.WriteLine($"return {field}!;");
            }
        }

        void emitWait()
        {
            if(waits?.CanWait(member) != true)
            {
                return;
            }

            var certain = waits.Blockers(member).Where(blocker => blocker.Kind != EnumReadKind.Possible).Select(blocker => isUnset(blocker.Member, Stops(blocker, demand))).ToList();
            var possible = string.Join(" || ", Possible(member, waits).Select(blocker => isUnset(blocker, Blocks(blocker, demand))).Concat(waits.Lookups(member).Select(Blocks)));

            writer.WriteLine($"if(!{Reads} && {(certain.Count == 0 ? Group(demand, Waited) : $"!{Group(demand, Passed)}")})");
            using(writer.Block())
            {
                writer.WriteLine($"var {Walked} = new {Walk} {{ \"{field}\" }};");
                writer.WriteLine($"{Flag(type, member, "Waits")} = true;");
                writer.WriteLine($"if({string.Join(" || ", possible.Length == 0 ? certain : certain.Count == 0 ? [possible] : certain.Append($"({Group(demand, Waited)} && ({possible}))"))})");
                using(writer.Block())
                {
                    writer.WriteLine($"{Group(demand, Waited)} = true;");
                    writer.WriteLine($"{Flag(type, member, "Released")} = false;");
                    writer.WriteLine($"{left} = {Group(demand, First)};");
                    writer.WriteLine($"return {field}!;");
                }

                writer.WriteLine($"{Flag(type, member, "Waits")} = false;");
            }
        }

        string isUnset(EnumMember blocker, string blocks)
        {
            var isNull = $"{Field(demand.DeclaringOf(blocker), blocker)} is null";
            return ReferenceEquals(demand.DeclaringOf(blocker), type) ? $"({isNull} && {blocks})" : $"({blocks} && {isNull})";
        }

        void emitMade()
        {
            var made = IdentifierSpelling.Generated("made", "");
            writer.Write($"var {made} = new {name}(");
            BodyEmitter.EmitEnumValue(member.Value!, type.UnderlyingType, inlined, demand, writer, diagnostics);
            writer.Append(");");
            writer.AppendLine();
            var exchanged = $"{TypeNames.Of("System.Threading.Interlocked")}.CompareExchange(ref {TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {field}), {made}, null!) ?? {made}";
            writer.WriteLine(isAwaited ? $"{(isRepeatable ? "var " : "")}{kept} = {exchanged};" : $"return {exchanged};");
        }

        void emitReleased()
        {
            if(!isAwaited)
            {
                return;
            }

            EmitReleased(waiting, demand, writer);

            if(isLookedUp)
            {
                writer.WriteLine($"{State(type)}.{Release}();");
            }

            writer.WriteLine($"return {kept};");
        }
    }

    // The variant is known without its value, which is made first all the same: reading one initializes its enum.
    private static void EmitVariant(EnumType type, EnumMember member, string reader, string made, CSharpWriter writer)
    {
        writer.WriteLine($"internal static {IdentifierSpelling.Of(type.Name)} {reader}()");
        using(writer.Block())
        {
            writer.WriteLine($"if({Field(type, member)} is null) _ = {made};");
            writer.WriteLine($"return {EnumMemberSpelling.Of(type, member.Name)};");
        }

        writer.WriteBlankLine();
    }

    private static void EmitReleased(IReadOnlyList<EnumMember> waiting, EnumMemberDemand demand, CSharpWriter writer)
    {
        foreach(var waits in waiting)
        {
            var flag = Flag(demand.DeclaringOf(waits), waits, "Waits");
            writer.WriteLine($"if({flag})");
            using(writer.Block())
            {
                writer.WriteLine($"{flag} = false;");
                writer.WriteLine($"{Flag(demand.DeclaringOf(waits), waits, "Released")} = true;");
                writer.WriteLine($"_ = {Call(demand.DeclaringOf(waits), waits)};");
            }
        }
    }

    private static void EmitStarted(EnumType type, CSharpWriter writer)
    {
        writer.WriteLine($"{TypeNames.Of("System.Runtime.CompilerServices.RuntimeHelpers")}.RunClassConstructor(typeof({TypeNameEmitter.EmitNamed(type)}).TypeHandle);");
    }

    private static IEnumerable<string> Flags(EnumMember member, EnumMemberDemand demand)
    {
        if(!demand.IsRepeatable(member))
        {
            yield return IdentifierSpelling.Generated(member.Name, "Busy");
        }

        if(demand.Waits?.CanWait(member) == true)
        {
            yield return IdentifierSpelling.Generated(member.Name, "Waits");
        }
    }

    private static IEnumerable<EnumMember> Possible(EnumMember member, EnumMemberWaits waits)
    {
        return waits.Blockers(member).Where(blocker => blocker.Kind == EnumReadKind.Possible).Select(blocker => blocker.Member);
    }

    private static string Stops(EnumBlocker blocker, EnumMemberDemand demand)
    {
        var blocks = Blocks(blocker.Member, demand);
        return blocker.Kind == EnumReadKind.Kept && !demand.IsRepeatable(blocker.Member)
            ? $"(({Group(demand, Waited)} || !{Flag(demand.DeclaringOf(blocker.Member), blocker.Member, "Busy")}) && {blocks})"
            : blocks;
    }

    private static string IsBlocked(EnumMember member, EnumMemberDemand demand)
    {
        return $"({Blocks(member, demand)} && {Field(demand.DeclaringOf(member), member)} is null)";
    }

    private static string Blocks(EnumMember member, EnumMemberDemand demand)
    {
        return $"{State(demand.DeclaringOf(member))}.{IdentifierSpelling.Generated(member.Name, "Blocks")}({Walked})";
    }

    private static string Blocks(EnumType looked)
    {
        return $"{State(looked)}.{IdentifierSpelling.Generated("", "Blocks")}({Walked})";
    }

    private static string Group(EnumMemberDemand demand, string flag)
    {
        return $"{State(Shared(demand))}.{flag}";
    }

    private static EnumType Shared(EnumMemberDemand demand)
    {
        return demand.Enums.MinBy(type => type.FullyQualifiedName, StringComparer.Ordinal)!;
    }

    private static string Flag(EnumType type, EnumMember member, string suffix)
    {
        return $"{State(type)}.{IdentifierSpelling.Generated(member.Name, suffix)}";
    }

    private static string State(EnumType type)
    {
        return $"{TypeNameEmitter.EmitNamed(type)}.{Holder}";
    }

    private static string Field(EnumType type, EnumMember member)
    {
        return $"{TypeNameEmitter.EmitNamed(type)}.{EnumEmitter.HeldName(member)}";
    }

    private static string Maker(EnumMember member)
    {
        return IdentifierSpelling.Generated(member.Name, "Made");
    }

    private static string Taking(EnumMember member)
    {
        return IdentifierSpelling.Generated(member.Name, "Taken");
    }

    private static string Reading(EnumMember member)
    {
        return IdentifierSpelling.Generated(member.Name, "Read");
    }

    private static string Awaiting(EnumMember member)
    {
        return IdentifierSpelling.Generated(member.Name, "Awaited");
    }

    private static readonly string Walk = $"{TypeNames.Of("System.Collections.Generic.HashSet")}<string>";

    private static readonly string Walked = IdentifierSpelling.Generated("walked", "");

    private static readonly string Reads = IdentifierSpelling.Generated("reads", "");

    private static readonly string Waited = IdentifierSpelling.Generated("Waited", "");

    private static readonly string Passed = IdentifierSpelling.Generated("Passed", "");

    private static readonly string First = IdentifierSpelling.Generated("First", "");

    private static readonly string Outer = IdentifierSpelling.Generated("outer", "");

    private static readonly string Start = IdentifierSpelling.Generated("", "Start");

    private static readonly string Release = IdentifierSpelling.Generated("", "Release");

    private static readonly string Holder = IdentifierSpelling.Generated("", "Demand");
}