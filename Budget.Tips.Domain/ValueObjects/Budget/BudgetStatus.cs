namespace Budget.Tips.Domain.ValueObjects.Budget;

public enum BudgetStatus
{
    /// <summary>แบบร่าง — new, never submitted, cancellable.</summary>
    Draft     = 0,
    /// <summary>รอตรวจสอบ — submitted, under review.</summary>
    Pending   = 1,
    /// <summary>ขอแก้ไข — user requested changes after Confirmed, awaiting reviewer decision.</summary>
    Revise    = 2,
    /// <summary>ไม่ผ่าน — reviewer rejected; user must edit and resubmit.</summary>
    Fail      = 3,
    /// <summary>กำลังแก้ไข — reviewer allowed revision; user is editing (NOT cancellable).</summary>
    Editing   = 8,
    /// <summary>ยืนยันงบประมาณแล้ว — approved; data is used.</summary>
    Confirmed = 5,
    /// <summary>ยกเลิก — cancelled (only from Draft).</summary>
    Cancelled = 6,

    [Obsolete("Not used in current flow")] WaitApprove = 4,
    [Obsolete("Not used in current flow")] Approved    = 7,
}
