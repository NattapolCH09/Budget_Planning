namespace Budget.Tips.Domain.ValueObjects.Budget;

public enum BudgetStatus
{
    Draft     = 0,   // แบบร่าง — new, never submitted, cancellable
    Pending   = 1,   // รอตรวจสอบ — submitted, under review
    Revise    = 2,   // ขอแก้ไข — user requested changes after Confirmed, awaiting reviewer decision
    Fail      = 3,   // ไม่ผ่าน — reviewer rejected; user must edit and resubmit
    Editing   = 8,   // กำลังแก้ไข — reviewer allowed revision; user is editing (NOT cancellable)
    Confirmed = 5,   // ยืนยันงบประมาณแล้ว — approved; data is used
    Cancelled = 6,   // ยกเลิก — cancelled (only from Draft)

    [Obsolete("Not used in current flow")] WaitApprove = 4,
    [Obsolete("Not used in current flow")] Approved    = 7,
}
