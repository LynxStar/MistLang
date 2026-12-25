using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class TypeBaseList
{
    public static string Emit(
        MemberType type, string typeName, IReadOnlyList<ConstructorWitness> closedConstraints, IReadOnlyList<IMistType> reimplemented)
    {
        var bases = new List<string>();

        // A struct's base is flattened in, and naming it here would have C# read it as an interface.
        if(type is ConcreteType { BaseType: { } baseType } and not StructType)
        {
            bases.Add(UnionSpecialization.Opens(baseType) ? TypeNameEmitter.EmitNamed(baseType) : TypeNameEmitter.EmitBase(baseType));
        }

        foreach(var abstractRef in SlotLift.Reached(type))
        {
            if(type is ConcreteType { DerivedCloneConformance: { } derived } concrete
                && derived.FullyQualifiedName == abstractRef.FullyQualifiedName)
            {
                if(DerivedCloneEmitter.IsEmitted(concrete))
                {
                    bases.Add($"{TypeNames.Of("Standard.IClonable")}<{DerivedCloneEmitter.SelfName(concrete)}>");
                }

                continue;
            }

            bases.Add(TypeNameEmitter.Emit(SlotLift.Base(abstractRef, type) ?? abstractRef));
        }

        bases.AddRange(reimplemented.Select(closing => TypeNameEmitter.Emit(SlotLift.Base(closing, type) ?? closing)));

        foreach(var witness in closedConstraints)
        {
            bases.Add(ConstructorConstraintInterfaces.Closed(witness.Signature, witness.Factory, typeName));
        }

        if(SlotBaseEmitter.Base(type) is { } slotBase)
        {
            bases.Add(slotBase);
        }

        if(PackedEmitter.OffersEquatable)
        {
            bases.Add($"{TypeNames.Of("System.IEquatable")}<{typeName}>");
        }

        bases.AddRange(UnknownPlaceRelays.Bases(type));

        if(SlotAnchors.DeclaresView(type))
        {
            bases.Add(SlotAnchors.ViewDeclared(type));
        }

        if(DropInsertion.DispatchesStoredDrop(type))
        {
            bases.Add($"{StoredLists.RuntimeType()}.IEnds");
        }

        return bases.Count > 0 ? $" : {string.Join(", ", bases.Distinct(StringComparer.Ordinal))}" : "";
    }
}