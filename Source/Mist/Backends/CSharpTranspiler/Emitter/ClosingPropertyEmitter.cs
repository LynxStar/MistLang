using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class ClosingPropertyEmitter
{
    private const string KeyParameter = "\u01C0key";

    private const string Admits = "__admits";

    public static bool EmitDeclarations(MemberType type, CSharpWriter writer)
    {
        if(type is not AbstractType || ClosingProperties.Of(type) is not { Count: > 0 } properties)
        {
            return false;
        }

        foreach(var property in properties)
        {
            var accessors = $"{{ {(property.Getter is null ? "" : "get; ")}{(property.Setter is null ? "" : "set; ")}}}";
            writer.WriteLine($"struct {ClosingProperties.Key(property)};");

            foreach(var asked in (string[])[Values(type), Predicate(type)])
            {
                EmitMetadataName(type, writer);
                writer.WriteLine($"{Declared(property)} this[{ClosingProperties.Key(property)} {KeyParameter}, {asked}] {accessors}");
            }
        }

        return true;
    }

    public static bool EmitAnswers(MemberType type, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(type is not ConcreteType concrete)
        {
            return false;
        }

        var written = false;

        foreach(var (spelled, definition, closings) in AbstractClosingEmitter.Answered(concrete))
        {
            foreach(var property in ClosingProperties.Of(definition))
            {
                string declared;

                using(TypeNameEmitter.Substituting(AbstractDispatch.KeepingSlots(closings[0]), abstractSignature: true))
                {
                    declared = Declared(property);
                }

                var slots = AbstractClosingEmitter.Slots(definition);
                var answers = closings.GroupBy(closing => ClosingProperties.Answer(concrete, closing, property).Member, ReferenceEqualityComparer.Instance)
                    .Select(group => (Access: Access(spelled, property, group.Key as Property), Source: group.Key as Property ?? property,
                        Values: group.Select(closing => slots.Select(slot => AbstractClosingEmitter.Value(closing, slot, diagnostics)).ToList()).ToList()))
                    .ToList();
                var byValue = answers.ConvertAll(answer => (answer.Access, answer.Source, string.Join(" || ", answer.Values.Select(values =>
                    string.Join(" && ", slots.Select((slot, i) => $"{SlotRoutes.Hidden(slot)} == {values[i]}"))))));
                var byPredicate = answers.ConvertAll(answer => (answer.Access, answer.Source, string.Join(" || ", answer.Values.Select(values =>
                    $"{Admits}({string.Join(", ", values)})"))));
                var key = $"{spelled}.{ClosingProperties.Key(property)} {KeyParameter}";

                EmitAnswer($"{declared} {spelled}.this[{key}, {Values(definition)}]", property, byValue, writer);
                EmitAnswer($"{declared} {spelled}.this[{key}, {Predicate(definition)}]", property, byPredicate, writer);

                if(concrete is StructType)
                {
                    EmitMetadataName(concrete, writer);
                    EmitAnswer($"private {declared} this[{key}, {Values(definition)}]", property, byValue, writer);
                }

                written = true;
            }
        }

        return written;
    }

    private static void EmitAnswer(
        string header, Property property, List<(string Access, Property Source, string Test)> answers, CSharpWriter writer)
    {
        writer.WriteLine(header);

        using(writer.Block())
        {
            if(property.Getter is not null)
            {
                EmitAccessor("get", answers, answer => ConstructionLowering.ForwardedRead(property, answer.Source, answer.Access)
                    ?? $"return {(property.Modifiers.IsRef ? "ref " : "")}{answer.Access};", leaves: true, writer);
            }

            if(property.Setter is not null)
            {
                EmitAccessor("set", answers, answer => $"{ConstructionLowering.ForwardedWrite(property, answer.Source, answer.Access)};", leaves: false, writer);
            }
        }
    }

    private static void EmitAccessor(
        string accessor, List<(string Access, Property Source, string Test)> answers,
        Func<(string Access, Property Source, string Test), string> body, bool leaves, CSharpWriter writer)
    {
        writer.WriteLine(accessor);

        using(writer.Block())
        {
            foreach(var answer in answers.SkipLast(1))
            {
                writer.WriteLine($"if({answer.Test}) {{ {body(answer)}{(leaves ? "" : " return;")} }}");
            }

            writer.WriteLine(body(answers[^1]));
        }
    }

    private static string Access(string spelled, Property slot, Property? answer)
    {
        return answer is null ? $"(({spelled})this).{IdentifierSpelling.Of(slot.Name)}"
            : $"this.{(answer.ImplementedClosing is null ? IdentifierSpelling.Of(answer.Name) : QualifiedCall.HiddenName(answer))}";
    }

    private static string Declared(Property property)
    {
        return RefKeywords.For(property.Modifiers.IsRef, property.Modifiers.ReturnsReadonlyRef) + TypeNameEmitter.Emit(property.Type);
    }

    private static string Values(IMistType definition)
    {
        return string.Join(", ", SlotRoutes.HiddenParameters(AbstractClosingEmitter.Slots(definition)));
    }

    private static string Predicate(IMistType definition)
    {
        return $"{AbstractClosingEmitter.Predicate(definition)} {Admits}";
    }

    private static void EmitMetadataName(MemberType type, CSharpWriter writer)
    {
        if(IndexerMetadataName.Of(type) is var name && name != "Item")
        {
            writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.IndexerName")}(\"{name}\")]");
        }
    }
}