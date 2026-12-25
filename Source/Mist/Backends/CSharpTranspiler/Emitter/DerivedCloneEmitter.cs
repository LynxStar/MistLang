using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The C# of a derived <c>Clone</c> (ownership-v2 Requirements 8.9 and 8.10). A class is copied by
/// <c>MemberwiseClone</c>, which keeps the value's actual class, and each class in its chain then replaces what its
/// own slots hold with copies, through a helper it declares so that a private or readonly slot is reached by the class
/// that owns it. Derivation admits no object reachable twice, so nothing records what was already copied.
/// </summary>
internal static class DerivedCloneEmitter
{
    public static string SelfName(ConcreteType type)
    {
        return Monomorph.InScope()?.Owns(type.TypeParametersList) == true
            ? TypeEmitter.EmitTypeName(type)
            : TypeNameEmitter.EmitNominal(type.TypeParametersList.Count == 0 ? type : new ConstructedType(type, type.TypeParametersList));
    }

    public static bool IsEmitted(ConcreteType type)
    {
        return CloneDemand.Emits(type) && CopyableSpecialization(type);
    }

    public static bool CopyableSpecialization(ConcreteType type)
    {
        return !UnionSpecialization.Specializes(type) || type.DerivedClone is not { } clone
            || CloneDemand.Clones?.Judge(TypeNameEmitter.Closed(clone.ReturnType)).Kind != CloneKind.Refused;
    }

    public static void Emit(ConcreteType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var clones = CloneDemand.Clones!;
        var self = SelfName(type);

        if(type is StructType structType)
        {
            var flattened = new StructFlattener(diagnostics).Flatten(structType);
            writer.WriteLine($"public {self} Clone()");

            using(writer.Block())
            {
                writer.WriteLine("var copy = this;");
                var counter = 0;

                foreach(var field in flattened.Fields.Where(field => !field.Field.Modifiers.IsStatic))
                {
                    if(Copy($"copy.{IdentifierSpelling.Of(field.Name)}", field.Type, clones, ref counter) is { } copied)
                    {
                        writer.WriteLine(Write($"copy.{IdentifierSpelling.Of(field.Name)}", copied, field.Field.Modifiers.IsReadonly || structType.IsReadonly));
                    }
                }

                foreach(var slot in InstanceStorage.Of(structType).Where(slot => slot.Property is not null))
                {
                    if(Copy($"copy.{BackingStorage.Slot(slot)}", slot.Type, clones, ref counter) is { } copied)
                    {
                        writer.WriteLine($"{BackingName(slot)}(ref copy) = {copied};");
                    }
                }

                writer.WriteLine("return copy;");
            }

            EmitBackingAccessors(structType, self, writer);

            if(flattened.Fields.Any(field => !field.Field.Modifiers.IsStatic && GenericCloneEmitter.NeedsHelper(field.Type))
                || InstanceStorage.Of(structType).Any(slot => GenericCloneEmitter.NeedsHelper(slot.Type)))
            {
                GenericCloneEmitter.Emit(type, writer);
            }

            return;
        }

        var overrides = CloneDemand.Overrides(type);
        var modifier = overrides ? "override " : !type.Modifiers.IsSealed && CloneDemand.IsOverridden(type) ? "virtual " : "";

        writer.WriteLine($"public {modifier}{self} Clone()");

        using(writer.Block())
        {
            writer.WriteLine(overrides ? $"var copy = ({self})base.Clone();" : $"var copy = ({self})MemberwiseClone();");

            var chain = new List<ConcreteType>();

            for(var current = type; current is not null && (chain.Count == 0 || !overrides); current = (current.BaseType is ConstructedType constructed ? constructed.Definition : current.BaseType) as ConcreteType)
            {
                chain.Insert(0, current);
            }

            foreach(var link in chain.Where(CloneDemand.CopiesSlotsOf))
            {
                writer.WriteLine($"copy.{HelperName(link)}();");
            }

            writer.WriteLine("return copy;");
        }
    }

    public static void EmitSlotCopier(ConcreteType type, CSharpWriter writer)
    {
        var clones = CloneDemand.Clones!;
        var self = SelfName(type);

        writer.WriteLine($"{(type.Modifiers.IsSealed ? "private" : "protected")} void {HelperName(type)}()");

        using(writer.Block())
        {
            var counter = 0;

            foreach(var slot in CloneDemand.SlotsNeedingCopy(type, clones))
            {
                var read = $"this.{BackingStorage.Slot(slot)}";

                if(Copy(read, slot.Type, clones, ref counter) is not { } copied)
                {
                    continue;
                }

                writer.WriteLine(slot.Field is { } field
                    ? Write(read, copied, field.Modifiers.IsReadonly || type.IsReadonly)
                    : $"{BackingName(slot)}(this) = {copied};");
            }
        }

        EmitBackingAccessors(type, self, writer);

        if(InstanceStorage.Of(type).Any(slot => GenericCloneEmitter.NeedsHelper(slot.Type)))
        {
            GenericCloneEmitter.Emit(type, writer);
        }
    }

