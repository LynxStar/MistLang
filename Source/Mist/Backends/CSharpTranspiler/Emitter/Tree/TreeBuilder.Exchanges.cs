using Mist.Backends.Contracts;
using Mist.Backends.CSharpTranspiler.Emitter.Data;
using Mist.Backends.CSharpTranspiler.Emitter.Storage;
using Mist.ProgramModel.Model.Enums;
using Mist.ProgramModel.Model.Types;

namespace Mist.Backends.CSharpTranspiler.Emitter.Tree;

internal sealed partial class TreeBuilder
{
    private CsFile ExchangeFile(CsSignature[] bridges)
    {
        var owner = (CsNamed)bridges[0].Owner;
        var gate = new CsField(Accessibility.Private, true, true, ObjectType, "gate", new CsNew(ObjectType, []));
        var monitor = new CsTypeName(new CsNamed("System.Threading", "Monitor"));
        CsStatement guard(string name)
        {
            return new CsEvaluate(new CsCall(new CsMember(monitor, name), [new CsMember(new CsTypeName(owner), gate.Name)]));
        }

        CsMethod bridge(CsSignature signature)
        {
            var parameters = Parameters(signature with { Passing = [ArgumentPassing.Reference] });
            var slot = new CsVariable(parameters[0]);
            var next = new CsVariable(parameters[1]);
            var prior = new CsLocal("prior", slot.Local.Type, false);
            var read = new CsDeclarationStatement(prior, slot);
            var old = new CsVariable(prior);
            var result = new CsReturn(old);
            CsStatement store = new CsAssign(slot, next);
            if(parameters.Length == 3)
            {
                var expected = new CsVariable(parameters[2]);
                var equal = Equal(old, expected);
                if(prior.Type == ObjectType)
                {
                    var boxed = representation.Analysis.Program.Declarations.Where(type => type.Declaration is EnumType)
                        .Aggregate<ClosedType, CsExpression>(new CsIs(old, new CsNamed("System", "Enum")),
                            (test, type) => new CsBinary(CsBinaryKind.OrElse, test, new CsIs(old, representation.Types[type.Type])));
                    var same = new CsBinary(CsBinaryKind.OrElse, new CsBinary(CsBinaryKind.Equal, old, expected),
                        new CsBinary(CsBinaryKind.AndAlso, boxed, equal));
                    var exchange = new CsMember(new CsTypeName(new CsNamed("System.Threading", "Interlocked")), "CompareExchange");
                    var actual = new CsCall(exchange, [new CsReference(slot, ArgumentPassing.Reference), next, old]);
                    var done = new CsBinary(CsBinaryKind.OrElse, new CsUnary(CsUnaryKind.Not, same), new CsBinary(CsBinaryKind.Equal, actual, old));
                    var loop = new CsWhile(new CsLiteral(true, BooleanType), new CsBlock([read, new CsIf(done, new CsBlock([result]), null)]));
                    return new CsMethod(Accessibility.Internal, signature, parameters, null, new CsBlock([loop]));
                }

                store = new CsIf(equal, new CsBlock([store]), null);
            }

            var guarded = new CsTry(new CsBlock([read, store, result]), new CsBlock([guard("Exit")]));
            return new CsMethod(Accessibility.Internal, signature, parameters, null, new CsBlock([guard("Enter"), guarded]));
        }

        return new CsFile(DeclarationOrigin.SupportFile, new CsDeclaration(owner, Accessibility.Internal, CsKind.Class, true, false,
            [], [gate], [.. bridges.Select(bridge)]));
    }
}