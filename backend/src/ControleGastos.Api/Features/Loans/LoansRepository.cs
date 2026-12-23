namespace ControleGastos.Api.Features.Loans;

public interface ILoansRepository
{
    Task<IReadOnlyList<LoanDto>> ListAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Placeholder read repository until a loans table is approved and added to schema money_os.
/// </summary>
public sealed class EmptyLoansRepository : ILoansRepository
{
    public Task<IReadOnlyList<LoanDto>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<LoanDto>>([]);
}
