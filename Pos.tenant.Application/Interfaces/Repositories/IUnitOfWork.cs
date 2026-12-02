using System;
using System.Collections.Generic;
using System.Text;

namespace Pos.tenant.Application.Interfaces.Repositories
{
    public interface IUnitOfWork
    {
        Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
        Task<bool> TrySaveTenantCreationAsync(CancellationToken cancellationToken);

        /// <summary>
        /// Saves staged changes. Returns false (and discards them) when another
        /// request changed the same rows first (RowVersion conflict).
        /// </summary>
        Task<bool> TrySaveWithoutConcurrencyConflictAsync(CancellationToken cancellationToken);

        /// <summary>
        /// Saves. Returns false (and discards the changes) when the save breaks the
        /// named unique index, i.e. another request inserted the same thing first.
        /// </summary>
        Task<bool> TrySaveUniqueAsync(string uniqueIndexName, CancellationToken cancellationToken);

        /// <summary>Discards every staged change in this scope.</summary>
        void DiscardChanges();
    }
}
