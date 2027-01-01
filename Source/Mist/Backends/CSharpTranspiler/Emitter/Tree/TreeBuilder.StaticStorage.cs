using System.Collections.Immutable;
using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Members;

namespace Mist.Backends.CSharpTranspiler.Emitter.Tree;

internal sealed partial class TreeBuilder
{
    private readonly List<CsFile> stores = [];

    private CsMember Stored(CsNamed owner, string field, IEnumerable<CsExpression> keys)
    {
        var lookup = new CsMember(new CsTypeName(representation.Stores[owner]), "ForClosing");
        return new CsMember(new CsCall(lookup, [.. keys]), $"value_{field}");
    }

    private CsFile StoreFile(ClosedType type)
    {
        var name = representation.Stores[(CsNamed)representation.Types[type.Type]];
        var domains = ValueClosings.Fields(type.Type).Select(field => representation.Types[field.Type]).ToImmutableArray();
        var key = TupleStorage.Of(domains);
        var lazy = new CsConstructed(new CsNamed("System", "Lazy"), [name]);
        var map = new CsConstructed(new CsNamed("System.Collections.Concurrent", "ConcurrentDictionary"), [key, lazy]);
        var cache = new CsField(Accessibility.Private, true, true, map, "closings", new CsNew(map, []));
        var fields = new List<CsField> { cache };
        var init = new CsSignature(name, name.Name, null, false, domains);
        var initializerBody = type.Members.SingleOrDefault(member => member.Signature.Key.Declaration is Constructor { Modifiers.IsStatic: true });
        var parameters = initializerBody is null ? Parameters(init) : initializerBody.Body.Parameters.Select(Local).ToImmutableArray();
        var arguments = parameters.Select(local => (CsExpression)new CsVariable(local)).ToImmutableArray();
        var body = new List<CsStatement>();
        foreach(var field in type.Fields.Where(field => field.Declaration.Modifiers.IsStatic))
        {
            var member = field.Declaration;
            var storage = $"value_{member.Name}";
            fields.Add(new CsField(Accessibility.Internal, false, member.Modifiers.IsReadonly, representation.Layouts[type.Type].Fields[member].Type,
                storage, EnumInitializer(field.Type))
            {
                Attributes = CsAttribute.Project(member.DeclaredAttributesList, source => representation.Types[source]),
            });
            if(field.Initializer is { } initializer)
            {
                var value = new CsCall(Target(initializer, null), arguments);
                body.Add(new CsAssign(new CsMember(new CsThis(), storage), value));
            }
        }

        if(initializerBody is not null)
        {
            body.AddRange(MemberBlock(initializerBody.Body, false).Statements);
        }

        var constructor = new CsMethod(Accessibility.Private, init, parameters, null, new CsBlock([.. body]));
        var lookup = new CsSignature(name, "ForClosing", name, true, domains);
        var create = new CsLambda([], new CsBlock([new CsReturn(new CsNew(name, arguments))]), false);
        var factory = new CsLambda([new CsLocal("key", key, false)], new CsBlock([new CsReturn(new CsNew(lazy, [create]))]), false);
        var dictionary = new CsMember(new CsTypeName(name), cache.Name);
        var entry = new CsCall(new CsMember(dictionary, "GetOrAdd"), [TupleStorage.Construct(key, arguments), factory]);
        var method = new CsMethod(Accessibility.Internal, lookup, parameters, null, new CsBlock([new CsReturn(new CsMember(entry, "Value"))]));
        return new CsFile(DeclarationOrigin.SupportFile, new CsDeclaration(name, Accessibility.Internal, CsKind.Class, false, true,
            [], [.. fields], [constructor, method]));
    }
}