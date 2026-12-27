using System.Collections.Immutable;
using Mist.Backends.CSharpTranspiler.Staged.Data;
using Mist.Backends.CSharpTranspiler.Staged.Facts;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Staged.Storage;

internal sealed record CsAttribute(CsType Type, ImmutableArray<CsExpression> Arguments)
{
    public static CsAttribute Of(DeclaredAttribute attribute, Func<IMistType, CsType> represent)
    {
        if(attribute.NamedArguments.Count != 0 || attribute.AttributeType is not ClassType { Assembly.Kind: MistAssemblyKind.Ambient })
        {
            throw new UnsupportedConstructException($"method attribute {attribute.AttributeType.Name}");
        }

        var arguments = attribute.PositionalArguments.Select(argument =>
            ProgramFacts.Constant(argument) is { } value ? new CsLiteral(value, represent(argument.Type))
                : throw new UnsupportedConstructException($"argument of method attribute {attribute.AttributeType.Name}"));
        return new CsAttribute(represent(attribute.AttributeType), [.. arguments]);
    }
}