using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramAnalysis;
using Mist.ProgramAnalysis.Flow;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal static partial class ConstructionLowering
{
    public static bool TracksOwner(IMistType type)
    {
        return Tracks(type) || IsStackOwner(type);
    }

    public static bool IsStackOwner(IMistType type)
    {
        return PurityJudge.DefinitionOf(type) is StructType { IsRef: true, IsIntrinsic: false }
            && LocalLifetimes.IsRelevant(type);
    }

    public static bool TracksStructFields(IMistType type)
    {
        if(!TracksOwner(type))
        {
            return false;
        }

        for(var current = type; current is not null;)
        {
            if(((current as ConstructedType)?.Definition ?? current) is not StructType structure)
            {
                break;
            }

            if(structure.FieldsList.Any(field => !field.Modifiers.IsStatic && Carries(field.Type))
                || structure.PropertiesList.Any(TracksStructProperty))
            {
                return true;
            }

            current = structure.BaseType;
        }

        return false;
    }

    private static void EmitStorageState(CSharpWriter writer)
    {
        var fields = TypeNames.Of("System.Collections.Generic.Dictionary") + "<string, Flag>";
        writer.WriteLine("public struct State");
        using(writer.Block())
        {
            writer.WriteLine("private bool constructed;");
            writer.WriteLine("private readonly bool defaultField;");
            writer.WriteLine($"private {fields}? fields;");
            writer.WriteLine("private Flag? reference;");
            writer.WriteLine("private Flag? parent;");
            writer.WriteLine("private State(bool constructed, bool defaultField)");
            using(writer.Block())
            {
                writer.WriteLine("this.constructed = constructed;");
                writer.WriteLine("this.defaultField = defaultField;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static State NewValue() => new(true, false);");
            writer.WriteLine("internal static State Alias(Flag slot) => new() { reference = slot };");
            writer.WriteLine("public static implicit operator State(bool constructed) => new(constructed, constructed);");
            writer.WriteLine("public static implicit operator bool(State state) => state.HasValue();");
            writer.WriteLine("public bool IsFullyConstructed => reference is { } cell ? cell.Constructed.IsFullyConstructed : constructed && defaultField && fields is null;");
            writer.WriteLine("private bool HasValue()");
            using(writer.Block())
            {
                writer.WriteLine("if (reference is { } cell) { return cell.Constructed.HasValue(); }");
                writer.WriteLine("if (constructed) { return true; }");
                writer.WriteLine("if (fields is not null)");
                using(writer.Block())
                {
                    writer.WriteLine("foreach (var field in fields.Values) { if (field.Constructed) { return true; } }");
                }

                writer.WriteLine("return false;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public State Field(string name) => reference is { } cell ? cell.Constructed.Field(name) : fields is not null && fields.TryGetValue(name, out var value) ? value.Constructed : (State)defaultField;");
            writer.WriteLine("public State Copy()");
            using(writer.Block())
            {
                writer.WriteLine("if (reference is { } cell) { return cell.Constructed.Copy(); }");
                writer.WriteLine("var copy = new State(constructed, defaultField);");
                writer.WriteLine("if (fields is null) { return copy; }");
                writer.WriteLine("copy.fields = new();");
                writer.WriteLine("foreach (var pair in fields) { copy.fields.Add(pair.Key, new Flag(pair.Value.Constructed.Copy())); }");
                writer.WriteLine("return copy;");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static State Share(ref State state)");
            using(writer.Block())
            {
                writer.WriteLine("return Alias(Link(ref state));");
            }

            writer.WriteBlankLine();
            // A ref alias into a struct field keeps its state cell when the enclosing payload is overwritten.
            writer.WriteLine("public static void Write(ref State slot, State value)");
            using(writer.Block())
            {
                writer.WriteLine("if (slot.reference is { } cell) { Write(ref cell.Constructed, value); return; }");
                writer.WriteLine("if (value.reference is { } source) { value = source.Constructed; }");
                writer.WriteLine("if (slot.fields is not { } fields) { var parent = slot.parent; slot = value.Copy(); slot.parent = parent; return; }");
                writer.WriteLine("foreach (var pair in fields) { Write(ref pair.Value.Constructed, value.Field(pair.Key)); }");
                writer.WriteLine("if (value.fields is not null)");
                using(writer.Block())
                {
                    writer.WriteLine("foreach (var pair in value.fields)");
                    using(writer.Block())
                    {
                        writer.WriteLine("if (!fields.ContainsKey(pair.Key)) { fields.Add(pair.Key, new Flag(pair.Value.Constructed.Copy())); }");
                    }
                }

                writer.WriteLine("slot = new State(value.constructed, value.defaultField) { fields = fields, parent = slot.parent };");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public static void Install(ref State slot, State value)");
            using(writer.Block())
            {
                writer.WriteLine("Write(ref slot, value);");
                writer.WriteLine("ContentsWritten(ref slot);");
            }

            writer.WriteLine("private static void ContentsWritten(ref State slot)");
            using(writer.Block())
            {
                writer.WriteLine("if (slot.reference is { } cell) { ContentsWritten(ref cell.Constructed); return; }");
                writer.WriteLine("for (var owner = slot.parent; owner is not null; owner = owner.Constructed.parent) { owner.Constructed.constructed = true; }");
            }

            writer.WriteLine("public static T AfterContentsWrite<T>(T result, ref State slot)");
            using(writer.Block())
            {
                writer.WriteLine("ContentsWritten(ref slot);");
                writer.WriteLine("return result;");
            }

            writer.WriteLine("public static ref State Field(ref State owner, string name)");
            using(writer.Block())
            {
                writer.WriteLine("var cell = Link(ref owner);");
                writer.WriteLine("var fields = cell.Constructed.fields ??= new();");
                writer.WriteLine("if (!fields.TryGetValue(name, out var field)) { field = new Flag(cell.Constructed.defaultField); fields.Add(name, field); }");
                writer.WriteLine("if (field.Constructed.reference is { } linked) { linked.Constructed.parent = cell; }");
                writer.WriteLine("else { field.Constructed.parent = cell; }");
                writer.WriteLine("return ref field.Constructed;");
            }

            writer.WriteBlankLine();
            // The dispatch scope has to share the state without retaining a reference to a stack local.
            writer.WriteLine("internal static Flag Link(ref State slot)");
            using(writer.Block())
            {
                writer.WriteLine("if (slot.reference is { } cell) { return cell; }");
                writer.WriteLine("var reference = new Flag(slot);");
                writer.WriteLine("slot = Alias(reference);");
                writer.WriteLine("return reference;");
            }
        }

        writer.WriteBlankLine();
        writer.WriteLine($"public static (TField Value, State Constructed) ReadField<T, TField>((T Value, State Constructed) owner, string field, {TypeNames.Of("System.Func")}<T, TField> get)");
        using(writer.Block())
        {
            writer.WriteLine("return Read(get(owner.Value), owner.Constructed.Field(field));");
        }

        writer.WriteBlankLine();
        writer.WriteLine("public static ref T ReturnReference<T>(Call call, ref T value, scoped ref State slot)");
        using(writer.Block())
        {
            writer.WriteLine("call.ReturnedReference(ref slot);");
            writer.WriteLine("return ref value;");
        }

        writer.WriteLine("public static ref readonly T ReturnReadonlyReference<T>(Call call, in T value, scoped ref State slot)");
        using(writer.Block())
        {
            writer.WriteLine("call.ReturnedReference(ref slot);");
            writer.WriteLine("return ref value;");
        }

        writer.WriteLine("public static ref T ForwardReference<T>(Call destination, Call source, ref T value)");
        using(writer.Block())
        {
            writer.WriteLine("destination.Returned(source.ReturnConstructed);");
            writer.WriteLine("return ref value;");
        }

        writer.WriteLine("public static ref readonly T ForwardReadonlyReference<T>(Call destination, Call source, in T value)");
        using(writer.Block())
        {
            writer.WriteLine("destination.Returned(source.ReturnConstructed);");
            writer.WriteLine("return ref value;");
        }

        writer.WriteLine("public static ref T ReturnLocation<T>(Call call, Location<T> slot) => ref ReturnReference(call, ref slot.Value, ref slot.Constructed);");
        writer.WriteLine("public static void Swap<T>(Location<T> left, ref T right)");
        using(writer.Block())
        {
            writer.WriteLine("State state = true;");
            writer.WriteLine("Swap(left, Locate(ref right, ref state));");
        }

        writer.WriteLine("public static void Swap<T>(ref T left, Location<T> right)");
        using(writer.Block())
        {
            writer.WriteLine("State state = true;");
            writer.WriteLine("Swap(Locate(ref left, ref state), right);");
        }

        writer.WriteLine("public static Location<T> ResultLocation<T>(Call call, ref T value) => Locate(ref value, ref call.ResultReference);");
        writer.WriteLine("public static ref T ReceiverLocation<T>(Location<T> slot, scoped out State state)");
        using(writer.Block())
        {
            writer.WriteLine("state = State.Share(ref slot.Constructed);");
            writer.WriteLine("return ref slot.Value;");
        }

        writer.WriteBlankLine();

        writer.WriteLine("public static ref T ReferenceArgument<T>(Location<T> slot, Call call, int index)");
        using(writer.Block())
        {
            writer.WriteLine("return ref ReferenceArgument(ref slot.Value, ref slot.Constructed, call, index);");
        }

        writer.WriteBlankLine();
        writer.WriteLine("public static ref T ReferenceArgument<T>(ref T value, scoped ref State constructed, Call call, int index)");
        using(writer.Block())
        {
            writer.WriteLine("call.Fallback(index) = State.Share(ref constructed);");
            writer.WriteLine("return ref value;");
        }

        writer.WriteLine("public static ref readonly T ReadonlyReferenceArgument<T>(ReadonlyLocation<T> slot, Call call, int index) => ref ReadonlyReferenceArgument(in slot.Value, ref slot.Constructed, call, index);");
        writer.WriteLine("public static ref readonly T ReadonlyReferenceArgument<T>(in T value, scoped ref State constructed, Call call, int index)");
        using(writer.Block())
        {
            writer.WriteLine("call.Fallback(index) = State.Share(ref constructed);");
            writer.WriteLine("return ref value;");
        }

        writer.WriteLine("public static ref readonly T ReadonlyReferenceArgument<T>(Call source, in T value, Call call, int index) => ref ReadonlyReferenceArgument(in value, ref source.ResultReference, call, index);");

        writer.WriteBlankLine();
        writer.WriteLine("public delegate ref TField FieldRef<T, TField>(ref T value);");
        writer.WriteLine("public static Location<TField> Project<T, TField>(Location<T> owner, string field, FieldRef<T, TField> get)");
        using(writer.Block())
        {
            writer.WriteLine("return Locate(ref get(ref owner.Value), ref State.Field(ref owner.Constructed, field));");
        }

        writer.WriteBlankLine();
    }

    private static void EmitReadonlyLocations(CSharpWriter writer)
    {
        // The payload can outlive the stack variable holding its cleanup state.
        writer.WriteLine("public ref struct ReadonlyLocation<T>(in T value, State constructed)");
        using(writer.Block())
        {
            writer.WriteLine("public ref readonly T Value = ref value;");
            writer.WriteLine("public State Constructed = constructed;");
        }

        writer.WriteBlankLine();
        writer.WriteLine("public static ReadonlyLocation<T> LocateReadonly<T>(in T value, scoped ref State constructed) => new(in value, State.Share(ref constructed));");
        writer.WriteLine("public static ref readonly T ReturnLocation<T>(Call call, ReadonlyLocation<T> slot) => ref ReturnReadonlyReference(call, in slot.Value, ref slot.Constructed);");
        writer.WriteLine("public static ReadonlyLocation<T> AsReadonly<T>(Location<T> slot) => LocateReadonly(in slot.Value, ref slot.Constructed);");
        writer.WriteLine("public static ReadonlyLocation<T> ReadonlyResultLocation<T>(Call call, in T value) => LocateReadonly(in value, ref call.ResultReference);");
        writer.WriteLine("public delegate ref readonly TField ReadonlyFieldRef<T, TField>(in T value);");
        writer.WriteLine("public static ReadonlyLocation<TField> ProjectReadonly<T, TField>(ReadonlyLocation<T> owner, string field, ReadonlyFieldRef<T, TField> get)");
        using(writer.Block())
        {
            writer.WriteLine("return LocateReadonly(in get(in owner.Value), ref State.Field(ref owner.Constructed, field));");
        }

        writer.WriteBlankLine();
    }

    private static void EmitArrayState(CSharpWriter writer)
    {
        writer.WriteLine("private static class ArrayState<T>");
        using(writer.Block())
        {
            writer.WriteLine($"public static readonly {TypeNames.Of("System.Runtime.CompilerServices.ConditionalWeakTable")}<T[], State[]> States = new();");
        }

        writer.WriteBlankLine();
        writer.WriteLine("public static T[] ArrayDefault<T>(T[] array)");
        using(writer.Block())
        {
            writer.WriteLine("ArrayState<T>.States.Add(array, new State[array.Length]);");
            writer.WriteLine("return array;");
        }

        writer.WriteBlankLine();
        writer.WriteLine("public static T[] ArrayFrom<T>((T Value, State Constructed)[] values)");
        using(writer.Block())
        {
            writer.WriteLine("var array = new T[values.Length];");
            writer.WriteLine("var flags = new State[values.Length];");
            writer.WriteLine("for (var index = 0; index < array.Length; index++)");
            using(writer.Block())
            {
                writer.WriteLine("array[index] = Store(values[index], out flags[index]);");
            }

            writer.WriteLine("ArrayState<T>.States.Add(array, flags);");
            writer.WriteLine("return array;");
        }

        writer.WriteBlankLine();
        writer.WriteLine($"public static Location<T> Element<T>(T[] array, {TypeNames.Of("System.Index")} index) => Element(array, index.GetOffset(array.Length));");
        writer.WriteLine("public static Location<T> Element<T>(T[] array, int index)");
        using(writer.Block())
        {
            writer.WriteLine("ref var element = ref array[index];");
            writer.WriteLine("var flags = ArrayState<T>.States.GetValue(array, static values =>");
            using(writer.Block())
            {
                writer.WriteLine("var known = new State[values.Length];");
                writer.WriteLine($"{TypeNames.Of("System.Array")}.Fill(known, (State)true);");
                writer.WriteLine("return known;");
            }

            writer.WriteLine(");");
            writer.WriteLine("return Locate(ref element, ref flags[index]);");
        }

        writer.WriteBlankLine();
    }
}