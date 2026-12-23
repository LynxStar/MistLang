using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.Backends.CSharpTranspiler.Naming;
using Mist.Common.Diagnostics;
using Mist.ProgramAnalysis;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class TypeEmitter
{
    /// <summary>
    /// The construction overload an interface gives each slot has a body, and C# takes no interface
    /// body for a ref struct. No Mist value holds a ref struct as an abstract, so the answer is never run.
    /// </summary>
    private static void EmitUnreachedDispatch(
        StructType structure, VariadicUseRegistry uses, CSharpWriter writer, DiagnosticBag diagnostics, ref bool anyEmitted)
    {
        var seen = new List<IMistType>();
        var listed = AbsorbedAbstracts.WithWithheld(structure).Where(closing => !ReferenceEquals(closing, structure.DerivedCloneConformance));
        var roots = listed.Concat(AbsorbedAbstracts.Conformed(structure));
        foreach(var (closing, contract, _, path) in AbstractInheritance.ReachedWithPath(roots, interner: null))
        {
            if(seen.Exists(other => ContextKeys.Same(other, closing)))
            {
                continue;
            }

            seen.Add(closing);
            if(!InheritedAbstracts.Holds(structure, closing))
            {
                continue;
            }

            foreach(var method in contract.MethodsList.Where(ConstructionLowering.TracksAbstractDispatch))
            {
                using var through = TypeNameEmitter.Substituting(DefaultMemberDuplication.Closing(structure, new RestatedDefault(method, path, closing)));
                foreach(var width in RestatedWidths(method, uses, structure))
                {
                    using var specialized = width?.Enter();
                    foreach(var arguments in UnionSpecialization.RestatedCopies(method, contract))
                    {
                        using var copy = Copying(method, answer: null, arguments);
                        SeparateMember(writer, ref anyEmitted);
                        EmitUnreached(method, closing, structure, writer, diagnostics, dispatch: true);
                    }
                }
            }
        }
    }

    private static void EmitUnreached(
        Method method, IMistType closing, ConcreteType owner, CSharpWriter writer, DiagnosticBag diagnostics, bool dispatch = false)
    {
        using var abstractSignature = TypeNameEmitter.Substituting(TypeSubstitution.Empty, abstractSignature: true);
        var spelled = TypeNameEmitter.Emit(SlotLift.Base(closing, owner) ?? closing);
        var leading = dispatch ? $"{ConstructionLowering.Runtime()}.Call {ConstructionLowering.CallParameter}" : null;
        var signature = MethodEmitter.EmitSignature(method, diagnostics, $"{spelled}.{AtWidths(method, OverloadNames.Spelled(method))}",
            leadingParameter: leading, trackConstruction: dispatch);
        writer.WriteLine($"{signature} => throw new {TypeNames.Of("System.Diagnostics.UnreachableException")}();");
    }
}