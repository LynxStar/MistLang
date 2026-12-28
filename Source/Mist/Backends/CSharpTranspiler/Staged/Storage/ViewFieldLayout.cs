using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Members;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Backends.CSharpTranspiler.Staged.Storage;

internal static class ViewFieldLayout
{
    public static ImmutableArray<CsSignature> Choose(ClosedType view, IEnumerable<TypeLayout> implementations,
        TypeLayout layout, CsType contract, Func<IMistType, CsType> represent)
    {
        var concrete = implementations.ToArray();
        return [.. view.Fields.Where(field => !field.Declaration.Modifiers.IsStatic
                && field.Declaration.Modifiers.Accessibility == Accessibility.Public).Select(field =>
        {
            var storage = layout.Fields[field.Declaration];
            // A value projection can adapt a closing, but a reference must name the original storage at its exact type.
            var reference = !StorageTypeValidation.ContainsUnknown(field.Type)
                && ExposesStorage(layout, field, storage.Type)
                && concrete.All(item => ExposesStorage(item, field, storage.Type));
            var result = reference ? storage.Type : Representation.Stored(represent(field.Type));
            return new CsSignature(contract, field.Declaration.Name, result, false, [], RefResult: reference);
        })];
    }

    public static bool Supplies(ClosedType implementation, ClosedType view)
    {
        return (implementation.InstantiatedView && ReferenceEquals(implementation, view))
            || implementation.Views.Any(item => Defaultability.ClosingComparer.Equals(item.Type, view.Type));
    }

    private static bool ExposesStorage(TypeLayout layout, ClosedField field, CsType type)
    {
        return layout.Fields.TryGetValue(field.Declaration, out var storage) && !storage.Readonly
            && layout.Stored(field.Declaration) is null && Representation.SameType(type, storage.Type);
    }
}