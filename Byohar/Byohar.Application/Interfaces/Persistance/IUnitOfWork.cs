using Byohar.Domain.Common;

namespace Byohar.Application.Interfaces.Persistance;

public interface IUnitOfWork : IDisposable
{
    IGenericRepository<TEntity> Repository<TEntity>() where TEntity : class;    
    Task<IAsyncDisposable> LockWeddingAsync(Guid id, CancellationToken ct);
    Task<int> SaveAsync(CancellationToken cancellationToken = default);
}
