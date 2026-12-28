using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.ProgramModel.Construction;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Statements;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.Backends.CSharpTranspiler.Staged.Storage;

internal static class FunctionSource
{
    public static SyntaxNode? Find(ClosedProgram program, FunctionType function)
    {
        foreach(var type in program.Declarations)
        {
            foreach(var field in type.Fields)
            {
                if(field.Declaration.DeclarationNode is { } node && Contains(field.Type, function))
                {
                    return node;
                }
            }

            foreach(var signature in type.Members.Select(member => member.Signature).Concat(type.Signatures.Select(slot => slot.Signature)))
            {
                if(signature.Key.Declaration.DeclarationNode is { } node
                    && (Contains(signature.Result, function) || signature.Parameters.Any(parameter => Contains(parameter, function))))
                {
                    return node;
                }
            }

            foreach(var member in type.Members)
            {
                if(member.Body.References.Types.Any(part => Contains(part, function)))
                {
                    var node = InBody(member.Body.Block, function) ?? member.Signature.Key.Declaration.DeclarationNode;
                    if(node is not null)
                    {
                        return node;
                    }
                }
            }
        }

        return null;
    }

    private static SyntaxNode? InBody(LoweredBlock block, FunctionType function)
    {
        foreach(var step in StepWalk.Statements(block))
        {
            if(step is Declare { Origin: LocalDeclarationStatement declaration } local && Contains(local.Local.Type, function))
            {
                return declaration.Initializer?.Node ?? declaration.Local.DeclarationNode;
            }

            if(StepWalk.FunctionOf(StepWalk.OperationOf(step)) is { } nested && InBody(nested.Block, function) is { } node)
            {
                return node;
            }
        }

        return null;
    }

    private static bool Contains(IMistType type, FunctionType sought)
    {
        return TypeClasses.Unaliased(type) switch
        {
            FunctionType function => Defaultability.ClosingComparer.Equals(function, sought)
                || Contains(function.ReturnType, sought) || function.ParameterTypes.Any(parameter => Contains(parameter, sought)),
            ConstructedType constructed => constructed.TypeArguments.Any(argument => Contains(argument, sought))
                || (constructed.Enclosing is { } enclosing && Contains(enclosing, sought)),
            ITupleType tuple => tuple.ElementTypes.Any(element => Contains(element, sought)),
            UnionType union => union.Constituents.Any(part => Contains(part, sought)),
            QualifiedType qualified => Contains(qualified.ReferentType, sought),
            _ => false,
        };
    }
}