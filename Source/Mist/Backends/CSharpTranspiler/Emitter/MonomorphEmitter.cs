using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// One C# declaration per (variadic family, arity) the program uses.
/// <para>
/// MONOMORPHIZATION IS THE TARGET'S REQUIREMENT AND NOT THE LANGUAGE'S. Mist writes a variadic
/// family once and its arity is unbounded; C# has no pack, so a program that used the family at
/// two widths needs two declarations. Nothing about this reaches the model, which keeps the pack
/// symbolic -- what changes is only what is WRITTEN, and only here.
/// </para>
/// <para>
/// Each is written in its family's namespace or enclosing type, and <see cref="MonomorphReference.Emit"/>
/// names it qualified by that scope.
/// </para>
/// </summary>
internal static class MonomorphEmitter
{
    public static bool Emit(
        IReadOnlyList<(MistType Definition, IReadOnlyList<int> Widths)> monomorphs,
        ConstraintClosureMap closures,
        VariadicUseRegistry uses,
        CSharpWriter writer,
        DiagnosticBag diagnostics,
        ILookup<MistType, IReadOnlyList<int>>? nestedWidths = null)
    {
        var anyNamespace = false;

        foreach(var group in monomorphs.Where(monomorph => monomorph.Definition.DeclaringType is null)
            .GroupBy(monomorph => MonomorphReference.NamespaceOf(monomorph.Definition), StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal))
        {
            var body = new CSharpWriter();
            var anyEmitted = false;

            if(group.Key.Length > 0)
            {
                body.Indent();
            }

            foreach(var (definition, widths) in group)
            {
                if(definition is not MemberType member
                    || UnionSpecialization.Specializes(member))
                {
                    continue;
                }

                EmitSpecialization(member, widths, closures, uses, body, diagnostics, ref anyEmitted, nestedWidths);
            }

            if(!anyEmitted)
            {
                continue;
            }

            if(anyNamespace)
            {
                writer.WriteBlankLine();
            }

            anyNamespace = true;

            if(group.Key.Length == 0)
            {
                writer.Append(body.ToString());
                continue;
            }

            writer.WriteLine($"namespace {IdentifierSpelling.Qualified(group.Key)}");
            writer.WriteLine("{");
            writer.Append(body.ToString());
            writer.WriteLine("}");
        }

        return anyNamespace;
    }

    public static ILookup<MistType, IReadOnlyList<int>> NestedWidths(
        IReadOnlyList<(MistType Definition, IReadOnlyList<int> Widths)> monomorphs)
    {
        IEqualityComparer<MistType> comparer = ReferenceEqualityComparer.Instance;
        return monomorphs.Where(monomorph => monomorph.Definition.DeclaringType is not null)
            .ToLookup(monomorph => monomorph.Definition, monomorph => monomorph.Widths, comparer);
    }

    public static void EmitNested(
        DeclaredType nested, ConstraintClosureMap closures, VariadicUseRegistry uses, CSharpWriter writer,
        DiagnosticBag diagnostics, ref bool anyEmitted, ILookup<MistType, IReadOnlyList<int>>? nestedWidths)
    {
        if(nested is not MemberType member || Monomorph.PacksOf(member).Count == 0 || UnionSpecialization.Specializes(member))
        {
            TypeEmitter.Emit(nested, closures, uses, writer, diagnostics, ref anyEmitted, nestedWidths);
            return;
        }

        foreach(var widths in nestedWidths?[member] ?? [])
        {
            EmitSpecialization(member, widths, closures, uses, writer, diagnostics, ref anyEmitted, nestedWidths);
        }
    }

    private static void EmitSpecialization(
        MemberType member, IReadOnlyList<int> widths, ConstraintClosureMap closures, VariadicUseRegistry uses,
        CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted, ILookup<MistType, IReadOnlyList<int>>? nestedWidths)
    {
        if(MonomorphSet.TypeSpecialization(member, widths) is { } monomorph)
        {
            using var binding = monomorph.Enter();
            TypeEmitter.Emit(member, closures, uses, writer, diagnostics, ref anyEmitted, nestedWidths);
        }
    }
}