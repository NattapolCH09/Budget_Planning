using MediatR;
using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.Budget.Commands;
using Budget.Tips.Application.ViewModels.Budget;
using Budget.Tips.Domain.Entities.Budget;

namespace Budget.Tips.Application.Budget.Handlers;

public sealed class CreateBudgetItemHandler : IRequestHandler<CreateBudgetItemCommand, BudgetItemVm>
{
    private readonly IBudgetRepository _repo;
    public CreateBudgetItemHandler(IBudgetRepository repo) => _repo = repo;

    public async Task<BudgetItemVm> Handle(CreateBudgetItemCommand request, CancellationToken ct)
    {
        var d = request.Dto;
        var entity = new BudgetItem
        {
            Date = d.Date,
            Category = d.Category!.Trim(),
            Type = d.Type,
            Amount = d.Amount,
            Note = string.IsNullOrWhiteSpace(d.Note) ? null : d.Note.Trim(),
            CreatedBy = request.CreatedBy
        };
        var saved = await _repo.AddAsync(entity, ct);
        return new BudgetItemVm
        {
            Id = saved.Id,
            Date = saved.Date,
            Category = saved.Category,
            Type = saved.Type,
            Amount = saved.Amount,
            Note = saved.Note
        };
    }
}
