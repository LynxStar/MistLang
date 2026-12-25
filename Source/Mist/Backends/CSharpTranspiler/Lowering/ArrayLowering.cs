using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// The runtime a generated array needs, since C# has no syntax that fills an array from a function of the index. A
/// helper keeps the construction one expression, where hoisting a temporary and a loop ahead of the statement
/// would make every enclosing expression -- a ternary arm, an argument -- a place that has to know how to
/// hoist. Emitted only when used, and thread-static, for the reasons <see cref="ContextLowering"/> gives.
/// </summary>
internal static class ArrayLowering
{
    [ThreadStatic]
    private static bool used;

    [ThreadStatic]
    private static bool stamped;

    [ThreadStatic]
    private static bool relocated;

    public static void Reset()
    {
        used = false;
        stamped = false;
        relocated = false;
    }

    public static bool Used()
    {
        return used || stamped || relocated;
    }

    public static string FromSource()
    {
        relocated = true;
        return "MistArray.FromSource";
    }

    public static string Stamp()
    {
        stamped = true;
        return "MistArray.Stamp";
    }

    /// <summary>
    /// The element type and length of a generated array construction, or null when this is not one. The
    /// length is whatever the slot holds, rendered by <paramref name="value"/> as a read through a closing is.
    /// </summary>
    public static (string Element, string Length)? Generated(IMistType type, int argumentCount, Func<IMistType, string?> value)
    {
        if(argumentCount != 1
            || type is not ConstructedType constructed
            || constructed.Definition.FullyQualifiedName != WellKnownTypes.Array.FullyQualifiedName
            || constructed.TypeArguments is not [{ } element, { } length]
            || value(length) is not { } rendered)
        {
            return null;
        }

        used = true;
        return (TypeNameEmitter.Emit(element), rendered);
    }

    public static bool Generates(Constructor constructor)
    {
        return constructor.ParametersList.Count == 1
            && constructor.DeclaringType?.FullyQualifiedName == WellKnownTypes.Array.FullyQualifiedName;
    }

    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine("internal static class MistArray");

        using(writer.Block())
        {
            if(used)
            {
                writer.WriteLine($"public static T[] Generate<T>(int length, {TypeNames.Of("System.Func")}<int, T> factory)");

                using(writer.Block())
                {
                    writer.WriteLine("var result = new T[length];");
                    writer.WriteBlankLine();
                    writer.WriteLine("for (var i = 0; i < length; i++)");
                    using(writer.Block())
                    {
                        writer.WriteLine("result[i] = factory(i);");
                    }

                    writer.WriteBlankLine();
                    writer.WriteLine("return result;");
                }
            }

            if(relocated)
            {
                writer.WriteBlankLine();
                writer.WriteLine("public static T[] FromSource<T>(int length, T[] source)");
                using(writer.Block())
                {
                    writer.WriteLine("var result = new T[length];");
                    writer.WriteLine($"{TypeNames.Of("System.Array")}.Copy(source, result, source.Length);");
                    writer.WriteLine("return result;");
                }

                writer.WriteBlankLine();
                writer.WriteLine("public static T[] FromSource<T>(int length, T[] source, T empty)");
                using(writer.Block())
                {
                    writer.WriteLine("var result = FromSource(length, source);");
                    writer.WriteLine($"{TypeNames.Of("System.Array")}.Fill(result, empty, source.Length, length - source.Length);");
                    writer.WriteLine("return result;");
                }
            }

            if((used || relocated) && stamped)
            {
                writer.WriteBlankLine();
            }

            if(stamped)
            {
                writer.WriteLine("public static T[] Stamp<T>(T[] storage, T stamp)");

                using(writer.Block())
                {
                    writer.WriteLine($"{TypeNames.Of("System.Array")}.Fill(storage, stamp);");
                    writer.WriteLine("return storage;");
                }

                writer.WriteBlankLine();
                writer.WriteLine($"public static {TypeNames.Of("System.Span")}<T> Stamp<T>({TypeNames.Of("System.Span")}<T> storage, T stamp)");

                using(writer.Block())
                {
                    writer.WriteLine("storage.Fill(stamp);");
                    writer.WriteLine("return storage;");
                }
            }
        }
    }
}