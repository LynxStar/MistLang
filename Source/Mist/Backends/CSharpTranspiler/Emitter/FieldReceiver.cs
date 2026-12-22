using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

/// <summary>
/// The receiver a field named by its bare Mist name is emitted through, so C# reaches the field the binder
/// chose instead of whatever its own simple-name lookup finds. A static field is named through the C# type
/// holding its storage, which is not always its declaring type: a struct carries copies of its ancestors'
/// fields and a newtype duplicates its source's, so naming the declaring type there would read other storage.
/// </summary>
internal static class FieldReceiver
{
    [ThreadStatic]
    private static Frame? holders;

    [ThreadStatic]
    private static bool initializing;

    public static ConcreteType? HoldingType => holders?.Source;

    public static IDisposable Holding(ConcreteType source, string spelling, IEnumerable<Field> fields)
    {
        var outer = holders;
        holders = new Frame(source, spelling, fields.ToHashSet<Field>(ReferenceEqualityComparer.Instance), outer);
        return new Scope(outer);
    }

    public static ConcreteType? Emitting => holders?.Source;

    public static IDisposable EnterAbsorbedConstructor()
    {
        var outer = initializing;
        initializing = true;
        return new InitializingScope(outer);
    }

    /// <summary>
    /// The writable reference an absorbed constructor reaches a readonly field of its receiver through. C# lets only a
    /// constructor write one, and <see cref="StructInitEmitter"/> emits that constructor as a method. Reads take it too:
    /// in a constructor the field is a variable, so a mutating call on it changes the field and not a copy.
    /// </summary>
    public static string? Initialized(Field field)
    {
        return initializing && !field.Modifiers.IsStatic && FieldEmitter.IsReadonly(field, HoldingType?.IsReadonly == true)
            ? $"{TypeNames.Of("System.Runtime.CompilerServices.Unsafe")}.AsRef(in {ReceiverSpelling.This}.{IdentifierSpelling.Of(field.Name)})"
            : null;
    }

    public static string Of(Field field)
    {
        if((ReceiverSpelling.Carries && !ReceiverSpelling.HasCell) || field.DeclaringType is not { } declaring)
        {
            return ReceiverSpelling.Qualifier(field.DeclaringType, field.Modifiers.IsStatic);
        }

        return (field.Modifiers.IsStatic ? Holder(declaring, field) : ReceiverSpelling.This) + ".";
    }

    private static string Holder(MemberType declaring, Field field)
    {
        for(var frame = holders; frame is not null; frame = frame.Outer)
        {
            if(frame.Fields.Contains(field))
            {
                return frame.Spelling;
            }

            if(frame.Source.BaseType is { } baseType && UnsafeReach.DerivesFrom(baseType, declaring))
            {
                return TypeNameEmitter.Emit(UnsafeReach.ClosedOwner(declaring, baseType));
            }
        }

        return TypeNameEmitter.Emit(declaring.TypeParametersList.Count == 0
            ? declaring
            : new ConstructedType(declaring, declaring.TypeParametersList));
    }

    private sealed record Frame(ConcreteType Source, string Spelling, HashSet<Field> Fields, Frame? Outer);

    private sealed class InitializingScope(bool outer) : IDisposable
    {
        public void Dispose()
        {
            initializing = outer;
        }
    }

    private sealed class Scope(Frame? outer) : IDisposable
    {
        public void Dispose()
        {
            holders = outer;
        }
    }
}