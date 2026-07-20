namespace Budget.Tips.Application.Models.Mail;

/// <summary>Budget-workflow events that trigger an outbound notification.</summary>
public enum MailEvent
{
    Submit,
    SendToUpdate,
    ReqRevise,
    SubmitRevised,
}

public static class MailEventExtensions
{
    /// <summary>Maps to the EVENT_CODE stored in BUDGET_SMARTREP_MAIL_TEMPLATE / _RECIPIENT.</summary>
    public static string ToEventCode(this MailEvent evt) => evt switch
    {
        MailEvent.Submit        => "SUBMIT",
        MailEvent.SendToUpdate  => "SEND_TO_UPDATE",
        MailEvent.ReqRevise     => "REQ_REVISE",
        MailEvent.SubmitRevised => "SUBMIT_REVISED",
        _ => throw new ArgumentOutOfRangeException(nameof(evt), evt, null),
    };
}
