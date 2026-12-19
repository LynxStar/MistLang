using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel;
using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Model.Members;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static class OpenClrSlotCall
{
    public static void Emit(CSharpWriter writer, string signature, Method contract, Method slot, ConstructedType closing,
        string receiver, string arguments, string resultCast)
    {
        var call = IdentifierSpelling.Generated("__slot", "call");
        var target = IdentifierSpelling.Generated("__slot", "receiver");
        var bindings = TypeSubstitution.ForReceiver(closing).Bindings.ToList();
        var parameters = bindings.Select(binding => binding.Key).Concat(slot.TypeParametersList).ToList();
        var typeArguments = bindings.Select(binding => TypeNameEmitter.Emit(binding.Value))
            .Concat(contract.TypeParametersList.Select(TypeNameEmitter.Emit));
        var callArguments = arguments.Length == 0 ? receiver : $"{receiver}, {arguments}";
        var renamed = parameters.Select((parameter, index) =>
        {
            var copy = new TypeParameter(IdentifierSpelling.Generated("__slot", $"T{index}"), index,
                parameter.Scope, parameter.DeclaringType)
            {
                ClrDeclaresUnmanaged = parameter.ClrDeclaresUnmanaged,
            };
            copy.ConstraintsList.AddRange(parameter.ConstraintsList);
            return copy;
        }).ToList();

        writer.WriteLine(signature);
        using(writer.Block())
        {
            var returning = OptionalUnion.IsVoid(contract.ReturnType) ? "" : "return ";
            var invocation = $"{resultCast}{call}<{string.Join(", ", typeArguments)}>({callArguments})";
            writer.WriteLine($"{returning}{GenericReadonlyLoan.ForwardedResult(contract, slot, invocation)};");
            writer.WriteBlankLine();

            // The receiver stays generic here so C# binds the declaration before substitution makes its overloads coincide.
            using var open = TypeNameEmitter.Substituting(TypeSubstitution.ForParameters(parameters, [.. renamed]));
            var openReceiver = TypeNameEmitter.Emit(RespelledGroups.OpenOwner((MemberType)closing.Definition));
            var parameterList = new List<string> { $"{openReceiver} {target}" };
            var forwarded = new List<string>();
            for(var index = 0; index < slot.ParametersList.Count; index++)
            {
                var parameter = slot.ParametersList[index];
                var name = IdentifierSpelling.Generated("__slot", $"arg{index}");
                var passing = ArgumentKeywords.For(parameter, slot);
                var type = ParameterEmitter.SpelledType(parameter, parameter.ClrDeclaresNullable);
                parameterList.Add($"{passing}{type} {name}");
                forwarded.Add($"{passing}{name}");
            }

            var openMethodArguments = slot.TypeParametersList.Count == 0
                ? "" : $"<{string.Join(", ", slot.TypeParametersList.Select(TypeNameEmitter.Emit))}>";
            var genericParameters = string.Join(", ", renamed.Select(TypeNameEmitter.Emit));
            writer.WriteLine($"static {MethodEmitter.EmitReturnType(slot)} {call}<{genericParameters}>({string.Join(", ", parameterList)})");
            writer.Indent();
            foreach(var parameter in renamed)
            {
                var parts = ConstraintEmitter.Parts(parameter, liftSlots: false);
                var structIndex = parts.IndexOf("struct");
                if(structIndex >= 0)
                {
                    _ = parts.Remove("new()");
                    parts[structIndex] = parameter.ClrDeclaresUnmanaged ? "unmanaged" : "struct";
                }

                if(parts.Count > 0)
                {
                    writer.WriteLine($"where {TypeNameEmitter.Emit(parameter)} : {string.Join(", ", parts)}");
                }
            }

            writer.WriteLine($"=> {GenericReadonlyLoan.RefPrefix(slot)}{target}.{IdentifierSpelling.Of(slot.Name)}{openMethodArguments}({string.Join(", ", forwarded)});");
            writer.Dedent();
        }
    }
}