    private static void EmitBackingAccessors(ConcreteType type, string self, CSharpWriter writer)
    {
        var clones = CloneDemand.Clones!;

        foreach(var slot in CloneDemand.SlotsNeedingCopy(type, clones).Where(slot => slot.Property is not null))
        {
            writer.WriteBlankLine();
            writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.UnsafeAccessor")}({TypeNames.Of("System.Runtime.CompilerServices.UnsafeAccessorKind")}.Field, Name = \"{BackingStorage.MetadataName(slot.Property!)}\")]");
            writer.WriteLine($"private static extern ref {TypeNameEmitter.Emit(slot.Type)} {BackingName(slot)}({(type is StructType ? "ref " : "")}{self} target);");
        }
    }

    private static string Write(string target, string copied, bool isReadonly)
    {
        return isReadonly
            ? $"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {target}) = {copied};"
            : $"{target} = {copied};";
    }

    private static string HelperName(ConcreteType type)
    {
        return $"__CloneSlots_{MistType.StripArity(type.Name)}";
    }

    private static string BackingName(InstanceStorage slot)
    {
        return $"__Backing_{BackingStorage.MemberName(slot)}";
    }

    internal static bool CanCopy(IMistType type, CloneDerivation clones)
    {
        type = TypeNameEmitter.Closed(type);

        return type switch
        {
            TypeAlias { AliasedType: { } aliased } => CanCopy(aliased, clones),
            RefinedType refined => CanCopy(refined.BaseType, clones),
            ITupleType tuple => tuple.ElementTypes.All(element => CanCopy(element, clones)),
            UnionType union => union.Constituents.All(constituent => CanCopy(constituent, clones)),
            _ => clones.Judge(type).Kind != CloneKind.Refused,
        };
    }

    internal static string? Copy(string read, IMistType type, CloneDerivation clones, ref int counter)
    {
        return Copy(read, type, clones.Judge, ref counter);
    }

    internal static string? Copy(string read, IMistType type, Func<IMistType, CloneVerdict> judge, ref int counter)
    {
        type = TypeNameEmitter.Closed(type);
        type = type switch
        {
            TypeAlias { AliasedType: { } aliased } => aliased,
            RefinedType refined => refined.BaseType,
            _ => type,
        };

        if(judge(type).Kind == CloneKind.Unchangeable && !StoredLocations.SharedByCopy(type))
        {
            return null;
        }

        switch(type)
        {
            case TypeParameter:
                return $"__CloneSlot({read})";

            case UnionType union when OptionalUnion.InnerType(union) is { } inner:
                {
                    var bound = $"__present{counter++}";
                    var spelled = TypeNameEmitter.Emit(union);

                    return Copy(bound, inner, judge, ref counter) is { } copied
                        ? $"({read} is {{ }} {bound} ? ({spelled})({copied}) : default({spelled}))"
                        : null;
                }

            case UnionType union:
                {
                    var carrier = TypeNameEmitter.Emit(union);
                    var arms = new List<string>();

                    foreach(var entry in UnionStorage.Members(union))
                    {
                        var constituent = entry.Member;
                        var name = UnionCarrierNames.ConstituentName(constituent, union);

                        var copied = Copy($"{read}.As{name}", constituent, judge, ref counter)
                            ?? (StoredLocations.InCarrier(constituent) ? $"{read}.As{name}" : null);
                        if(copied is not null)
                        {
                            var entered = UnionEntry.Factory(constituent, union) is { } factory ? $"{factory}({copied})" : $"({carrier})({copied})";
                            arms.Add($"{read}.Is{name} ? {entered} : ");
                        }
                    }

                    return arms.Count == 0 ? null : $"({string.Concat(arms)}{read})";
                }

            case ITupleType tuple:
                {
                    var elements = new List<string>();
                    var any = false;

                    for(var i = 0; i < tuple.ElementTypes.Count; i++)
                    {
                        var element = $"{read}.Item{i + 1}";
                        var copied = Copy(element, tuple.ElementTypes[i], judge, ref counter);
                        any |= copied is not null;
                        elements.Add(copied ?? element);
                    }

                    return any ? $"({string.Join(", ", elements)})" : null;
                }
        }

        return TypeNameEmitter.IsReferenceKind(type) ? $"{read}?.Clone()!" : $"{read}.Clone()";
    }
}