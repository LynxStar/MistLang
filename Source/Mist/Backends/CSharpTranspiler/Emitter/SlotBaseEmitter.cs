using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The nominal base <see cref="SlotBases"/> gives a declaration: the interface itself, beside the declaration,
/// and each carrier type's answer to its members. An answer is an explicit implementation, so it neither hides
/// nor collides with a base class's own answer, and in an abstract it is the default every implementing type
/// inherits; a type reaching the abstract at more than one closing answers the count for all of them, which also
/// keeps C# from finding two equally specific defaults. A field lent through the base is answered by reference, and
/// a struct answers it from the box the interface reaches, since a struct cannot otherwise return its own field.
/// </summary>
internal static class SlotBaseEmitter
{
    public static string? Base(MemberType type)
    {
        return Emits(type) ? SlotBases.Declared(type) : null;
    }

    public static void EmitAnswers(MemberType type, CSharpWriter writer, ref bool anyEmitted)
    {
        if(Specializing())
        {
            return;
        }

        foreach(var aggregate in SlotBases.Aggregates(type))
        {
            var slots = SlotBases.Getters(aggregate.Abstract).ToList();
            var counted = string.Join(" + ", aggregate.Closings.Select(closing => Fit(slots, closing)));
            writer.WriteLine($"int {SlotBases.Spelled(aggregate.Closings[0])}.{SlotBases.Fits}({Parameters(slots)}) => {counted};");
            anyEmitted = true;
        }

        if(!Emits(type))
        {
            return;
        }

        if(type is AbstractType)
        {
            var slots = SlotBases.Getters(type).ToList();
            writer.WriteLine($"int {SlotBases.Declared(type)}.{SlotBases.Fits}({Parameters(slots)}) => {Fit(slots, new ConstructedType(type, type.TypeParametersList))};");
            anyEmitted = true;
            return;
        }

        if(type is StructType)
        {
            writer.WriteLine($"{SlotBases.Declared(type)} {SlotBases.Declared(type)}.{SlotBases.Copy} => this;");
            anyEmitted = true;
        }

        foreach(var field in SlotBases.Located(type))
        {
            var reached = type is StructType
                ? $"System.Runtime.CompilerServices.Unsafe.AsRef(in {IdentifierSpelling.Of(field.Name)})"
                : IdentifierSpelling.Of(field.Name);
            writer.WriteLine($"ref {TypeNameEmitter.Emit(field.Type)} {SlotBases.Declared(type)}.{SlotBases.Reference(field)}() => ref {reached};");
            anyEmitted = true;
        }

        if(!SlotBases.AnswersGetters(type))
        {
            return;
        }

        foreach(var parameter in SlotBases.Getters(type))
        {
            writer.WriteLine($"{SlotRoutes.Keyword(parameter)} {SlotBases.Declared(type)}.{SlotBases.Getter(parameter)} => {DependentCarrierNames.ValueRead(parameter)};");
            anyEmitted = true;
        }
    }

    public static void EmitDeclaration(MemberType type, string accessibility, CSharpWriter writer)
    {
        if(!Emits(type))
        {
            return;
        }

        writer.WriteBlankLine();
        writer.WriteLine($"{accessibility}interface {SlotBases.Declared(type)}");

        using(writer.Block())
        {
            if(type is AbstractType)
            {
                writer.WriteLine($"int {SlotBases.Fits}({Parameters([.. SlotBases.Getters(type)])});");
            }

            if(type is StructType)
            {
                writer.WriteLine($"{SlotBases.Declared(type)} {SlotBases.Copy} {{ get; }}");
            }

            foreach(var field in SlotBases.Located(type))
            {
                writer.WriteLine($"ref {TypeNameEmitter.Emit(field.Type)} {SlotBases.Reference(field)}();");
            }

            foreach(var parameter in type is not AbstractType && SlotBases.AnswersGetters(type) ? SlotBases.Getters(type) : [])
            {
                writer.WriteLine($"{SlotRoutes.Keyword(parameter)} {SlotBases.Getter(parameter)} {{ get; }}");
            }
        }
    }

    public static string Counted(ConstructedType tested, string bound, Func<IMistType, string?> value)
    {
        var arguments = SlotBases.Getters((MemberType)tested.Definition)
            .Select(slot => tested.TypeArguments[slot.Ordinal] is UnknownType or UnknownValueType ? "null" : value(tested.TypeArguments[slot.Ordinal]) ?? "null");
        return $"{bound}.{SlotBases.Fits}({string.Join(", ", arguments)}) == 1";
    }

    private static string Parameters(IReadOnlyList<TypeParameter> slots)
    {
        return string.Join(", ", slots.Select(slot => $"{SlotRoutes.Keyword(slot)}? {SlotRoutes.Hidden(slot)}"));
    }

    private static string Fit(IReadOnlyList<TypeParameter> slots, ConstructedType closing)
    {
        var tests = slots.Select(slot =>
            $"({SlotRoutes.Hidden(slot)} is null || {SlotRoutes.Hidden(slot)} == {DependentCarrierNames.ValueOf(TypeNameEmitter.Closed(closing.TypeArguments[slot.Ordinal]), slot.Domain!)})");
        return $"({string.Join(" && ", tests)} ? 1 : 0)";
    }

    private static bool Emits(MemberType type)
    {
        return SlotBases.Has(type) && !Specializing();
    }

    private static bool Specializing()
    {
        return UnionSpecialization.Current() is not null || Monomorph.InScope() is not null;
    }
}