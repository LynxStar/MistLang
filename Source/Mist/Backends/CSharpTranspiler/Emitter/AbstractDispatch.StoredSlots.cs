using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class AbstractDispatch
{
    private static string ReadSlot(ConstructedType closing, TypeParameter slot, IMistType? held, string read, DiagnosticBag? diagnostics)
    {
        return AbstractClosingEmitter.OneValue(closing, slot, diagnostics) is null && StoredSlot(closing, slot, held) is { } stored
            ? $"{read}.{SlotRoutes.Hidden(stored)}"
            : AbstractClosingEmitter.Read(closing, slot, read, diagnostics);
    }

    private static TypeParameter? StoredSlot(ConstructedType closing, TypeParameter slot, IMistType? held)
    {
        if(Bounds(held).FirstOrDefault(bound => Definition(bound) is ConcreteType) is not ConstructedType { Definition: ConcreteType concrete } receiving
            || closing.Definition is not AbstractType definition || SlotRoutes.Argument(closing, slot) is not { } wanted)
        {
            return null;
        }

        var closed = TypeSubstitution.ForReceiver(receiving);
        return ConversionClassifier.ClosingsOf(concrete, definition).Select(each => SlotRoutes.Argument(each, slot)).OfType<TypeParameter>()
            .FirstOrDefault(carried => SlotRoutes.IsValueRouted(carried) && ContextKeys.Same(closed.Apply(carried, interner: null), wanted));
    }
}