using Mist.Common.Diagnostics;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal sealed class InitializerAccessors : IDisposable
{
    private const string Container = "__MistInitializerAccess";

    [ThreadStatic]
    private static UnsafeAccessors? current;

    private readonly UnsafeAccessors accessors;
    private readonly UnsafeAccessors? enclosing = current;

    public InitializerAccessors(DiagnosticBag diagnostics)
    {
        accessors = new UnsafeAccessors(null, "Initialize", diagnostics);
        current = accessors;
    }

    public static bool Available => current is not null;

    public static string Construct(NewExpression creation)
    {
        using var oblivious = TypeNameEmitter.Oblivious();
        var constructor = creation.Constructor!;
        var accessor = current!.Constructor(constructor, (ConcreteType)constructor.DeclaringType!, creation.Type);
        return $"global::{Container}.{accessor}";
    }

    public static string Set(NewExpression creation, Property property, string target, string value)
    {
        var owner = UnsafeReach.ClosedOwner(property.DeclaringType!, creation.Type);
        var byRef = TypeNameEmitter.IsValueKind(owner);
        using var oblivious = TypeNameEmitter.Oblivious();
        var setter = current!.Property(property, owner, isSetter: true, refTarget: byRef);
        return $"global::{Container}.{setter}({(byRef ? "ref " : "")}{target}, {value});";
    }

    public void Emit(string outputDir, GeneratedFiles files)
    {
        var holders = accessors.Holders.ToList();
        if(accessors.Declarations.Count == 0 && holders.Count == 0)
        {
            return;
        }

        using var oblivious = TypeNameEmitter.Oblivious();
        var writer = new CSharpWriter();
        writer.WriteLine($"internal static class {Container}");
        using(writer.Block())
        {
            foreach(var declaration in accessors.Declarations)
            {
                foreach(var line in declaration)
                {
                    writer.WriteLine(line);
                }
            }

            foreach(var holder in holders)
            {
                holder.Write("internal", writer);
            }
        }

        files.Add(Path.Combine(outputDir, $"{Container}.g.cs"), writer.ToString());
    }

    public void Dispose()
    {
        current = enclosing;
    }
}