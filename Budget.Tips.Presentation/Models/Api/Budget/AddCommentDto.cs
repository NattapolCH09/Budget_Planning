namespace Budget.Tips.Presentation.Models.Api.Budget;

public sealed class AddCommentDto
{
    public string  Text           { get; set; } = "";
    public string? AttachmentPath { get; set; }
}
