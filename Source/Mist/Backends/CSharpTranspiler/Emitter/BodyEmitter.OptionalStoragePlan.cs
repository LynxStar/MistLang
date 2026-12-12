using Mist.Backends.CSharpTranspiler.Lowering;
using Mist.ProgramModel.Model;
using Mist.ProgramModel.Model.Expressions;
using Mist.ProgramModel.Model.Statements;

namespace Mist.Backends.CSharpTranspiler.Emitter;

internal static partial class BodyEmitter
{
    private sealed class SuspendedOptionalPlan
    {
        private readonly Dictionary<LocalVariable, string> storageNames = [];
        private readonly Dictionary<Block, List<LocalVariable>> inputs = [];
        private readonly HashSet<LocalReferenceExpression> loans = [];
        private readonly HashSet<LocalVariable> borrowed = [];
        private readonly HashSet<LocalReferenceExpression> nativeLocations = [];

        public string? StorageName(LocalVariable local)
        {
            return storageNames.GetValueOrDefault(local);
        }

        public bool HasLoans(LocalVariable local)
        {
            return borrowed.Contains(local);
        }

        public bool UsesNativeLocation(LocalReferenceExpression reference)
        {
            return nativeLocations.Contains(reference);
        }

        public string? Loan(LocalReferenceExpression reference)
        {
            return loans.Contains(reference) ? $"{StorageName(reference.Local)}.Borrow().Native" : null;
        }

        public void Add(LocalVariable local, OptionalCandidate entry, Block? home, bool parameter)
        {
            if(entry.Loans.Count > 0)
            {
                var loanFrames = entry.Loans.Select(loan => loan.Site.Frame).ToHashSet();
                // A loan can share a synchronous expression with a payload address only if both use the native slot.
                if(entry.HasAlias || DropInsertion.ReleasesInstalled(local.Type) || loanFrames.Contains(null)
                    || entry.Loans.Any(loan => loan.Site.Callable != entry.Callable)
                    || entry.Locations.Any(location => location.Site.Awaits == true
                        && (location.Site.Callable != entry.Callable || loanFrames.Contains(location.Site.Frame))))
                {
                    return;
                }

                nativeLocations.UnionWith(entry.Locations
                    .Where(location => location.Site.Callable == entry.Callable && loanFrames.Contains(location.Site.Frame))
                    .Select(location => location.Reference));
                _ = borrowed.Add(local);
                loans.UnionWith(entry.Loans.Select(loan => loan.Reference));
            }

            storageNames.Add(local, parameter ? TemporaryName() : LocalNames.Of(local));
            if(parameter)
            {
                if(!inputs.TryGetValue(home!, out var locals))
                {
                    locals = [];
                    inputs.Add(home!, locals);
                }

                locals.Add(local);
            }
        }

        public void EnterBlock(Block block, CSharpWriter writer)
        {
            if(inputs.TryGetValue(block, out var locals))
            {
                foreach(var local in locals)
                {
                    writer.WriteLine($"var {StorageName(local)} = new {OptionalStorageType(local)}({LocalNames.Of(local)});");
                }
            }
        }
    }
}