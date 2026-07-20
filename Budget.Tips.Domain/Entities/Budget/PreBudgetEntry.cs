using Budget.Tips.Domain.ValueObjects.Budget;

namespace Budget.Tips.Domain.Entities.Budget;

/// <summary>
/// Staging row for a single planned asset purchase. Lives in
/// BUDGET_SMARTREP_PRE_BUDGET until the parent BudgetRequest is Confirmed,
/// at which point <see cref="Abstractions.IPreBudgetRepository.PromoteToAssetDetailAsync"/>
/// copies it into BUDGET_SMARTREP_ASSETDETAIL and flips Status → Confirmed.
///
/// Model A (FY auto-derived from <see cref="StartDate"/>): the user picks a
/// start date; PeriodYear/PeriodMonth + EndDate are computed in the Add /
/// Update handlers — never sent by the client.
/// </summary>
public sealed class PreBudgetEntry
{
    public long             PreBudgetId      { get; init; }
    public long             BudgetRequestId  { get; init; }
    public string           DepartmentCode   { get; init; } = default!;
    public string           AccountCode      { get; set;  } = default!;
    public string           AssetName        { get; set;  } = default!;
    public DateTime         StartDate        { get; set;  }
    public int              DurationYears    { get; set;  }
    public DateTime         EndDate          { get; set;  }
    public int              PeriodYear       { get; set;  }
    public int              PeriodMonth      { get; set;  }
    public decimal          Amount           { get; set;  }
    public PreBudgetStatus  Status           { get; set;  }
    public string?          CreatedBy        { get; init; }
    public DateTime?        CreatedDate      { get; init; }
    public string?          UpdatedBy        { get; init; }
    public DateTime?        UpdatedDate      { get; init; }
}
