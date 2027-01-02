using Mist.ProgramModel.Construction.Binding;
using Mist.ProgramModel.Contracts.Types;
using Mist.ProgramModel.Model.Scopes;
using Mist.ProgramModel.Model.Types;
using Storm.Runtime;

namespace Mist.ProgramModel.Construction.Resolution;

/// <summary>
/// Written composite types and types of bound tuple literals, with their component types. An alias
/// resolves its right-hand side once and every use of the alias reaches the result, so a rule that
/// judges what a composite may hold judges each written one here, once, where it was written. A generic
/// alias closed at a use is recorded there too, but only with what its parameters were closed by -- a
/// type argument it hands on included -- since the rest was recorded where the alias was written.
/// </summary>
internal sealed class CompositeApplicationRegistry
{
    private readonly CompositeApplicationLog log = new();

    public IReadOnlyList<CompositeApplication> Applications => log.Applications;

    public void Absorb(CompositeApplicationRegistry attempted)
    {
        log.Absorb(attempted.log);
    }

    public void Record(CompositeKind kind, IReadOnlyList<IMistType> parts, SyntaxNode node, Scope? boundIn = null, bool fromLiteral = false)
    {
        log.Record(kind, parts, node, boundIn, fromLiteral);
    }

    public void RecordClosing(
        IMistType open, IReadOnlyList<TypeParameter> parameters, IReadOnlyList<IMistType> arguments, SyntaxNode node, Scope? boundIn)
    {
        RecordClosing(open, TypeSubstitution.ForParameters(parameters, arguments).Bindings, node, boundIn);
    }

    public void RecordClosing(
        IMistType open, IReadOnlyDictionary<TypeParameter, IMistType> bindings, SyntaxNode node, Scope? boundIn)
    {
        log.RecordClosing(open, new SuppliedArguments(bindings), node, boundIn);
    }

    private sealed class SuppliedArguments(IReadOnlyDictionary<TypeParameter, IMistType> bindings) : IAliasClosing
    {
        public IMistType? ArgumentOf(ITypeParameter parameter)
        {
            return bindings.GetValueOrDefault((TypeParameter)parameter);
        }
    }
}

internal static class CompositeApplicationScope
{
    extension(CompositeApplication application)
    {
        public Scope? BoundIn => (Scope?)application.WrittenIn;
    }
}