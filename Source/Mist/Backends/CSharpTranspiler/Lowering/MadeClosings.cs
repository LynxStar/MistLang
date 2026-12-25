using Mist.Backends.CSharpTranspiler.Emitter;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Patterns;
using Mist.ProgramModel.Model.Types;
using ProgramModelClass = Mist.ProgramModel.Model.ProgramModel;

namespace Mist.Backends.CSharpTranspiler.Lowering;

/// <summary>
/// A body copied for a view creates a class over its parameter with <c>object</c> as the C# argument, since the class has to
/// take a view of any closing, so the object's own class no longer says which closing it is. Where the program tests for a closing
/// of that class, the creation records the closing beside the object and <see cref="UnknownClosings"/> asks the record. A list
/// made over <c>unknown</c> itself is the same C# class and has no record, so the test still tells the two apart.
/// </summary>
internal static class MadeClosings
{
    [ThreadStatic]
    private static HashSet<IMistType>? tested;

    public static IDisposable Enter(ProgramModelClass model)
    {
        var enclosing = tested;
        tested = EmittedSources.Bodies(model).SelectMany(root => BodyWalker.DescendantsAndSelf(root.Root)).Select(node => node switch
        {
            TypeTestPattern or PropertyPattern => ((Pattern)node).NarrowedType,
            AsExpression conversion => conversion.TargetType,
            _ => null,
        }).OfType<IMistType>().Distinct<IMistType>(ReferenceEqualityComparer.Instance)
            .SelectMany(SlotSensitivity.Constructed)
            .Where(closing => TypeParameterReach.Carried(closing).Count > 0 || TypeParameterOccurrences.BearsUnknown(closing))
            .Select(closing => closing.Definition).ToHashSet<IMistType>(ReferenceEqualityComparer.Instance);
        return new Scope(enclosing);
    }

    public static IDisposable? Recording(NewExpression creation, CSharpWriter writer)
    {
        if(AsyncConstruction.Applies(creation.Constructor) || Around(creation.Type) is not var (open, close))
        {
            return null;
        }

        writer.Append(open);
        return new Record(writer, close);
    }

    public static string Recorded(IMistType type, string made)
    {
        return Around(type) is var (open, close) ? $"{open}{made}{close}" : made;
    }

    private static (string Open, string Close)? Around(IMistType type)
    {
        return tested is { Count: > 0 } && IsTested(type) && UnknownClosings.Of(TypeNameEmitter.Closed(type)) is { Definition: ClassType } closing
            ? UnknownClosings.Recorded(closing) : null;
    }

    private static bool IsTested(IMistType type)
    {
        for(var definition = SlotLift.Definition(type); definition is not null; definition = definition is ConcreteType { BaseType: { } written } ? SlotLift.Definition(written) : null)
        {
            if(tested!.Contains(definition))
            {
                return true;
            }
        }

        return false;
    }

    private sealed class Scope(HashSet<IMistType>? enclosing) : IDisposable
    {
        public void Dispose()
        {
            tested = enclosing;
        }
    }

    private sealed class Record(CSharpWriter writer, string close) : IDisposable
    {
        public void Dispose()
        {
            writer.Append(close);
        }
    }
}