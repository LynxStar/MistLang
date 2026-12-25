using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramModel;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    [ThreadStatic]
    private static bool registeringStamps;

    private static void EmitRelocation(
        InvocationExpression resize, IMistType element, string length, Expression source, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        writer.Append($"{TypeNames.Of(ArrayLowering.FromSource())}({length}, {Render(source, diagnostics)}");
        if(UnknownUnions.Carrier(element)?.Constituents.FirstOrDefault(OptionalUnion.IsVoid) is { } absent)
        {
            writer.Append(", ");
            EmitEntering(new VoidLiteralExpression(resize.Node, VoidReading.Singleton, absent), element, writer, diagnostics);
        }

        writer.Append(")");
    }

    private static void EmitBareStorage(
        string keyword, IMistType elementType, Expression size, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        var fill = StorageStamping.Fill(elementType, onStack: keyword == "stackalloc");

        if(fill is { } opened)
        {
            writer.Append($"{opened.Helper}(");
        }

        writer.Append($"{keyword} {TypeNameEmitter.Emit(elementType)}[");
        EmitSize(keyword, size, writer, diagnostics);
        writer.Append(fill switch
        {
            null => "]",
            { Value: { } value } => $"], {value})",
            _ => "])",
        });
    }

    /// <summary>
    /// C# takes a <c>stackalloc</c> size only where it converts to <c>int</c> implicitly, while <c>new T[n]</c> takes a
    /// <c>uint</c>, <c>long</c> or <c>ulong</c> as it is. Analysis has proven such a size inside <c>int</c>'s range
    /// (<see cref="ProgramAnalysis.Refinements.ArraySizes"/>), so the narrowing loses nothing.
    /// </summary>
    private static void EmitSize(string keyword, Expression size, CSharpWriter writer, DiagnosticBag diagnostics)
    {
        if(keyword != "stackalloc" || !Wide(size.Type))
        {
            EmitExpression(size, writer, diagnostics);
            return;
        }

        writer.Append("(int)(");
        EmitExpression(size, writer, diagnostics);
        writer.Append(")");
    }

    private static bool Wide(IMistType size)
    {
        return DependentDomains.Primitive(size)?.FullyQualifiedName is { } primitive
            && (primitive == WellKnownTypes.UInt32.FullyQualifiedName || primitive == WellKnownTypes.Int64.FullyQualifiedName
                || primitive == WellKnownTypes.UInt64.FullyQualifiedName);
    }

    /// <summary>
    /// Registered once, at the outermost block of a body or ahead of the lone value a member holds in place of
    /// one, before every statement nested in it: the registration only stores a factory, so making it early is
    /// harmless and covers lambdas and local functions that run later.
    /// </summary>
    internal static IDisposable? RegisterStamps(object body, CSharpWriter writer)
    {
        return RegisterStamps(StampRegistrations(body), writer);
    }

    internal static IDisposable? RegisterStamps(IReadOnlyList<string>? registrations, CSharpWriter writer)
    {
        if(registeringStamps)
        {
            return null;
        }

        registeringStamps = true;

        foreach(var registration in registrations ?? [])
        {
            writer.WriteLine(registration);
        }

        return new StampRegistration();
    }

    internal static IReadOnlyList<string> StampRegistrations(object body)
    {
        if(registeringStamps)
        {
            return [];
        }

        var enclosing = RegistrationPlace(body);
        return [.. StorageStamping.Registrations(body, enclosing), .. ZeroedFactories.Registrations(body, enclosing)];
    }

    private static IEnumerable<TypeParameter> StampDefaultReads(object body)
    {
        return registeringStamps ? [] : StorageStamping.Registered(body, RegistrationPlace(body)).SelectMany(StoredDefaultReads);
    }

    private static IEnumerable<TypeParameter> StoredDefaultReads(IMistType type)
    {
        return Unaliased(TypeNameEmitter.Closed(type)) switch
        {
            ITupleType tuple => TypeNameEmitter.Expand(tuple.ElementTypes).SelectMany(StoredDefaultReads),
            var newtype when DefaultSynthesis.IsUnwritten(newtype) => StoredDefaultReads(ProgramModel.Construction.Defaultability.NewtypeShape(newtype)!),
            TypeParameter parameter => DefaultWitnesses.Read(parameter),
            var stored when DefaultSynthesis.DeclarationWithDefault(stored) is { } declaration
                => DefaultWitnesses.InputParameters(stored, DefaultWitnesses.Of(declaration)),
            _ => [],
        };
    }

    private static IMistType? RegistrationPlace(object body)
    {
        return EnclosingType ?? (body is Expression ? FieldReceiver.Emitting : null);
    }

    private sealed class StampRegistration : IDisposable
    {
        public void Dispose()
        {
            registeringStamps = false;
        }
    }
}