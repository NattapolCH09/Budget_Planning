using Budget.Tips.Application.Abstractions;
using Budget.Tips.Application.ViewModels.Mail;
using MediatR;

namespace Budget.Tips.Application.Queries.Mail;

public sealed record GetMailAdminDataQuery : IRequest<MailAdminDataVm>;

public sealed class GetMailAdminDataQueryHandler : IRequestHandler<GetMailAdminDataQuery, MailAdminDataVm>
{
    private readonly IMailTemplateRepository  _templates;
    private readonly IMailRecipientRepository _recipients;

    public GetMailAdminDataQueryHandler(IMailTemplateRepository templates, IMailRecipientRepository recipients)
    {
        _templates  = templates;
        _recipients = recipients;
    }

    public async Task<MailAdminDataVm> Handle(GetMailAdminDataQuery query, CancellationToken ct)
    {
        var templates  = await _templates.GetAllAsync(ct);
        var recipients = await _recipients.GetAllAsync(ct);
        return new MailAdminDataVm(templates, recipients);
    }
}
