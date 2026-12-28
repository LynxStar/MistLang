using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Facts;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Model.Enums;

namespace Mist.Backends.CSharpTranspiler.Emitter.Tree;

internal sealed partial class TreeBuilder
{
    private readonly List<(ContextCell Cell, CsField Field)> contexts = [];

    private CsExpression ContextValue(ContextCell cell, StaticPlace place)
    {
        if(Representation.Holds(place.Type) == Held.OnStackOnly)
        {
            throw new UnsupportedConstructException("stack-only context value");
        }

        var field = contexts.Find(pair => ProgramFacts.SameContext(pair.Cell.Key, cell.Key)).Field;
        if(field is null)
        {
            var type = new CsConstructed(new CsNamed("System.Threading", "AsyncLocal"), [representation.Types[place.Type]]);
            field = new CsField(Accessibility.Internal, true, true, type, $"slot{contexts.Count}", new CsNew(type, []));
            contexts.Add((cell, field));
        }

        return new CsMember(new CsMember(new CsTypeName(representation.Context), field.Name), "Value");
    }

    private CsFile ContextFile()
    {
        return new CsFile(DeclarationOrigin.SupportFile, new CsDeclaration(representation.Context, Accessibility.Internal,
            CsKind.Class, true, false, [], [.. contexts.Select(pair => pair.Field)], []));
    }
}