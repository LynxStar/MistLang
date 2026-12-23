using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;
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

    public static string Entry(NewExpression creation, ObjectInitializerAssignment entry, Property? written, string target, string value)
    {
        return written is { Setter.IsInit: true } && CanName(creation, written)
            ? Set(creation, written, target, value)
            : InitializerWrites.Entry(creation, entry, target, value);
    }

    private static bool CanName(NewExpression creation, Property property)
    {
        var owner = TypeNameEmitter.Closed(UnsafeReach.Owner(property.DeclaringType!, property.Modifiers.IsStatic, creation.Type));
        var declared = owner is ConstructedType instance && UnionSpecialization.NameOf(instance) is null ? instance.Definition : owner;
        var substitution = TypeSubstitution.ForReceiver(declared as ConstructedType);
        return Outermost(declared) is not { } place
            || new[] { declared, substitution.Apply(property.Type, interner: null) }.All(type => UnionSpecialization.Admits(type, Accessibility.Internal, place));
    }

    public static string Set(NewExpression creation, Property property, string target, string value)
    {
        var owner = UnsafeReach.Owner(property.DeclaringType!, property.Modifiers.IsStatic, creation.Type);
        using var oblivious = TypeNameEmitter.Oblivious();
        var setter = current!.Property(property, owner, isSetter: true);
        return $"global::{Container}.{setter}({target}, {value});";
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

    private static MemberType? Outermost(IMistType type)
    {
        var place = (type is ConstructedType constructed ? constructed.Definition : type) as MistType;
        while(place?.DeclaringType is { } enclosing)
        {
            place = enclosing;
        }

        return place as MemberType;
    }

    public void Dispose()
    {
        current = enclosing;
    }
}