using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.Backends.CSharpTranspiler.Naming;

namespace Mist.Backends.CSharpTranspiler.Lowering;

internal sealed partial class ClosingWitnesses
{
    public static void Emit(CSharpWriter writer)
    {
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine($"public sealed class {Runtime}<T> : {TypeNames.Of("System.IEquatable")}<{Runtime}<T>>");

        using(writer.Block())
        {
            writer.WriteLine($"public static readonly {Runtime}<T> Plain = new {Runtime}<T>({TypeNames.Of("System.Array")}.Empty<object>(), static (value, values) => value is T, null);");
            writer.WriteBlankLine();

            if(ReadsZeroed)
            {
                var described = describes ? $"default(T) is {Describer} described ? ({Runtime}<T>)described.Describe() : " : "";
                writer.WriteLine($"public static readonly {Runtime}<T> Zeroed = {described}{Marker}Attribute.On(typeof(T), false) ? null : Plain;");
                writer.WriteBlankLine();
            }

            if(ReadsHidden)
            {
                var described = describes ? $"default(T) is {Describer} described ? ({Runtime}<T>)described.DescribeHidden() ?? Plain : " : "";
                writer.WriteLine($"public static readonly {Runtime}<T> Hidden = {described}Plain;");
                writer.WriteBlankLine();
            }

            writer.WriteLine("public readonly object[] Values;");
            writer.WriteBlankLine();

            var copied = HeldUnions.Reenters ? ", enter" : "";
            if(AnyPassedToCopies)
            {
                writer.WriteLine($"private {Runtime}<T> key;");
                writer.WriteBlankLine();
                writer.WriteLine($"public {Runtime}<T> Key => key ?? this;");
                writer.WriteBlankLine();
                writer.WriteLine($"public {Runtime}<T> Keyed({TypeNames.Of("System.Func")}<object, object[], bool> test, {TypeNames.Of("System.Func")}<object[], T> stamp{(HeldUnions.Reenters ? $", {TypeNames.Of("System.Func")}<object, object[], object> enter = null" : "")})");

                using(writer.Block())
                {
                    writer.WriteLine($"key = new {Runtime}<T>(Values, test, stamp{copied}){(Declares ? " { Declared = Declared }" : "")};");
                    writer.WriteLine("return this;");
                }

                writer.WriteBlankLine();
            }

            if(HoldsLengths)
            {
                writer.WriteLine($"public object[] Lengths {{ get; private init; }} = {TypeNames.Of("System.Array")}.Empty<object>();");
                writer.WriteBlankLine();
                if(HoldsAbsences)
                {
                    var (array, absence) = (TypeNames.Of("System.Array"), TypeNames.Of(AbsentClosings.Runtime));
                    writer.WriteLine($"public {Runtime}<T> Unplaced() => {array}.Exists(Lengths, length => length is {absence}) ? At({array}.FindAll(Lengths, length => length is not {absence})) : this;");
                    writer.WriteBlankLine();
                }

                writer.WriteLine($"public {Runtime}<T> At(object[] lengths) => new {Runtime}<T>(Values, test, stamp{copied}) {{ Lengths = lengths{(AnyPassedToCopies ? ", key = key?.At(lengths)" : "")}{(Declares ? ", Declared = Declared" : "")} }};");
                writer.WriteBlankLine();
            }

            if(Declares)
            {
                writer.WriteLine($"public {TypeNames.Of("System.Func")}<object[], T> Declared {{ private get; init; }}");
                writer.WriteBlankLine();
            }

            writer.WriteLine($"private readonly {TypeNames.Of("System.Func")}<object, object[], bool> test;");
            writer.WriteBlankLine();
            writer.WriteLine($"private readonly {TypeNames.Of("System.Func")}<object[], T> stamp;");
            writer.WriteBlankLine();
            var enters = HeldUnions.Reenters;
            var enter = $"{TypeNames.Of("System.Func")}<object, object[], object> enter";
            if(enters)
            {
                writer.WriteLine($"private readonly {enter};");
                writer.WriteBlankLine();
            }

            writer.WriteLine($"public {Runtime}(object[] values, {TypeNames.Of("System.Func")}<object, object[], bool> test, {TypeNames.Of("System.Func")}<object[], T> stamp{(enters ? $", {enter} = null" : "")})");

            using(writer.Block())
            {
                writer.WriteLine("Values = values;");
                writer.WriteLine("this.test = test;");
                writer.WriteLine("this.stamp = stamp;");
                if(enters)
                {
                    writer.WriteLine("this.enter = enter;");
                }
            }

            if(enters)
            {
                writer.WriteBlankLine();
                writer.WriteLine("public object Enter(object value)");

                using(writer.Block())
                {
                    writer.WriteLine("return enter == null ? value : enter(value, Values);");
                }
            }

            writer.WriteBlankLine();
            writer.WriteLine("public bool Is(object value)");

            using(writer.Block())
            {
                writer.WriteLine("return test(value, Values);");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public T Stamp()");

            using(writer.Block())
            {
                var shared = StorageStamping.Used() ? $"{TypeNames.Of("MistDefault")}<T>.Value" : "default(T)";
                writer.WriteLine($"return {(Declares ? "Declared != null ? Declared(Values) : " : "")}stamp == null ? {shared} : stamp(Values);");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public T StaticStamp()");

            using(writer.Block())
            {
                var zero = StorageStamping.StampsStatics() ? $"{TypeNames.Of("MistStamp")}.Static(typeof(T)) is T held ? held : default(T)" : "default(T)";
                writer.WriteLine($"return stamp == null ? {zero} : stamp(Values);");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public bool Same(object[] values)");

            using(writer.Block())
            {
                writer.WriteLine("if (values.Length != Values.Length)");

                using(writer.Block())
                {
                    writer.WriteLine("return false;");
                }

                writer.WriteBlankLine();
                writer.WriteLine("for (var i = 0; i < Values.Length; i++)");

                using(writer.Block())
                {
                    writer.WriteLine("if (!object.Equals(Values[i], values[i]))");

                    using(writer.Block())
                    {
                        writer.WriteLine("return false;");
                    }
                }

                writer.WriteBlankLine();
                writer.WriteLine("return true;");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public bool Equals({Runtime}<T> other)");

            using(writer.Block())
            {
                writer.WriteLine($"return other != null && Same(other.Values){(HoldsLengths ? $" && {TypeNames.Of("System.Linq.Enumerable")}.SequenceEqual(Lengths, other.Lengths)" : "")};");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public override bool Equals(object other)");

            using(writer.Block())
            {
                writer.WriteLine($"return Equals(other as {Runtime}<T>);");
            }

            writer.WriteBlankLine();
            writer.WriteLine("public override int GetHashCode()");

            using(writer.Block())
            {
                writer.WriteLine($"var hash = new {TypeNames.Of("System.HashCode")}();");
                writer.WriteBlankLine();
                writer.WriteLine("foreach (var value in Values)");

                using(writer.Block())
                {
                    writer.WriteLine("hash.Add(value);");
                }

                if(HoldsLengths)
                {
                    writer.WriteBlankLine();
                    writer.WriteLine("foreach (var length in Lengths)");

                    using(writer.Block())
                    {
                        writer.WriteLine("hash.Add(length);");
                    }
                }

                writer.WriteBlankLine();
                writer.WriteLine("return hash.ToHashCode();");
            }
        }

        if(HoldsAbsences)
        {
            AbsentClosings.Emit(writer);
        }

        if(ReadsZeroed)
        {
            EmitMarker(writer);
            EmitHolder(writer);
        }

        if(describes)
        {
            writer.WriteBlankLine();
            writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
            writer.WriteLine($"internal interface {Describer}");
            using(writer.Block())
            {
                if(ReadsZeroed)
                {
                    writer.WriteLine("object Describe();");
                }

                if(ReadsHidden)
                {
                    writer.WriteLine("object DescribeHidden();");
                }
            }
        }
    }

    private static void EmitHolder(CSharpWriter writer)
    {
        writer.WriteBlankLine();
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine($"internal readonly struct {Holder}<T>");

        using(writer.Block())
        {
            writer.WriteLine($"private readonly {Runtime}<T> given;");
            writer.WriteBlankLine();
            writer.WriteLine($"public {Holder}({Runtime}<T> given)");

            using(writer.Block())
            {
                writer.WriteLine("this.given = given;");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public {Runtime}<T> Read => given ?? {Runtime}<T>.Zeroed;");
            writer.WriteBlankLine();
            writer.WriteLine($"public override bool Equals(object other) => other is {Holder}<T> held && object.Equals(Read, held.Read);");
            writer.WriteBlankLine();
            writer.WriteLine("public override int GetHashCode() => Read?.GetHashCode() ?? 0;");
        }
    }

    private static void EmitMarker(CSharpWriter writer)
    {
        var type = TypeNames.Of("System.Type");
        writer.WriteBlankLine();
        writer.WriteLine($"[{TypeNames.Attribute("System.Runtime.CompilerServices.CompilerGenerated")}]");
        writer.WriteLine($"internal sealed class {Marker}Attribute : {TypeNames.Of("System.Attribute")}");

        using(writer.Block())
        {
            writer.WriteLine("private readonly bool nested;");
            writer.WriteBlankLine();
            writer.WriteLine($"public {Marker}Attribute(bool nested)");

            using(writer.Block())
            {
                writer.WriteLine("this.nested = nested;");
            }

            writer.WriteBlankLine();
            writer.WriteLine($"public static bool On({type} type, bool inside)");

            using(writer.Block())
            {
                writer.WriteLine("if (type.HasElementType)");

                using(writer.Block())
                {
                    writer.WriteLine("return On(type.GetElementType(), true);");
                }

                writer.WriteBlankLine();
                writer.WriteLine($"foreach (var mark in type.GetCustomAttributes(typeof({Marker}Attribute), false))");

                using(writer.Block())
                {
                    writer.WriteLine($"if (!inside || (({Marker}Attribute)mark).nested)");

                    using(writer.Block())
                    {
                        writer.WriteLine("return true;");
                    }
                }

                writer.WriteBlankLine();
                writer.WriteLine("foreach (var argument in type.GetGenericArguments())");

                using(writer.Block())
                {
                    writer.WriteLine("if (On(argument, true))");

                    using(writer.Block())
                    {
                        writer.WriteLine("return true;");
                    }
                }

                writer.WriteBlankLine();
                writer.WriteLine("return false;");
            }
        }
    }
}